using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;
using Google.Apis.Drive.v3;
using Google.Apis.Http;
using Google.Apis.Services;
using SavefileSync.Core;
using SavefileSync.Core.Cloud;
using Xunit;

namespace SavefileSync.Tests;

/// <summary>Runs the real Drive client against a small in-memory imitation of the API.</summary>
public sealed class DriveStoreTests : IDisposable
{
    private readonly FakeDrive _server = new();
    private readonly World _world = new();

    public void Dispose() => _world.Dispose();

    private DriveStore Connect() => new(new DriveService(new BaseClientService.Initializer
    {
        HttpClientFactory = new Factory(_server),
        ApplicationName = "test",
    }));

    private static MemoryStream Bytes(string text) => new(Encoding.UTF8.GetBytes(text));

    private static async Task<string?> Read(DriveStore store, string name)
    {
        var buffer = new MemoryStream();
        return await store.DownloadAsync(name, buffer) ? Encoding.UTF8.GetString(buffer.ToArray()) : null;
    }

    [Fact]
    public async Task Writes_reads_replaces_and_deletes()
    {
        var store = Connect();
        await store.UploadAsync("games/it's.json", Bytes("one"));
        await store.UploadAsync("games/it's.json", Bytes("two"));

        var other = Connect();
        Assert.Equal("two", await Read(other, "games/it's.json"));
        Assert.Single(await other.ListAsync());
        Assert.Null(await Read(other, "nope"));

        await store.DeleteAsync("games/it's.json");
        Assert.Null(await Read(other, "games/it's.json"));
    }

    [Fact]
    public async Task Newest_duplicate_wins_and_delete_removes_them_all()
    {
        _server.Add("a", "old");
        _server.Add("a", "new");
        var store = Connect();
        Assert.Single(await store.ListAsync());
        Assert.Equal("new", await Read(store, "a"));
        await store.DeleteAsync("a");
        Assert.Empty(await Connect().ListAsync());
    }

    [Fact]
    public async Task Lists_past_the_first_page()
    {
        for (var i = 0; i < 7; i++)
            _server.Add($"file{i}", "x");
        _server.PageSize = 3;
        Assert.Equal(7, (await Connect().ListAsync()).Count);
    }

    [Fact]
    public async Task Failed_upload_throws()
    {
        _server.RejectUploads = true;
        await Assert.ThrowsAnyAsync<Exception>(() => Connect().UploadAsync("a", Bytes("x")));
    }

    [Fact]
    public async Task Large_files_arrive_whole()
    {
        var data = new byte[3_500_000];
        new Random(1).NextBytes(data);
        await Connect().UploadAsync("big", new MemoryStream(data));
        var buffer = new MemoryStream();
        await Connect().DownloadAsync("big", buffer);
        Assert.Equal(data, buffer.ToArray());
    }

    [Fact]
    public async Task Engine_works_on_top_of_drive()
    {
        var alice = new Pc(Path.Combine(_world.Root, "a"), "alice", Connect());
        var bob = new Pc(Path.Combine(_world.Root, "b"), "bob", Connect());
        alice.Write("slot1.sav", "day 1");
        await alice.Engine.AddAsync("Game", alice.Saves);
        await alice.Upload();
        await bob.Restore();
        bob.Write("slot1.sav", "day 2");
        await bob.Upload();
        Assert.Equal(SyncStatus.CloudNewer, (await alice.State()).Status);
        await alice.Restore();
        Assert.Equal("day 2", alice.Read("slot1.sav"));
        Assert.Equal(5, (await alice.Engine.HistoryAsync()).Count);
    }

    private sealed class Factory(FakeDrive server) : HttpClientFactory
    {
        protected override HttpMessageHandler CreateHandler(CreateHttpClientArgs args) => server;
    }
}

internal sealed class FakeDrive : HttpMessageHandler
{
    private sealed class Entry
    {
        public required string Id, Name;
        public byte[] Data = [];
        public DateTime Modified;
    }

    private readonly List<Entry> _files = [];
    private readonly Dictionary<string, (Entry File, MemoryStream Data)> _uploads = [];
    private DateTime _clock = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private int _nextId;

    public int PageSize { get; set; } = 1000;
    public bool RejectUploads { get; set; }

    public void Add(string name, string content) => _files.Add(new Entry
    {
        Id = $"id{_nextId++}", Name = name, Data = Encoding.UTF8.GetBytes(content), Modified = Tick(),
    });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(ct);
        lock (_files)
        {
            var response = Handle(request, body);
            response.RequestMessage = request;
            return response;
        }
    }

    private HttpResponseMessage Handle(HttpRequestMessage request, byte[] body)
    {
        var uri = request.RequestUri!;
        var query = HttpUtility.ParseQueryString(uri.Query);
        var id = Regex.Match(uri.AbsolutePath, "/files/([^/]+)$").Groups[1].Value;
        var file = _files.FirstOrDefault(f => f.Id == id);

        if (uri.AbsolutePath.StartsWith("/session/"))
            return ReceiveChunk(uri.Segments[^1], request, body);

        if (uri.AbsolutePath.StartsWith("/upload/"))
        {
            if (RejectUploads)
                return Error(HttpStatusCode.Forbidden);
            if (request.Method == HttpMethod.Post)
            {
                var meta = JsonDocument.Parse(Unzip(request, body)).RootElement;
                Assert.Equal("appDataFolder", meta.GetProperty("parents")[0].GetString());
                file = new Entry { Id = $"id{_nextId++}", Name = meta.GetProperty("name").GetString()! };
            }
            else if (file is null)
            {
                return Error(HttpStatusCode.NotFound);
            }

            var session = Guid.NewGuid().ToString("N");
            _uploads[session] = (file!, new MemoryStream());
            var started = new HttpResponseMessage(HttpStatusCode.OK);
            started.Headers.Location = new Uri($"https://fake/session/{session}");
            return started;
        }

        if (id == "")
        {
            Assert.Equal("appDataFolder", query["spaces"]);
            var match = Regex.Match(query["q"] ?? "", "^name = '(.*)'$");
            var name = match.Success ? match.Groups[1].Value.Replace("\\'", "'") : null;
            var start = int.Parse(query["pageToken"] ?? "0");
            var found = _files.Where(f => name is null || f.Name == name)
                .OrderByDescending(f => f.Modified).Skip(start).ToList();
            return Json(new
            {
                nextPageToken = found.Count > PageSize ? (start + PageSize).ToString() : null,
                files = found.Take(PageSize).Select(f => new { id = f.Id, name = f.Name, modifiedTime = f.Modified }),
            });
        }

        if (file is null)
            return Error(HttpStatusCode.NotFound);
        if (request.Method == HttpMethod.Delete)
        {
            _files.Remove(file);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        Assert.Equal("media", query["alt"]);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(file.Data) };
    }

    private HttpResponseMessage ReceiveChunk(string session, HttpRequestMessage request, byte[] body)
    {
        var (file, data) = _uploads[session];
        data.Write(body);
        var total = request.Content!.Headers.ContentRange?.Length;
        if (total is null || data.Length < total)
        {
            var more = new HttpResponseMessage((HttpStatusCode)308);
            more.Headers.TryAddWithoutValidation("Range", $"bytes=0-{data.Length - 1}");
            return more;
        }

        file.Data = data.ToArray();
        file.Modified = Tick();
        if (!_files.Contains(file))
            _files.Add(file);
        return Json(new { id = file.Id });
    }

    private static byte[] Unzip(HttpRequestMessage request, byte[] body)
    {
        if (!request.Content!.Headers.ContentEncoding.Contains("gzip"))
            return body;
        using var gzip = new System.IO.Compression.GZipStream(
            new MemoryStream(body), System.IO.Compression.CompressionMode.Decompress);
        var result = new MemoryStream();
        gzip.CopyTo(result);
        return result.ToArray();
    }

    private DateTime Tick() => _clock = _clock.AddSeconds(1);

    private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json"),
    };

    private static HttpResponseMessage Error(HttpStatusCode code) => new(code)
    {
        Content = new StringContent(
            JsonSerializer.Serialize(new { error = new { code = (int)code, message = "no" } }),
            Encoding.UTF8, "application/json"),
    };
}

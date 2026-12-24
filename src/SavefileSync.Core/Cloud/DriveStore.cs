using System.Collections.Concurrent;
using System.Net;
using Google;
using Google.Apis.Download;
using Google.Apis.Drive.v3;
using Google.Apis.Upload;
using DriveFile = Google.Apis.Drive.v3.Data.File;

namespace SavefileSync.Core.Cloud;

/// <summary>Stores files in the hidden app folder of the user's own Google Drive.</summary>
public sealed class DriveStore(DriveService drive) : ICloudStore
{
    private const string AppFolder = "appDataFolder";

    // Drive addresses files by id and happily keeps several with the same name.
    private readonly ConcurrentDictionary<string, string> _ids = new();

    public async Task<List<CloudFile>> ListAsync(CancellationToken ct = default)
    {
        var files = await QueryAsync(null, ct);
        _ids.Clear();
        var result = new List<CloudFile>();
        foreach (var file in files)
        {
            // Newest comes first, so older duplicates lose.
            if (_ids.TryAdd(file.Name, file.Id))
                result.Add(new CloudFile(file.Name, file.ModifiedTimeDateTimeOffset?.UtcDateTime ?? default));
        }

        return result;
    }

    public async Task<bool> DownloadAsync(string name, Stream destination, CancellationToken ct = default)
    {
        var id = await FindIdAsync(name, ct);
        if (id is null)
            return false;

        var result = await drive.Files.Get(id).DownloadAsync(destination, ct);
        if (result.Status == DownloadStatus.Completed)
            return true;
        if (IsNotFound(result.Exception))
        {
            _ids.TryRemove(name, out _);
            return false;
        }

        ct.ThrowIfCancellationRequested();
        throw result.Exception ?? new IOException($"Google Drive stopped sending {name}.");
    }

    public async Task UploadAsync(
        string name, Stream content, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        var id = await FindIdAsync(name, ct);
        ResumableUpload<DriveFile, DriveFile> upload;
        if (id is null)
        {
            var create = drive.Files.Create(
                new DriveFile { Name = name, Parents = [AppFolder] }, content, "application/octet-stream");
            create.Fields = "id";
            upload = create;
        }
        else
        {
            var update = drive.Files.Update(new DriveFile(), id, content, "application/octet-stream");
            update.Fields = "id";
            upload = update;
        }

        upload.ChunkSize = ResumableUpload.MinimumChunkSize * 4;
        if (progress is not null)
            upload.ProgressChanged += p => progress.Report(p.BytesSent);

        var result = await upload.UploadAsync(ct);
        if (result.Status != UploadStatus.Completed)
        {
            ct.ThrowIfCancellationRequested();
            throw result.Exception ?? new IOException($"Google Drive didn't accept {name}.");
        }

        if (upload.ResponseBody?.Id is { } newId)
            _ids[name] = newId;
    }

    public async Task DeleteAsync(string name, CancellationToken ct = default)
    {
        // Every copy has to go, or a duplicate would come back to life.
        foreach (var file in await QueryAsync(name, ct))
        {
            try
            {
                await drive.Files.Delete(file.Id).ExecuteAsync(ct);
            }
            catch (GoogleApiException e) when (IsNotFound(e))
            {
            }
        }

        _ids.TryRemove(name, out _);
    }

    private async Task<string?> FindIdAsync(string name, CancellationToken ct)
    {
        if (_ids.TryGetValue(name, out var known))
            return known;
        var found = (await QueryAsync(name, ct)).FirstOrDefault()?.Id;
        if (found is not null)
            _ids[name] = found;
        return found;
    }

    private async Task<List<DriveFile>> QueryAsync(string? name, CancellationToken ct)
    {
        var files = new List<DriveFile>();
        string? page = null;
        do
        {
            var request = drive.Files.List();
            request.Spaces = AppFolder;
            request.Fields = "nextPageToken, files(id, name, modifiedTime)";
            request.OrderBy = "modifiedTime desc";
            request.PageSize = 1000;
            request.PageToken = page;
            if (name is not null)
                request.Q = $"name = '{name.Replace("\\", "\\\\").Replace("'", "\\'")}'";
            var response = await request.ExecuteAsync(ct);
            files.AddRange(response.Files);
            page = response.NextPageToken;
        } while (page is not null);

        return files;
    }

    private static bool IsNotFound(Exception? e) =>
        e is GoogleApiException { HttpStatusCode: HttpStatusCode.NotFound };
}

using System.Text.Json;
using System.Text.Json.Serialization;

namespace SavefileSync.Core.Cloud;

public sealed record CloudFile(string Name, DateTime ModifiedUtc);

/// <summary>A flat bag of named files. Writing an existing name replaces its content.</summary>
public interface ICloudStore
{
    Task<List<CloudFile>> ListAsync(CancellationToken ct = default);

    /// <returns>False when the file doesn't exist.</returns>
    Task<bool> DownloadAsync(string name, Stream destination, CancellationToken ct = default);

    Task UploadAsync(string name, Stream content, IProgress<long>? progress = null, CancellationToken ct = default);

    Task DeleteAsync(string name, CancellationToken ct = default);
}

public static class CloudJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static byte[] Write<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Options);

    public static T Read<T>(ReadOnlySpan<byte> json) => JsonSerializer.Deserialize<T>(json, Options)!;

    public static async Task<T?> ReadJsonAsync<T>(this ICloudStore cloud, string name, CancellationToken ct)
        where T : class
    {
        using var buffer = new MemoryStream();
        return await cloud.DownloadAsync(name, buffer, ct) ? Read<T>(buffer.ToArray()) : null;
    }

    public static Task WriteJsonAsync<T>(this ICloudStore cloud, string name, T value, CancellationToken ct) =>
        cloud.UploadAsync(name, new MemoryStream(Write(value)), null, ct);
}

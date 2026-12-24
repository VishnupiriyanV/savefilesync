namespace SavefileSync.Core.Cloud;

/// <summary>Keeps the "cloud" in a plain folder. Used by the tests and by --cloud-folder.</summary>
public sealed class FolderStore(string root) : ICloudStore
{
    public Task<List<CloudFile>> ListAsync(CancellationToken ct = default)
    {
        Directory.CreateDirectory(root);
        var files = new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories)
            .Where(f => f.Extension != ".part")
            .Select(f => new CloudFile(
                Path.GetRelativePath(root, f.FullName).Replace('\\', '/'), f.LastWriteTimeUtc))
            .ToList();
        return Task.FromResult(files);
    }

    public async Task<bool> DownloadAsync(string name, Stream destination, CancellationToken ct = default)
    {
        var path = Path.Combine(root, name);
        if (!File.Exists(path))
            return false;
        await using var file = File.OpenRead(path);
        await file.CopyToAsync(destination, ct);
        return true;
    }

    public async Task UploadAsync(
        string name, Stream content, IProgress<long>? progress = null, CancellationToken ct = default)
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using (var file = File.Create(path + ".part"))
            await content.CopyToAsync(file, ct);
        File.Move(path + ".part", path, overwrite: true);
        progress?.Report(content.Length);
    }

    public Task DeleteAsync(string name, CancellationToken ct = default)
    {
        var path = Path.Combine(root, name);
        if (File.Exists(path))
            File.Delete(path);
        return Task.CompletedTask;
    }
}

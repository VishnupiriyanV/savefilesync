using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace SavefileSync.Core;

public sealed record LocalScan(string Hash, List<SaveFile> Files)
{
    public long Size => Files.Sum(f => f.Size);
    public DateTime LastModifiedUtc => Files.Max(f => f.ModifiedUtc);
}

/// <summary>A save folder, or a single save file, on this PC.</summary>
public sealed record SaveLocation(string Path, bool IsFile, string EntryName)
{
    internal const string TempSuffix = ".savefilesync-tmp";

    private static readonly string[] Junk = ["desktop.ini", "thumbs.db", ".ds_store"];

    /// <summary>Hashes everything. Null means there are no save files here.</summary>
    public LocalScan? Scan(CancellationToken ct = default)
    {
        var files = new List<SaveFile>();
        foreach (var (name, path) in Enumerate())
        {
            ct.ThrowIfCancellationRequested();
            using var stream = OpenRead(path);
            var hash = Convert.ToHexStringLower(SHA256.HashData(stream));
            files.Add(new SaveFile(name, hash, stream.Length, File.GetLastWriteTimeUtc(path)));
        }

        return files.Count == 0 ? null : new LocalScan(HashOf(files), files);
    }

    /// <summary>Zips the saves, hashing the exact bytes that end up in the archive.</summary>
    public LocalScan? Pack(string zipPath, CancellationToken ct = default)
    {
        var files = new List<SaveFile>();
        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            foreach (var (name, path) in Enumerate())
            {
                ct.ThrowIfCancellationRequested();
                using var source = OpenRead(path);
                using var entry = zip.CreateEntry(name).Open();
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[81920];
                long size = 0;
                int read;
                while ((read = source.Read(buffer)) > 0)
                {
                    sha.AppendData(buffer, 0, read);
                    entry.Write(buffer, 0, read);
                    size += read;
                }

                var hash = Convert.ToHexStringLower(sha.GetHashAndReset());
                files.Add(new SaveFile(name, hash, size, File.GetLastWriteTimeUtc(path)));
            }
        }

        return files.Count == 0 ? null : new LocalScan(HashOf(files), files);
    }

    /// <summary>Full path for a file in a snapshot. Refuses names that would escape the save folder.</summary>
    public string Resolve(string name)
    {
        if (IsFile)
        {
            if (name != EntryName)
                throw new SavefileSyncException($"The cloud save has an unexpected file in it: {name}");
            return Path;
        }

        var parts = name.Split('/');
        var bad = parts.Any(p => p is "" or "." or "..")
            || name.Contains('\\')
            || (OperatingSystem.IsWindows() && name.Contains(':'));
        if (bad)
            throw new SavefileSyncException($"The cloud save has an unsafe file name in it: {name}");
        return System.IO.Path.Combine([Path, .. parts]);
    }

    public static string HashOf(IEnumerable<SaveFile> files)
    {
        var text = new StringBuilder();
        // Windows doesn't care about case in file names, so neither does the hash.
        var named = files.Select(f => (Path: f.Path.ToLowerInvariant(), f.Hash));
        foreach (var file in named.OrderBy(f => f.Path, StringComparer.Ordinal).ThenBy(f => f.Hash, StringComparer.Ordinal))
            text.Append(file.Path).Append('\0').Append(file.Hash).Append('\n');
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private IEnumerable<(string Name, string Path)> Enumerate()
    {
        if (IsFile)
            return File.Exists(Path) ? [(EntryName, Path)] : [];
        return Directory.Exists(Path) ? Walk(new DirectoryInfo(Path), "") : [];
    }

    private static IEnumerable<(string, string)> Walk(DirectoryInfo folder, string prefix)
    {
        foreach (var item in folder.EnumerateFileSystemInfos().OrderBy(i => i.Name, StringComparer.Ordinal))
        {
            if (item is DirectoryInfo child)
            {
                // Don't follow links, they can loop. OneDrive folders are reparse points
                // too but have no link target, so they still get picked up.
                if (child.LinkTarget is not null)
                    continue;
                foreach (var file in Walk(child, prefix + child.Name + "/"))
                    yield return file;
            }
            else if (!item.Name.EndsWith(TempSuffix) && !Junk.Contains(item.Name.ToLowerInvariant()))
            {
                yield return (prefix + item.Name, item.FullName);
            }
        }
    }

    private static FileStream OpenRead(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
}

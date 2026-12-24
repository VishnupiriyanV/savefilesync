using System.IO.Compression;
using System.Security.Cryptography;

namespace SavefileSync.Core;

/// <summary>Exactly what a restore will do, so the user can agree to it first.</summary>
public sealed record RestorePlan(
    Game Game,
    Snapshot Snapshot,
    SaveLocation Location,
    LocalScan? Current,
    List<SaveFile> Create,
    List<SaveFile> Replace,
    List<SaveFile> Delete)
{
    public bool ChangesNothing => Create.Count + Replace.Count + Delete.Count == 0;

    internal static StringComparer FileNames { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static RestorePlan Build(Game game, Snapshot snapshot, SaveLocation location, LocalScan? current)
    {
        var here = (current?.Files ?? []).ToDictionary(f => f.Path, FileNames);
        var incoming = snapshot.Files.Select(f => f.Path).ToHashSet(FileNames);

        var create = new List<SaveFile>();
        var replace = new List<SaveFile>();
        foreach (var file in snapshot.Files)
        {
            location.Resolve(file.Path);
            if (!here.TryGetValue(file.Path, out var existing))
                create.Add(file);
            else if (existing.Hash != file.Hash)
                replace.Add(file);
        }

        var delete = here.Values.Where(f => !incoming.Contains(f.Path)).ToList();
        return new RestorePlan(game, snapshot, location, current, create, replace, delete);
    }
}

/// <summary>Puts a downloaded snapshot in place, backing up first and undoing everything if it fails.</summary>
internal sealed class Restorer(LocalStore local)
{
    public void Apply(RestorePlan plan, string zipPath)
    {
        var staging = local.NewTempFile();
        Directory.CreateDirectory(staging);
        try
        {
            var staged = Unpack(plan, zipPath, staging);

            if (plan.Location.Scan()?.Hash != plan.Current?.Hash)
                throw new SavefileSyncException("The saves on this PC changed in the meantime. Take another look before restoring.");
            CheckNotInUse(plan);

            var backup = plan.Current is null ? null : BackUp(plan);
            var touched = new List<SaveFile>();
            try
            {
                foreach (var file in plan.Create.Concat(plan.Replace))
                {
                    touched.Add(file);
                    Place(staged[file.Path], plan.Location.Resolve(file.Path), file.ModifiedUtc);
                }

                foreach (var file in plan.Delete)
                {
                    touched.Add(file);
                    Remove(plan.Location.Resolve(file.Path));
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Undo(plan, touched, backup, staging);
                throw new SavefileSyncException($"Restoring failed, so your old saves were put back. {e.Message}", e);
            }
        }
        finally
        {
            Directory.Delete(staging, recursive: true);
        }
    }

    private static Dictionary<string, string> Unpack(RestorePlan plan, string zipPath, string staging)
    {
        var staged = new Dictionary<string, string>();
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var file in plan.Create.Concat(plan.Replace))
            {
                // Numbered names, so nothing from the archive decides where we write.
                var path = Path.Combine(staging, staged.Count.ToString());
                var entry = zip.GetEntry(file.Path) ?? throw new InvalidDataException();
                entry.ExtractToFile(path);
                using var stream = File.OpenRead(path);
                if (Convert.ToHexStringLower(SHA256.HashData(stream)) != file.Hash)
                    throw new InvalidDataException();
                staged[file.Path] = path;
            }
        }
        catch (InvalidDataException e)
        {
            throw new SavefileSyncException("The downloaded save is damaged. Nothing on this PC was changed.", e);
        }

        return staged;
    }

    private static void CheckNotInUse(RestorePlan plan)
    {
        foreach (var file in plan.Replace.Concat(plan.Delete))
        {
            var path = plan.Location.Resolve(file.Path);
            try
            {
                using var _ = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            }
            catch (IOException e)
            {
                throw new SavefileSyncException($"{file.Path} is in use. Close the game and try again.", e);
            }
        }
    }

    private string BackUp(RestorePlan plan)
    {
        var path = local.NewBackupFile(plan.Game.Id);
        var packed = plan.Location.Pack(path);
        if (packed?.Hash != plan.Current!.Hash)
        {
            File.Delete(path);
            throw new SavefileSyncException("The saves are still changing. Close the game and try again.");
        }

        local.PruneBackups(plan.Game.Id);
        return path;
    }

    private static void Undo(RestorePlan plan, List<SaveFile> touched, string? backup, string staging)
    {
        using var zip = backup is null ? null : ZipFile.OpenRead(backup);
        var originals = (plan.Current?.Files ?? []).ToDictionary(f => f.Path, RestorePlan.FileNames);
        var failed = false;
        foreach (var file in touched)
        {
            try
            {
                var target = plan.Location.Resolve(file.Path);
                if (!plan.Create.Contains(file) && originals.TryGetValue(file.Path, out var original))
                {
                    var temp = Path.Combine(staging, "undo");
                    zip!.GetEntry(original.Path)!.ExtractToFile(temp, overwrite: true);
                    Place(temp, target, original.ModifiedUtc);
                }
                else if (File.Exists(target))
                {
                    Remove(target);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed = true;
            }
        }

        if (failed)
        {
            throw new SavefileSyncException(backup is null
                ? "Restoring failed partway. Delete the half-restored files and try again."
                : $"Restoring failed partway. Your old saves are safe in {backup}");
        }
    }

    private static void Place(string source, string target, DateTime modifiedUtc)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temp = target + SaveLocation.TempSuffix;
        try
        {
            File.Copy(source, temp, overwrite: true);
            File.SetLastWriteTimeUtc(temp, modifiedUtc);
            ClearReadOnly(target);
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    private static void Remove(string path)
    {
        ClearReadOnly(path);
        File.Delete(path);
    }

    private static void ClearReadOnly(string path)
    {
        if (OperatingSystem.IsWindows() && File.Exists(path))
            File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
    }
}

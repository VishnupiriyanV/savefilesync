using System.Security.Cryptography;
using SavefileSync.Core.Cloud;

namespace SavefileSync.Core;

/// <summary>
/// Everything that touches saves goes through here. In the cloud each game has one document
/// (games/{id}.json) pointing at its current snapshot. Snapshots are never modified, so a sync
/// that dies halfway leaves the previous version in place.
/// </summary>
public sealed class SyncEngine(ICloudStore cloud, LocalStore local, PathMapper paths, string device)
{
    private const int SnapshotsPerGame = 10;
    private const int HistoryPerGame = 100;

    public async Task<List<GameState>> LoadAsync(CancellationToken ct = default)
    {
        var names = (await cloud.ListAsync(ct)).Select(f => f.Name).Where(n => n.StartsWith("games/"));
        var games = await ReadAllAsync<Game>(names, ct);
        var states = new List<GameState>();
        foreach (var game in games.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase))
            states.Add(await CheckAsync(game, ct));
        return states;
    }

    /// <summary>Fetches the game again and works out where it stands.</summary>
    public async Task<GameState> RefreshAsync(string gameId, CancellationToken ct = default) =>
        await CheckAsync(await GetGameAsync(gameId, ct), ct);

    public Task<GameState> CheckAsync(Game game, CancellationToken ct = default) => Task.Run(() =>
    {
        if (Locate(game) is not { } location)
            return new GameState(game, SyncStatus.NeedsFolder, null, null);

        try
        {
            var scan = location.Scan(ct);
            return new GameState(game, Compare(game, location, scan), location.Path, scan);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new GameState(game, SyncStatus.Unreadable, location.Path, null, e.Message);
        }
    }, ct);

    public async Task<GameState> AddAsync(
        string name, string path, byte[]? cover = null, CancellationToken ct = default)
    {
        var isFile = File.Exists(path);
        if (!isFile && !Directory.Exists(path))
            throw new SavefileSyncException("That save folder doesn't exist.");
        CheckFolder(path, isFile);

        foreach (var other in await LoadGamesAsync(ct))
        {
            if (Locate(other) is { } taken && PathMapper.SamePath(taken.Path, path))
                throw new SavefileSyncException($"{other.Name} already uses this location.");
        }

        var game = new Game
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = name.Trim(),
            SavePath = paths.ToPortable(path),
            IsFile = isFile,
            EntryName = isFile ? Path.GetFileName(path) : "",
        };
        if (cover is not null)
            game = game with { Cover = await UploadCoverAsync(game.Id, cover, ct) };

        await cloud.WriteJsonAsync(GameFile(game.Id), game, ct);
        await RecordAsync(game, HistoryAction.Added, null, ct);
        return await CheckAsync(game, ct);
    }

    /// <param name="cover">New picture, or null to keep the current one.</param>
    /// <param name="path">New location on this PC, or null to keep the current one.</param>
    /// <param name="pathForEveryPc">Also make it the default for PCs that haven't picked their own.</param>
    public async Task<GameState> EditAsync(
        string gameId, string name, byte[]? cover = null, string? path = null, bool pathForEveryPc = false,
        CancellationToken ct = default)
    {
        var game = await GetGameAsync(gameId, ct);
        var edited = game with { Name = name.Trim() };
        if (path is not null)
        {
            CheckFolder(path, game.IsFile);
            if (pathForEveryPc)
                edited = edited with { SavePath = paths.ToPortable(path) };
        }

        if (cover is not null)
            edited = edited with { Cover = await UploadCoverAsync(gameId, cover, ct) };

        if (edited != game)
            await cloud.WriteJsonAsync(GameFile(gameId), edited, ct);
        if (path is not null)
            local.Update(gameId, g => g.PathOverride = path);
        if (cover is not null && game.Cover is not null && game.Cover != edited.Cover)
            await cloud.DeleteAsync(CoverFile(game.Cover), ct);
        return await CheckAsync(edited, ct);
    }

    /// <summary>Deletes the game's cloud data. Files on this PC are left alone.</summary>
    public async Task RemoveAsync(string gameId, CancellationToken ct = default)
    {
        var game = await GetGameAsync(gameId, ct);
        await cloud.DeleteAsync(GameFile(gameId), ct);

        // The game is gone now. Stopping here would only leave its files behind.
        ct = CancellationToken.None;
        local.Forget(gameId);
        await RecordAsync(game, HistoryAction.Removed, null, ct);

        foreach (var file in await cloud.ListAsync(ct))
        {
            if (file.Name.StartsWith($"snapshots/{gameId}/") || file.Name.StartsWith($"covers/{gameId}-"))
                await cloud.DeleteAsync(file.Name, ct);
        }
    }

    /// <summary>
    /// Makes this PC's saves the current cloud version. <paramref name="seen"/> is what the user was
    /// looking at; if the cloud has moved on since, nothing is written.
    /// </summary>
    public async Task<GameState> UploadAsync(
        Game seen, bool replaceCloud = false, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        var location = Locate(seen) ?? throw new SavefileSyncException("Pick the save folder for this PC first.");
        var zip = local.NewTempFile();
        try
        {
            var packed = await Task.Run(() => location.Pack(zip, ct), ct)
                ?? throw new SavefileSyncException("There are no save files here, so there is nothing to upload.");
            var after = await Task.Run(() => location.Scan(ct), ct);
            if (after?.Hash != packed.Hash)
                throw new SavefileSyncException("The saves changed while they were being read. Close the game and try again.");

            var status = Compare(seen, location, packed);
            if (status == SyncStatus.InSync)
                return await CheckAsync(seen, ct);
            if (status != SyncStatus.LocalNewer && !replaceCloud)
                throw new SavefileSyncException("The cloud has saves this PC hasn't seen. Choose which version to keep.");

            var now = DateTime.UtcNow;
            var snapshot = new Snapshot(NewId(now), packed.Hash, now, device, packed.Files);
            await using (var stream = File.OpenRead(zip))
            {
                var total = Math.Max(1, stream.Length);
                var bytes = progress is null ? null : new Relay<long>(sent => progress.Report((double)sent / total));
                await cloud.UploadAsync(SnapshotFile(seen.Id, snapshot.Id), stream, bytes, ct);
            }

            var current = await GetGameAsync(seen.Id, ct);
            if (current.Head?.Id != seen.Head?.Id)
            {
                await cloud.DeleteAsync(SnapshotFile(seen.Id, snapshot.Id), ct);
                throw new CloudChangedException();
            }

            var updated = current with { Head = snapshot };

            // This makes the upload official, so from here it's too late to cancel.
            ct = CancellationToken.None;
            await cloud.WriteJsonAsync(GameFile(seen.Id), updated, ct);
            local.MarkSynced(seen.Id, snapshot.Hash, location.Path);
            await TryAsync(async () =>
            {
                await RecordAsync(updated, HistoryAction.Uploaded, snapshot, ct);
                await PruneAsync(updated, ct);
            });
            return await CheckAsync(updated, ct);
        }
        finally
        {
            File.Delete(zip);
        }
    }

    /// <summary>Works out what a restore would do, without doing it.</summary>
    /// <param name="snapshot">An older version, or null for the current one.</param>
    public async Task<RestorePlan> PlanRestoreAsync(
        Game game, Snapshot? snapshot = null, CancellationToken ct = default)
    {
        snapshot ??= game.Head ?? throw new SavefileSyncException("This game has nothing in the cloud yet.");
        var location = Locate(game) ?? throw new SavefileSyncException("Pick the save folder for this PC first.");
        var scan = await Task.Run(() => location.Scan(ct), ct);
        return RestorePlan.Build(game, snapshot, location, scan);
    }

    public async Task<GameState> RestoreAsync(RestorePlan plan, CancellationToken ct = default)
    {
        var zip = local.NewTempFile();
        try
        {
            await using (var stream = File.Create(zip))
            {
                if (!await cloud.DownloadAsync(SnapshotFile(plan.Game.Id, plan.Snapshot.Id), stream, ct))
                    throw new SavefileSyncException("This version is no longer in the cloud.");
            }

            ct.ThrowIfCancellationRequested();

            // No cancelling from here on: it either finishes or rolls itself back.
            await Task.Run(() => new Restorer(local).Apply(plan, zip), CancellationToken.None);
        }
        finally
        {
            File.Delete(zip);
        }

        // Going back to an older version leaves this PC ahead of the cloud, so what
        // we last agreed on is the cloud's current version and not the restored one.
        var synced = plan.Game.Head?.Hash ?? plan.Snapshot.Hash;
        local.MarkSynced(plan.Game.Id, synced, plan.Location.Path);
        await TryAsync(() => RecordAsync(plan.Game, HistoryAction.Restored, plan.Snapshot, CancellationToken.None));
        return await CheckAsync(plan.Game, CancellationToken.None);
    }

    /// <summary>Newest first. Leave out the game id to get every game.</summary>
    public async Task<List<HistoryItem>> HistoryAsync(
        string? gameId = null, int limit = 200, CancellationToken ct = default)
    {
        var files = await cloud.ListAsync(ct);
        var snapshots = files.Select(f => f.Name).Where(n => n.StartsWith("snapshots/")).ToHashSet();
        var names = files.Select(f => f.Name)
            .Where(n => n.StartsWith(gameId is null ? "history/" : $"history/{gameId}/"))
            .OrderByDescending(n => n[(n.LastIndexOf('/') + 1)..], StringComparer.Ordinal)
            .Take(limit);

        var entries = await ReadAllAsync<HistoryEntry>(names, ct, cached: true);
        return entries
            .OrderByDescending(e => e.WhenUtc)
            .Select(e => new HistoryItem(
                e, e.Snapshot is not null && snapshots.Contains(SnapshotFile(e.GameId, e.Snapshot.Id))))
            .ToList();
    }

    public async Task<byte[]?> GetCoverAsync(Game game, CancellationToken ct = default)
    {
        if (game.Cover is null)
            return null;
        using var buffer = new MemoryStream();
        return await DownloadCachedAsync(CoverFile(game.Cover), buffer, ct) ? buffer.ToArray() : null;
    }

    private SaveLocation? Locate(Game game)
    {
        var path = local.Get(game.Id).PathOverride ?? paths.ToLocal(game.SavePath);
        return path is null ? null : new SaveLocation(path, game.IsFile, game.EntryName);
    }

    private SyncStatus Compare(Game game, SaveLocation location, LocalScan? scan)
    {
        if (game.Head is null)
            return scan is null ? SyncStatus.Empty : SyncStatus.LocalNewer;
        if (scan is null)
            return SyncStatus.NotOnThisPc;

        var last = local.Get(game.Id);
        var synced = last.SyncedPath is { } path && PathMapper.SamePath(path, location.Path) ? last.SyncedHash : null;
        if (scan.Hash == game.Head.Hash)
        {
            if (synced != scan.Hash)
                local.MarkSynced(game.Id, scan.Hash, location.Path);
            return SyncStatus.InSync;
        }

        if (scan.Hash == synced)
            return SyncStatus.CloudNewer;
        return game.Head.Hash == synced ? SyncStatus.LocalNewer : SyncStatus.Conflict;
    }

    private void CheckFolder(string path, bool isFile)
    {
        if (!Path.IsPathFullyQualified(path))
            throw new SavefileSyncException("Use a full path for the save location.");
        if (!isFile && paths.IsTooBroad(path))
            throw new SavefileSyncException("That folder holds much more than one game. Pick the game's own save folder.");
        if (!isFile && File.Exists(path))
            throw new SavefileSyncException("This game's saves are a folder, not a single file.");
        if (isFile && Directory.Exists(path))
            throw new SavefileSyncException("This game's save is a single file, not a folder.");
    }

    private async Task<Game> GetGameAsync(string gameId, CancellationToken ct) =>
        await cloud.ReadJsonAsync<Game>(GameFile(gameId), ct)
        ?? throw new SavefileSyncException("This game was removed from the cloud on another PC.");

    private async Task<List<Game>> LoadGamesAsync(CancellationToken ct)
    {
        var names = (await cloud.ListAsync(ct)).Select(f => f.Name).Where(n => n.StartsWith("games/"));
        return await ReadAllAsync<Game>(names, ct);
    }

    private async Task<string> UploadCoverAsync(string gameId, byte[] image, CancellationToken ct)
    {
        var cover = $"{gameId}-{Convert.ToHexStringLower(SHA256.HashData(image))[..16]}";
        await cloud.UploadAsync(CoverFile(cover), new MemoryStream(image), null, ct);
        return cover;
    }

    private Task RecordAsync(Game game, HistoryAction action, Snapshot? snapshot, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var entry = new HistoryEntry
        {
            Id = NewId(now),
            GameId = game.Id,
            GameName = game.Name,
            Action = action,
            WhenUtc = now,
            Device = device,
            Snapshot = snapshot,
        };
        return cloud.WriteJsonAsync($"history/{game.Id}/{entry.Id}.json", entry, ct);
    }

    /// <summary>
    /// For bookkeeping after the saves are already in place. Reporting a failure here
    /// would make a sync that worked look like it didn't.
    /// </summary>
    private static async Task TryAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.WriteLine($"Bookkeeping failed: {e.Message}");
        }
    }

    private async Task PruneAsync(Game game, CancellationToken ct)
    {
        var files = await cloud.ListAsync(ct);
        var head = SnapshotFile(game.Id, game.Head!.Id);
        var snapshots = files
            .Where(f => f.Name.StartsWith($"snapshots/{game.Id}/") && f.Name != head)
            .OrderByDescending(f => f.ModifiedUtc)
            .Skip(SnapshotsPerGame - 1);
        var history = files
            .Where(f => f.Name.StartsWith($"history/{game.Id}/"))
            .OrderByDescending(f => f.Name, StringComparer.Ordinal)
            .Skip(HistoryPerGame);
        foreach (var file in snapshots.Concat(history).ToList())
            await cloud.DeleteAsync(file.Name, ct);
    }

    private async Task<List<T>> ReadAllAsync<T>(IEnumerable<string> names, CancellationToken ct, bool cached = false)
        where T : class
    {
        using var slots = new SemaphoreSlim(6);
        var reads = names.Select(async name =>
        {
            await slots.WaitAsync(ct);
            try
            {
                if (!cached)
                    return await cloud.ReadJsonAsync<T>(name, ct);
                using var buffer = new MemoryStream();
                return await DownloadCachedAsync(name, buffer, ct) ? CloudJson.Read<T>(buffer.ToArray()) : null;
            }
            finally
            {
                slots.Release();
            }
        }).ToList();
        return (await Task.WhenAll(reads)).OfType<T>().ToList();
    }

    /// <summary>For files that never change once written.</summary>
    private async Task<bool> DownloadCachedAsync(string name, MemoryStream destination, CancellationToken ct)
    {
        var path = Path.Combine(local.Cache, name);
        if (File.Exists(path))
        {
            destination.Write(await File.ReadAllBytesAsync(path, ct));
            return true;
        }

        if (!await cloud.DownloadAsync(name, destination, ct))
            return false;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = local.NewTempFile();
        await File.WriteAllBytesAsync(temp, destination.ToArray(), ct);
        File.Move(temp, path, overwrite: true);
        return true;
    }

    // Sorts by time.
    private static string NewId(DateTime now) => $"{now:yyyyMMddHHmmssfff}-{Guid.NewGuid().ToString("N")[..8]}";

    private static string GameFile(string id) => $"games/{id}.json";
    private static string CoverFile(string cover) => $"covers/{cover}";
    private static string SnapshotFile(string gameId, string id) => $"snapshots/{gameId}/{id}.zip";

    // Progress<T> posts to the UI thread, which is the outer progress object's job.
    private sealed class Relay<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}

public sealed record HistoryItem(HistoryEntry Entry, bool CanRestore);

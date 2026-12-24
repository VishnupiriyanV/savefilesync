using System.Text.Json;

namespace SavefileSync.Core;

/// <summary>What this PC remembers about a game between runs.</summary>
public sealed class LocalGame
{
    /// <summary>Content hash both sides had after the last sync. Tells us which side moved since.</summary>
    public string? SyncedHash { get; set; }

    /// <summary>Where that was. The hash says nothing about any other folder.</summary>
    public string? SyncedPath { get; set; }

    public string? PathOverride { get; set; }
}

/// <summary>Savefile Sync's own folder: sync state, cached covers and history, and backups.</summary>
public sealed class LocalStore
{
    private const int BackupsPerGame = 10;

    private readonly string _stateFile;
    private readonly Dictionary<string, LocalGame> _games;

    public LocalStore(string root)
    {
        Root = root;
        Directory.CreateDirectory(root);
        _stateFile = Path.Combine(root, "state.json");
        _games = Load();
    }

    public string Root { get; }
    public string Backups => Path.Combine(Root, "backups");
    public string Cache => Path.Combine(Root, "cache");

    public static string DefaultRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SavefileSync");

    public LocalGame Get(string gameId)
    {
        lock (_games)
            return _games.TryGetValue(gameId, out var game) ? game : new LocalGame();
    }

    public void Update(string gameId, Action<LocalGame> change)
    {
        lock (_games)
        {
            if (!_games.TryGetValue(gameId, out var game))
                _games[gameId] = game = new LocalGame();
            change(game);
            Save();
        }
    }

    public void MarkSynced(string gameId, string hash, string path) => Update(gameId, game =>
    {
        game.SyncedHash = hash;
        game.SyncedPath = path;
    });

    public void Forget(string gameId)
    {
        lock (_games)
        {
            if (_games.Remove(gameId))
                Save();
        }
    }

    public string NewTempFile()
    {
        var folder = Path.Combine(Root, "temp");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, Guid.NewGuid().ToString("N"));
    }

    /// <summary>Clears leftovers from a run that was killed halfway.</summary>
    public void CleanTemp()
    {
        var folder = Path.Combine(Root, "temp");
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    public string NewBackupFile(string gameId)
    {
        var folder = Path.Combine(Backups, gameId);
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, $"{DateTime.Now:yyyy-MM-dd HH-mm-ss-fff}.zip");
    }

    public void PruneBackups(string gameId)
    {
        var old = Directory.GetFiles(Path.Combine(Backups, gameId), "*.zip")
            .OrderDescending(StringComparer.Ordinal)
            .Skip(BackupsPerGame);
        foreach (var file in old)
            File.Delete(file);
    }

    private Dictionary<string, LocalGame> Load()
    {
        if (!File.Exists(_stateFile))
            return [];
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, LocalGame>>(File.ReadAllText(_stateFile)) ?? [];
        }
        catch (JsonException)
        {
            // Starting over is safe: without a synced hash, differences show up as conflicts.
            File.Move(_stateFile, _stateFile + ".broken", overwrite: true);
            return [];
        }
    }

    private void Save()
    {
        var temp = _stateFile + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(_games));
        File.Move(temp, _stateFile, overwrite: true);
    }
}

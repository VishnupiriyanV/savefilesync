using System.Text.Json.Serialization;

namespace SavefileSync.Core;

public sealed record SaveFile(string Path, string Hash, long Size, DateTime ModifiedUtc);

/// <summary>One uploaded version of a game's saves.</summary>
public sealed record Snapshot(string Id, string Hash, DateTime CreatedUtc, string Device, List<SaveFile> Files)
{
    [JsonIgnore] public long Size => Files.Sum(f => f.Size);
}

/// <summary>What the cloud knows about a game. Stored as games/{id}.json.</summary>
public sealed record Game
{
    public required string Id { get; init; }
    public required string Name { get; init; }

    /// <summary>Portable path, e.g. {AppData}/StardewValley/Saves.</summary>
    public required string SavePath { get; init; }

    public bool IsFile { get; init; }

    /// <summary>File name used inside snapshots when the save is a single file.</summary>
    public string EntryName { get; init; } = "";

    public string? Cover { get; init; }
    public Snapshot? Head { get; init; }
}

public enum HistoryAction { Added, Uploaded, Restored, Removed }

public sealed record HistoryEntry
{
    public required string Id { get; init; }
    public required string GameId { get; init; }
    public required string GameName { get; init; }
    public required HistoryAction Action { get; init; }
    public required DateTime WhenUtc { get; init; }
    public required string Device { get; init; }
    public Snapshot? Snapshot { get; init; }
}

public enum SyncStatus
{
    InSync,
    LocalNewer,
    CloudNewer,
    Conflict,

    /// <summary>The cloud has saves, this PC has none.</summary>
    NotOnThisPc,

    /// <summary>There is nothing here and nothing in the cloud yet.</summary>
    Empty,

    /// <summary>The save path can't exist on this PC, so the user has to pick one.</summary>
    NeedsFolder,

    /// <summary>The local files couldn't be read.</summary>
    Unreadable,
}

public sealed record GameState(Game Game, SyncStatus Status, string? LocalPath, LocalScan? Local, string? Problem = null);

/// <summary>An error whose message is meant to be shown to the user as is.</summary>
public class SavefileSyncException(string message, Exception? inner = null) : Exception(message, inner);

public sealed class CloudChangedException()
    : SavefileSyncException("Another PC synced this game just now. Check the new status and sync again.");

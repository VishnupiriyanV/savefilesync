using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using SavefileSync.Core;

namespace SavefileSync.ViewModels;

public sealed partial class GameViewModel(GameState state) : ObservableObject
{
    private string? _loadedCover;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Game), nameof(Name), nameof(Initials), nameof(Status), nameof(StatusText),
        nameof(StatusDetail), nameof(CloudText), nameof(LocalText), nameof(PathText), nameof(LastSync),
        nameof(ActionText), nameof(IsInSync), nameof(HasFolder))]
    private GameState _state = state;

    [ObservableProperty] private Bitmap? _cover;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private double _progress;
    [ObservableProperty] private string _busyText = "";

    public Game Game => State.Game;
    public string Id => Game.Id;
    public string Name => Game.Name;
    public SyncStatus Status => State.Status;
    public bool IsInSync => Status == SyncStatus.InSync;
    public bool HasFolder => State.LocalPath is not null;

    public string Initials => string.Concat(
        Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(w => char.ToUpper(w[0])));

    public string StatusText => Status switch
    {
        SyncStatus.InSync => "In sync",
        SyncStatus.LocalNewer => Game.Head is null ? "Not uploaded yet" : "Newer on this PC",
        SyncStatus.CloudNewer => "Newer in the cloud",
        SyncStatus.Conflict => "Conflict",
        SyncStatus.NotOnThisPc => "Not on this PC",
        SyncStatus.Empty => "No saves yet",
        SyncStatus.NeedsFolder => "Needs a folder",
        _ => "Can't read saves",
    };

    public string StatusDetail => Status switch
    {
        SyncStatus.InSync => "This PC and the cloud have the same saves.",
        SyncStatus.LocalNewer when Game.Head is null => "Sync now to upload these saves for the first time.",
        SyncStatus.LocalNewer => "You've played since the last sync. Sync now to upload the new saves.",
        SyncStatus.CloudNewer => $"{Game.Head!.Device} has newer saves. Sync now to bring them here.",
        SyncStatus.Conflict => "The saves here and in the cloud are different, and both have changes. You choose which to keep.",
        SyncStatus.NotOnThisPc => "Your saves are in the cloud. Sync now to put them on this PC.",
        SyncStatus.Empty => "There are no save files here yet. Play a bit, then sync.",
        SyncStatus.NeedsFolder => "The original save location doesn't exist on this PC. Choose where the saves should go.",
        _ => State.Problem ?? "The save files couldn't be opened.",
    };

    public string LastSync => Game.Head is { } head ? $"Synced {Format.When(head.CreatedUtc)}" : "Never synced";

    public string CloudText => Game.Head is { } head
        ? $"{Format.Count(head.Files.Count, "file")}, {Format.Size(head.Size)}\n{Format.WhenCapital(head.CreatedUtc)} from {head.Device}"
        : "Nothing yet";

    public string LocalText => State.Local is { } local
        ? $"{Format.Count(local.Files.Count, "file")}, {Format.Size(local.Size)}\nLast change {Format.When(local.LastModifiedUtc)}"
        : "No saves here";

    public string PathText => State.LocalPath ?? Game.SavePath;
    public string ActionText => Status == SyncStatus.NeedsFolder ? "Choose folder" : "Sync now";

    public async Task LoadCoverAsync(SyncEngine engine, CancellationToken ct)
    {
        if (Game.Cover == _loadedCover)
            return;
        var wanted = Game.Cover;
        var bytes = await engine.GetCoverAsync(Game, ct);
        Cover = bytes is null ? null : new Bitmap(new MemoryStream(bytes));
        _loadedCover = wanted;
    }
}

public sealed class HistoryRow(HistoryItem item)
{
    public HistoryItem Item => item;
    public HistoryAction Action => item.Entry.Action;
    public string GameName => item.Entry.GameName;
    public bool CanRestore => item.CanRestore;
    public string Time => $"{item.Entry.WhenUtc.ToLocalTime():t}";
    public string When => Format.WhenCapital(item.Entry.WhenUtc);

    public string Summary
    {
        get
        {
            var text = Action switch
            {
                HistoryAction.Added => "Added on",
                HistoryAction.Uploaded => "Uploaded from",
                HistoryAction.Restored => "Restored on",
                _ => "Removed on",
            } + " " + item.Entry.Device;
            return item.Entry.Snapshot is { } s
                ? $"{text}  ·  {Format.Count(s.Files.Count, "file")}, {Format.Size(s.Size)}"
                : text;
        }
    }
}

public sealed record HistoryDay(string Title, List<HistoryRow> Rows);

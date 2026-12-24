using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SavefileSync.Core;
using SavefileSync.ViewModels;

namespace SavefileSync.Dialogs;

/// <summary>Adds a game, or edits one when <paramref name="game"/> is given.</summary>
public sealed partial class GameDialog : Dialog<bool>
{
    private static readonly string[] VagueNames = ["save", "saves", "savegame", "savegames", "saved", "savedata", "saved games"];

    private readonly IDesktop _desktop;
    private readonly GameViewModel? _game;
    private readonly Func<GameDialog, Task> _save;

    public GameDialog(IDesktop desktop, GameViewModel? game, Func<GameDialog, Task> save)
    {
        _desktop = desktop;
        _game = game;
        _save = save;
        _name = game?.Name ?? "";
        _path = game?.State.LocalPath ?? "";
        _cover = game?.Cover;
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private string _name;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyPropertyChangedFor(nameof(PathChanged))]
    private string _path;

    [ObservableProperty] private Bitmap? _cover;
    [ObservableProperty] private bool _forEveryPc;
    [ObservableProperty] private string? _error;

    public byte[]? NewCover { get; private set; }

    public bool IsNew => _game is null;
    public string Title => IsNew ? "Add a game" : $"Edit {_game!.Name}";
    public string SaveText => IsNew ? "Add game" : "Save changes";
    public bool CanPickFolder => _game?.Game.IsFile != true;
    public bool CanPickFile => _game?.Game.IsFile != false;
    public bool PathChanged => !IsNew && Path != (_game!.State.LocalPath ?? "");

    private bool CanSave => !string.IsNullOrWhiteSpace(Name) && (!IsNew || !string.IsNullOrWhiteSpace(Path));

    [RelayCommand]
    private async Task PickCoverAsync()
    {
        var file = await _desktop.PickFileAsync(
            "Choose a picture", null, "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif", "*.ico");
        if (file is null)
            return;
        try
        {
            NewCover = await Task.Run(() => Pictures.Prepare(file));
            Cover = new Bitmap(new MemoryStream(NewCover));
            Error = null;
        }
        catch (Exception e)
        {
            Error = Errors.Describe(e);
        }
    }

    [RelayCommand]
    private async Task PickFolderAsync() =>
        UsePath(await _desktop.PickFolderAsync("Choose the folder with the saves", Path));

    [RelayCommand]
    private async Task PickFileAsync() =>
        UsePath(await _desktop.PickFileAsync("Choose the save file", System.IO.Path.GetDirectoryName(Path)));

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        try
        {
            Error = null;
            await _save(this);
            Close(true);
        }
        catch (Exception e)
        {
            Error = Errors.Describe(e);
        }
    }

    public override void Dismiss()
    {
        if (!SaveCommand.IsRunning)
            base.Dismiss();
    }

    private void UsePath(string? path)
    {
        if (path is null)
            return;
        Path = path;
        if (string.IsNullOrWhiteSpace(Name))
            Name = GuessName(path);
    }

    private static string GuessName(string path)
    {
        var folder = Directory.Exists(path) ? path : System.IO.Path.GetDirectoryName(path);
        while (VagueNames.Contains(System.IO.Path.GetFileName(folder)?.ToLowerInvariant()))
            folder = System.IO.Path.GetDirectoryName(folder);
        return System.IO.Path.GetFileName(folder) ?? "";
    }
}

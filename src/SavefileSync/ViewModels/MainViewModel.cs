using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SavefileSync.Core;
using SavefileSync.Core.Cloud;
using SavefileSync.Dialogs;

namespace SavefileSync.ViewModels;

public enum Screen { Starting, Setup, SignIn, Offline, Library, History }

public sealed record Notice(string Text, bool IsError);

public sealed partial class MainViewModel(
    LocalStore local, PathMapper paths, ICloudAccount? account, IDesktop desktop, string device) : ObservableObject
{
    private static readonly TimeSpan NoticeTime = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan RecheckEvery = TimeSpan.FromSeconds(10);

    private ICloudAccount? _account = account;
    private SyncEngine? _engine;
    private CancellationTokenSource? _work;
    private CancellationTokenSource? _signIn;
    private Task _transfer = Task.CompletedTask;
    private DateTime _lastCheck;

    public ObservableCollection<GameViewModel> Games { get; } = [];
    public ObservableCollection<HistoryDay> History { get; } = [];
    public ObservableCollection<HistoryRow> Versions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSignedIn), nameof(IsLibrary), nameof(IsHistory), nameof(IsSetup),
        nameof(IsSignIn), nameof(IsStarting), nameof(IsOffline), nameof(ShowDetails))]
    private Screen _screen = Screen.Starting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDialog))]
    private Dialog? _dialog;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDetails))]
    private GameViewModel? _selected;

    /// <summary>Something is loading or syncing, so no other action may start.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(SyncCommand), nameof(SyncAllCommand), nameof(RefreshCommand),
        nameof(AddGameCommand), nameof(EditGameCommand), nameof(RemoveGameCommand), nameof(RestoreVersionCommand),
        nameof(SignOutCommand), nameof(ShowHistoryCommand))]
    private bool _isBusy;

    [ObservableProperty] private bool _canStop;
    [ObservableProperty] private Notice? _notice;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private bool _isEmpty;
    [ObservableProperty] private bool _hasNoHistory;
    [ObservableProperty] private bool _isWaitingForBrowser;
    [ObservableProperty] private string? _email;
    [ObservableProperty] private string _startError = "";

    public bool IsIdle => !IsBusy;
    public bool HasDialog => Dialog is not null;
    public bool IsStarting => Screen == Screen.Starting;
    public bool IsSetup => Screen == Screen.Setup;
    public bool IsSignIn => Screen == Screen.SignIn;
    public bool IsOffline => Screen == Screen.Offline;
    public bool IsLibrary => Screen == Screen.Library;
    public bool IsHistory => Screen == Screen.History;
    public bool IsSignedIn => IsLibrary || IsHistory;
    public bool ShowDetails => IsLibrary && Selected is not null;

    /// <summary>True while files are actually moving, not while a question is open.</summary>
    public bool IsTransferring => !_transfer.IsCompleted;

    [RelayCommand]
    public async Task StartAsync()
    {
        if (_account is null)
        {
            Screen = Screen.Setup;
            return;
        }

        Screen = Screen.Starting;
        try
        {
            if (await _account.ResumeAsync())
                await EnterLibraryAsync();
            else
                Screen = Screen.SignIn;
        }
        catch (Exception e)
        {
            StartError = Errors.Describe(e);
            Screen = Screen.Offline;
        }
    }

    [RelayCommand]
    private async Task ImportKeyAsync()
    {
        var file = await desktop.PickFileAsync("Choose the login key from Google", null, "*.json");
        if (file is null)
            return;
        try
        {
            _account = Accounts.Import(App.Options, file);
            Notice = null;
            await StartAsync();
        }
        catch (Exception e)
        {
            ShowError(e);
        }
    }

    [RelayCommand]
    private void OpenGoogleCloud() => desktop.OpenLink("https://console.cloud.google.com/auth/clients");

    [RelayCommand]
    private async Task SignInAsync()
    {
        _signIn = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        IsWaitingForBrowser = true;
        Notice = null;
        try
        {
            await _account!.SignInAsync(_signIn.Token);
            await EnterLibraryAsync();
        }
        catch (OperationCanceledException) when (_signIn.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            ShowError(e);
        }
        finally
        {
            IsWaitingForBrowser = false;
            _signIn.Dispose();
            _signIn = null;
        }
    }

    [RelayCommand]
    private void CancelSignIn() => _signIn?.Cancel();

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task SignOutAsync()
    {
        if (_account is null)
            return;
        await _account.SignOutAsync();
        LeaveLibrary();
    }

    [RelayCommand]
    private void ShowLibrary() => Screen = Screen.Library;

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task ShowHistoryAsync()
    {
        Screen = Screen.History;
        return RunAsync(LoadHistoryAsync);
    }

    [RelayCommand]
    private async Task SelectAsync(GameViewModel? game)
    {
        if (Selected is not null)
            Selected.IsSelected = false;
        Selected = game == Selected ? null : game;
        Versions.Clear();
        if (Selected is null)
            return;
        Selected.IsSelected = true;
        await LoadVersionsAsync(Selected);
    }

    [RelayCommand]
    private void OpenSaveFolder(GameViewModel game)
    {
        if (game.State.LocalPath is { } path)
            desktop.OpenFolder(game.Game.IsFile || !Directory.Exists(path) ? Path.GetDirectoryName(path)! : path);
    }

    [RelayCommand]
    private void OpenBackups()
    {
        Directory.CreateDirectory(local.Backups);
        desktop.OpenFolder(local.Backups);
    }

    [RelayCommand]
    private void DismissNotice() => Notice = null;

    [RelayCommand]
    private void Stop() => _work?.Cancel();

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task RefreshAsync() => RunAsync(async ct =>
    {
        await LoadGamesAsync(ct);
        if (IsHistory)
            await LoadHistoryAsync(ct);
    });

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task SyncAsync(GameViewModel game) => RunAsync(async ct =>
    {
        if (await SyncOneAsync(game, ct) is { } done)
            Notice = new Notice(done, false);
    });

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task SyncAllAsync() => RunAsync(async ct =>
    {
        await LoadGamesAsync(ct);
        var pending = Games.Where(g => g.Status is not (SyncStatus.InSync or SyncStatus.Empty)).ToList();
        var synced = 0;
        var problems = new List<string>();
        foreach (var game in pending)
        {
            try
            {
                if (await SyncOneAsync(game, ct) is not null)
                    synced++;
            }
            catch (SavefileSyncException e)
            {
                // One stubborn game shouldn't hold up the others.
                problems.Add($"{game.Name}: {e.Message}");
            }
        }

        if (problems.Count > 0)
            Notice = new Notice(string.Join("\n", problems), true);
        else if (pending.Count == 0)
            Notice = new Notice("Everything is already in sync.", false);
        else if (synced > 0)
            Notice = new Notice($"{Format.Count(synced, "game")} synced.", false);
    });

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task AddGameAsync()
    {
        GameState? added = null;
        var saved = await AskAsync(new GameDialog(desktop, null, async d =>
            added = await _engine!.AddAsync(d.Name, d.Path.Trim(), d.NewCover)));
        if (saved)
            await RunAsync(ct => ShowGameAsync(added!, ct));
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task EditGameAsync(GameViewModel game)
    {
        GameState? edited = null;
        var saved = await AskAsync(new GameDialog(desktop, game, async d =>
            edited = await _engine!.EditAsync(
                game.Id, d.Name, d.NewCover, d.PathChanged ? d.Path.Trim() : null, d.ForEveryPc)));
        if (saved)
            await RunAsync(ct => ShowGameAsync(edited!, ct));
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task RemoveGameAsync(GameViewModel game) => RunAsync(async ct =>
    {
        var sure = await AskAsync(new ConfirmDialog(
            $"Remove {game.Name}?",
            "This deletes its saves and older versions from the cloud, for all your PCs. The save files on this PC stay where they are.",
            "Remove from cloud", "Keep it"));
        if (!sure)
            return;
        await TransferAsync(_engine!.RemoveAsync(game.Id, ct));
        if (Selected == game)
            await SelectAsync(null);
        Games.Remove(game);
        UpdateSummary();
        Notice = new Notice($"{game.Name} was removed.", false);
    });

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task RestoreVersionAsync(HistoryRow row) => RunAsync(async ct =>
    {
        var game = Games.FirstOrDefault(g => g.Id == row.Item.Entry.GameId)
            ?? throw new SavefileSyncException("This game isn't in your library any more.");
        game.State = await _engine!.RefreshAsync(game.Id, ct);
        if (!await EnsureFolderAsync(game, ct))
            return;
        var plan = await _engine.PlanRestoreAsync(game.Game, row.Item.Entry.Snapshot, ct);
        if (plan.ChangesNothing)
        {
            Notice = new Notice("This PC already has exactly these saves.", false);
            return;
        }

        if (await AskAsync(new RestoreDialog(plan, canChangeFolder: false)) != RestoreAnswer.Restore)
            return;
        await RestoreAsync(game, plan, ct);
        Notice = new Notice(
            game.IsInSync
                ? $"{game.Name} was restored."
                : $"{game.Name} is back to the older version. Sync now to make it the current one in the cloud too.",
            false);
    });

    internal void SkipRecheckDelay() => _lastCheck = default;

    /// <summary>Called when the window gets focus, since the user may just have finished playing.</summary>
    public async Task RecheckAsync()
    {
        if (_engine is null || !IsSignedIn || IsBusy || HasDialog || DateTime.UtcNow - _lastCheck < RecheckEvery)
            return;
        _lastCheck = DateTime.UtcNow;
        foreach (var game in Games.ToList())
        {
            var before = game.State;
            var now = await _engine.CheckAsync(before.Game);
            if (game.State == before)
                game.State = now;
        }

        UpdateSummary();
    }

    /// <returns>False if the user wants to keep the window open.</returns>
    public async Task<bool> PrepareToCloseAsync()
    {
        if (!IsTransferring)
            return true;
        var stop = await AskAsync(new ConfirmDialog(
            "Still syncing", "If you close now, the sync that's running stops. Your saves stay as they were.",
            "Stop and close", "Keep syncing"));
        if (!stop)
            return false;
        _work?.Cancel();
        await Task.WhenAny(_transfer);
        return true;
    }

    /// <returns>What happened, or null if the user backed out.</returns>
    private async Task<string?> SyncOneAsync(GameViewModel game, CancellationToken ct)
    {
        game.State = await _engine!.RefreshAsync(game.Id, ct);
        if (!await EnsureFolderAsync(game, ct))
            return null;

        switch (game.Status)
        {
            case SyncStatus.InSync:
                return $"{game.Name} is already in sync.";

            case SyncStatus.Empty:
                throw new SavefileSyncException($"There are no save files in {game.PathText} yet.");

            case SyncStatus.Unreadable:
                throw new SavefileSyncException($"The save files couldn't be read. {game.State.Problem}");

            case SyncStatus.LocalNewer:
                await UploadAsync(game, false, ct);
                return $"{game.Name} was uploaded.";

            case SyncStatus.Conflict:
                var cloudPlan = await _engine.PlanRestoreAsync(game.Game, null, ct);
                switch (await AskAsync(new ConflictDialog(game.State, cloudPlan)))
                {
                    case ConflictAnswer.KeepLocal:
                        await UploadAsync(game, true, ct);
                        return $"{game.Name} was uploaded.";
                    case ConflictAnswer.KeepCloud:
                        await RestoreAsync(game, cloudPlan, ct);
                        return $"{game.Name} now has the saves from the cloud.";
                    default:
                        return null;
                }

            default:
                return await AskAndRestoreAsync(game, ct);
        }
    }

    private async Task<string?> AskAndRestoreAsync(GameViewModel game, CancellationToken ct)
    {
        var plan = await _engine!.PlanRestoreAsync(game.Game, null, ct);
        switch (await AskAsync(new RestoreDialog(plan, canChangeFolder: true)))
        {
            case RestoreAnswer.Restore:
                await RestoreAsync(game, plan, ct);
                return $"{game.Name} now has the saves from the cloud.";
            case RestoreAnswer.OtherFolder:
                // The new folder may already hold saves, so start over with a fresh status.
                await ChooseFolderAsync(game, ct);
                return await SyncOneAsync(game, ct);
            default:
                return null;
        }
    }

    private async Task<bool> EnsureFolderAsync(GameViewModel game, CancellationToken ct) =>
        game.Status != SyncStatus.NeedsFolder || await ChooseFolderAsync(game, ct);

    private async Task<bool> ChooseFolderAsync(GameViewModel game, CancellationToken ct)
    {
        var folder = await desktop.PickFolderAsync($"Where should {game.Name} saves go on this PC?", game.State.LocalPath);
        if (folder is null)
            return false;
        var path = game.Game.IsFile ? Path.Combine(folder, game.Game.EntryName) : folder;
        game.State = await _engine!.EditAsync(game.Id, game.Name, path: path, ct: ct);
        return true;
    }

    private async Task UploadAsync(GameViewModel game, bool replaceCloud, CancellationToken ct)
    {
        var progress = new Progress<double>(p => game.Progress = p);
        await ShowBusyAsync(game, "Uploading", _engine!.UploadAsync(game.Game, replaceCloud, progress, ct));
    }

    private Task RestoreAsync(GameViewModel game, RestorePlan plan, CancellationToken ct) =>
        ShowBusyAsync(game, "Restoring", _engine!.RestoreAsync(plan, ct));

    private async Task ShowBusyAsync(GameViewModel game, string text, Task<GameState> work)
    {
        game.Progress = 0;
        game.BusyText = text;
        game.IsBusy = true;
        try
        {
            await TransferAsync(work);
            game.State = await work;
        }
        finally
        {
            game.IsBusy = false;
        }

        UpdateSummary();
        if (Selected == game)
            await LoadVersionsAsync(game);
    }

    private async Task TransferAsync(Task work)
    {
        _transfer = work;
        CanStop = true;
        try
        {
            await work;
        }
        finally
        {
            CanStop = false;
        }
    }

    private async Task EnterLibraryAsync()
    {
        _engine = new SyncEngine(_account!.Store!, local, paths, device);
        Email = _account.Email;
        var ct = CancellationToken.None;
        await LoadGamesAsync(ct);
        Screen = Screen.Library;
    }

    private void LeaveLibrary()
    {
        _engine = null;
        Selected = null;
        Email = null;
        Games.Clear();
        History.Clear();
        Versions.Clear();
        Screen = Screen.SignIn;
    }

    private async Task LoadGamesAsync(CancellationToken ct)
    {
        var states = await _engine!.LoadAsync(ct);
        _lastCheck = DateTime.UtcNow;

        var known = Games.ToDictionary(g => g.Id);
        var selected = Selected?.Id;
        Games.Clear();
        foreach (var state in states)
        {
            if (known.TryGetValue(state.Game.Id, out var game))
                game.State = state;
            else
                game = new GameViewModel(state);
            Games.Add(game);
        }

        if (selected is not null && Games.All(g => g.Id != selected))
            await SelectAsync(null);
        UpdateSummary();
        await Task.WhenAll(Games.Select(g => LoadCoverAsync(g, ct)));
    }

    private async Task ShowGameAsync(GameState state, CancellationToken ct)
    {
        var game = Games.FirstOrDefault(g => g.Id == state.Game.Id);
        if (game is null)
        {
            game = new GameViewModel(state);
            var index = Games.TakeWhile(g => string.Compare(g.Name, game.Name, StringComparison.CurrentCultureIgnoreCase) < 0).Count();
            Games.Insert(index, game);
        }
        else
        {
            game.State = state;
        }

        UpdateSummary();
        await LoadCoverAsync(game, ct);
    }

    private async Task LoadCoverAsync(GameViewModel game, CancellationToken ct)
    {
        try
        {
            await game.LoadCoverAsync(_engine!, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // A missing picture isn't worth an error, the card shows initials instead.
        }
    }

    private async Task LoadVersionsAsync(GameViewModel game)
    {
        try
        {
            var items = await _engine!.HistoryAsync(game.Id, 20);
            if (Selected != game)
                return;
            Versions.Clear();
            foreach (var item in items.Where(i => i.Entry.Action != HistoryAction.Added))
                Versions.Add(new HistoryRow(item));
        }
        catch (Exception e)
        {
            ShowError(e);
        }
    }

    private async Task LoadHistoryAsync(CancellationToken ct)
    {
        var items = await _engine!.HistoryAsync(ct: ct);
        History.Clear();
        foreach (var day in items.GroupBy(i => i.Entry.WhenUtc.ToLocalTime().Date))
            History.Add(new HistoryDay(Format.Day(day.Key), day.Select(i => new HistoryRow(i)).ToList()));
        HasNoHistory = History.Count == 0;
    }

    private void UpdateSummary()
    {
        IsEmpty = Games.Count == 0;
        var waiting = Games.Count(g => g.Status is not (SyncStatus.InSync or SyncStatus.Empty));
        Summary = waiting switch
        {
            0 when Games.Count == 0 => "",
            0 when Games.All(g => g.Status == SyncStatus.Empty) => "No saves to sync yet",
            0 => "Everything is in sync",
            1 => "1 game is out of sync",
            _ => $"{waiting} games are out of sync",
        };
    }

    private async Task RunAsync(Func<CancellationToken, Task> work)
    {
        if (IsBusy || _engine is null)
            return;
        IsBusy = true;
        Notice = null;
        _work = new CancellationTokenSource();
        try
        {
            await work(_work.Token);
        }
        catch (OperationCanceledException) when (_work.IsCancellationRequested)
        {
            Notice = new Notice("Stopped. The sync that was running changed nothing.", false);
        }
        catch (Exception e)
        {
            ShowError(e);
            if (Errors.IsLoginExpired(e))
            {
                await _account!.SignOutAsync();
                LeaveLibrary();
            }
        }
        finally
        {
            _work.Dispose();
            _work = null;
            IsBusy = false;
        }
    }

    private async Task<T> AskAsync<T>(Dialog<T> dialog) where T : struct
    {
        // Closing the window can ask a question while another one is open.
        var previous = Dialog;
        Dialog = dialog;
        try
        {
            return await dialog.Answer;
        }
        finally
        {
            Dialog = previous;
        }
    }

    async partial void OnNoticeChanged(Notice? value)
    {
        // Errors stay until they're dismissed.
        if (value is null || value.IsError)
            return;
        await Task.Delay(NoticeTime);
        if (ReferenceEquals(Notice, value))
            Notice = null;
    }

    private void ShowError(Exception e) => Notice = new Notice(Errors.Describe(e), true);
}

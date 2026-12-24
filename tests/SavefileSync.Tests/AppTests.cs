using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SavefileSync.Core;
using SavefileSync.Core.Cloud;
using SavefileSync.Dialogs;
using SavefileSync.Tests;
using SavefileSync.ViewModels;
using SavefileSync.Views;
using SkiaSharp;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace SavefileSync.Tests;

public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHarfBuzz()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>
/// Drives the real window. Set SAVEFILESYNC_SHOTS to a folder to get a screenshot of every step.
/// </summary>
public sealed class AppTests : IDisposable
{
    private readonly World _world = new();
    private readonly Pc _alice;
    private readonly FakeDesktop _desktop = new();

    public AppTests() => _alice = _world.NewPc("alice");

    public void Dispose() => _world.Dispose();

    [AvaloniaFact]
    public async Task First_run_add_a_game_and_sync_it()
    {
        var (window, main) = Open(_alice);
        await main.StartAsync();
        Shoot(window, "empty");
        Assert.True(main.IsEmpty);

        _alice.Write("farm.sav", "spring 1");
        _desktop.Folder = _alice.Saves;
        _desktop.File = Picture("cover.png", 1600, 900, "#E2A04A", "#5B7F3A");
        Click(window, "Add game");
        await Until(() => main.Dialog is GameDialog);
        var dialog = (GameDialog)main.Dialog!;
        Assert.False(dialog.SaveCommand.CanExecute(null));
        await dialog.PickCoverCommand.ExecuteAsync(null);
        await dialog.PickFolderCommand.ExecuteAsync(null);
        Assert.Equal("Game", dialog.Name);
        dialog.Name = "SuperTuxKart";
        Shoot(window, "add");
        await dialog.SaveCommand.ExecuteAsync(null);
        await Until(() => main.IsIdle && main.Games.Count == 1);

        var game = main.Games[0];
        Assert.Equal(SyncStatus.LocalNewer, game.Status);
        Assert.NotNull(game.Cover);
        await main.SyncCommand.ExecuteAsync(game);
        Assert.True(game.IsInSync);
        await main.SelectCommand.ExecuteAsync(game);
        Shoot(window, "synced");
        Assert.Equal("Everything is in sync", main.Summary);
    }

    [AvaloniaFact]
    public async Task Bad_input_keeps_the_dialog_open_with_a_reason()
    {
        var (window, main) = Open(_alice);
        await main.StartAsync();
        var adding = main.AddGameCommand.ExecuteAsync(null);
        var dialog = (GameDialog)main.Dialog!;
        dialog.Name = "Everything";
        dialog.Path = _alice.Home;
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Contains("more than one game", dialog.Error);
        Shoot(window, "add-error");

        window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        await adding;
        Assert.Null(main.Dialog);
        Assert.Empty(main.Games);
    }

    [AvaloniaFact]
    public async Task New_pc_asks_before_restoring()
    {
        await SeedAsync("Mindustry");
        var bob = _world.NewPc("bob");
        bob.Write("Mindustry/slot1.sav", "old run");
        bob.Write("Mindustry/screenshots/old.png", "x");
        var (window, main) = Open(bob);
        await main.StartAsync();
        var game = main.Games.Single();

        // Different saves are already here, so this is a conflict and not a silent restore.
        var syncing = main.SyncCommand.ExecuteAsync(game);
        await Until(() => main.Dialog is ConflictDialog);
        Shoot(window, "conflict");
        main.Dialog!.Dismiss();
        await syncing;
        Assert.Equal("old run", bob.Read("Mindustry/slot1.sav"));

        await main.SelectCommand.ExecuteAsync(game);
        syncing = main.RestoreVersionCommand.ExecuteAsync(main.Versions.Single());
        await Until(() => main.Dialog is RestoreDialog);
        Shoot(window, "restore");
        Click(window, "Not now");
        await syncing;
        Assert.Equal("old run", bob.Read("Mindustry/slot1.sav"));

        syncing = main.RestoreVersionCommand.ExecuteAsync(main.Versions.Single());
        await Until(() => main.Dialog is RestoreDialog);
        Click(window, "Replace saves");
        await syncing;
        Assert.Equal("Mindustry save", bob.Read("Mindustry/slot1.sav"));
        Assert.True(game.IsInSync);
    }

    [AvaloniaFact]
    public async Task Sync_all_uploads_restores_and_reports_problems()
    {
        await SeedAsync("Mindustry", "Freeciv");
        var bob = _world.NewPc("bob");
        bob.Write("Widelands/z.sav", "z");
        await bob.Engine.AddAsync("Widelands", Path.Combine(bob.Saves, "Widelands"));
        var (window, main) = Open(bob);
        await main.StartAsync();
        Assert.Equal("3 games are out of sync", main.Summary);

        var syncing = main.SyncAllCommand.ExecuteAsync(null);
        await Until(() => main.Dialog is RestoreDialog);
        Click(window, "Add saves");
        await Until(() => main.Dialog is RestoreDialog { Title: var t } && t.Contains("Mindustry"));
        Click(window, "Not now");
        await syncing;

        Assert.Equal("Freeciv save", bob.Read("Freeciv/slot1.sav"));
        Assert.False(bob.Has("Mindustry/slot1.sav"));
        Assert.Equal("1 game is out of sync", main.Summary);
        Assert.Equal("2 games synced.", main.Notice!.Text);
    }

    [AvaloniaFact]
    public async Task Restore_can_go_to_another_folder()
    {
        await SeedAsync("Mindustry");
        var bob = _world.NewPc("bob");
        var (_, main) = Open(bob);
        await main.StartAsync();
        _desktop.Folder = Path.Combine(bob.Home, "Elsewhere");
        Directory.CreateDirectory(_desktop.Folder);

        var syncing = main.SyncCommand.ExecuteAsync(main.Games.Single());
        await Until(() => main.Dialog is RestoreDialog);
        var first = (RestoreDialog)main.Dialog!;
        first.OtherFolderCommand.Execute(null);
        await Until(() => main.Dialog is RestoreDialog d && d != first);
        ((RestoreDialog)main.Dialog!).RestoreCommand.Execute(null);
        await syncing;
        Assert.True(File.Exists(Path.Combine(_desktop.Folder, "slot1.sav")));
    }

    [AvaloniaFact]
    public async Task Full_library_and_history()
    {
        await SeedAsync("Freeciv", "Mindustry", "Naev", "SuperTuxKart", "The Battle for Wesnoth: Heir to the Throne");
        var bob = _world.NewPc("bob");
        var states = await _alice.Engine.LoadAsync();
        var colours = new[] { ("#7A4FA3", "#E58FB1"), ("#8C1F28", "#F0803C"), ("#1F3A5F", "#9CC5E8"), ("#E2A04A", "#5B7F3A") };
        for (var i = 0; i < 4; i++)
        {
            var picture = Picture($"c{i}.png", 900, i == 1 ? 1300 : 600, colours[i].Item1, colours[i].Item2);
            await _alice.Engine.EditAsync(states[i].Game.Id, states[i].Game.Name, Pictures.Prepare(picture));
        }

        await bob.Engine.RestoreAsync(await bob.Engine.PlanRestoreAsync(states[1].Game));
        bob.Write("Mindustry/slot1.sav", "bob run");
        await bob.Engine.UploadAsync((await bob.Engine.RefreshAsync(states[1].Game.Id)).Game);
        _alice.Write("Freeciv/slot1.sav", "newer");
        Directory.Delete(Path.Combine(_alice.Saves, "Naev"), recursive: true);

        var (window, main) = Open(_alice);
        await main.StartAsync();
        Assert.Equal(
            [SyncStatus.LocalNewer, SyncStatus.CloudNewer, SyncStatus.NotOnThisPc, SyncStatus.InSync, SyncStatus.InSync],
            main.Games.Select(g => g.Status));
        Shoot(window, "library");
        await main.SelectCommand.ExecuteAsync(main.Games[1]);
        Shoot(window, "details");
        window.Width = 860;
        window.Height = 560;
        Shoot(window, "small");
        window.Width = 1160;
        window.Height = 760;

        await main.ShowHistoryCommand.ExecuteAsync(null);
        Shoot(window, "history");
        Assert.Equal(12, main.History.Sum(d => d.Rows.Count));

        main.ShowLibraryCommand.Execute(null);
        var removing = main.RemoveGameCommand.ExecuteAsync(main.Games[4]);
        await Until(() => main.Dialog is ConfirmDialog);
        Shoot(window, "remove");
        Click(window, "Remove from cloud");
        await removing;
        Assert.Equal(4, main.Games.Count);
    }

    [AvaloniaFact]
    public async Task Coming_back_to_the_window_notices_new_saves()
    {
        await SeedAsync("Mindustry");
        var (_, main) = Open(_alice);
        await main.StartAsync();
        Assert.True(main.Games[0].IsInSync);
        _alice.Write("Mindustry/slot1.sav", "another run");
        main.SkipRecheckDelay();
        await main.RecheckAsync();
        Assert.Equal(SyncStatus.LocalNewer, main.Games[0].Status);
    }

    [AvaloniaFact]
    public async Task Stopping_and_closing_mid_upload()
    {
        await SeedAsync("Mindustry");
        _alice.Write("Mindustry/slot1.sav", "another run");
        var slow = new SlowStore(new FolderStore(_world.CloudFolder));
        var (window, main) = Open(_alice, new TestAccount(slow));
        await main.StartAsync();

        var syncing = main.SyncCommand.ExecuteAsync(main.Games[0]);
        await slow.Started;
        Assert.True(main.IsTransferring);
        Shoot(window, "uploading");
        window.Close();
        await Until(() => main.Dialog is ConfirmDialog);
        Assert.True(window.IsVisible);
        Click(window, "Stop and close");
        await syncing;
        await Until(() => !window.IsVisible);

        var bob = _world.NewPc("bob");
        Assert.Equal("Mindustry save{}".Length, (await bob.State()).Game.Head!.Size);
    }

    [AvaloniaFact]
    public async Task Setup_sign_in_and_offline_screens()
    {
        var (window, main) = Open(_alice, null);
        await main.StartAsync();
        Assert.True(main.IsSetup);
        Shoot(window, "setup");

        var account = new TestAccount(new FolderStore(_world.CloudFolder)) { SignedIn = false };
        (window, main) = Open(_alice, account);
        await main.StartAsync();
        Assert.True(main.IsSignIn);
        Shoot(window, "signin");
        Click(window, "Continue with Google");
        await Until(() => main.IsSignedIn);
        await main.SignOutCommand.ExecuteAsync(null);
        Assert.True(main.IsSignIn);

        account.Failure = new HttpRequestException("no route");
        await main.StartAsync();
        Assert.True(main.IsOffline);
        Assert.Contains("internet connection", main.StartError);
        Shoot(window, "offline");
    }

    private async Task SeedAsync(params string[] names)
    {
        foreach (var name in names)
        {
            var folder = name.Replace(":", "");
            _alice.Write($"{folder}/slot1.sav", $"{name} save");
            _alice.Write($"{folder}/profile/settings.json", "{}");
            var state = await _alice.Engine.AddAsync(name, Path.Combine(_alice.Saves, folder));
            await _alice.Engine.UploadAsync(state.Game);
        }
    }

    private (MainWindow, MainViewModel) Open(Pc pc) =>
        Open(pc, new TestAccount(new FolderStore(_world.CloudFolder)));

    private (MainWindow, MainViewModel) Open(Pc pc, ICloudAccount? account)
    {
        var main = new MainViewModel(pc.Local, pc.Paths, account, _desktop, Path.GetFileName(pc.Home) + "-pc");
        var window = new MainWindow { DataContext = main };
        window.Show();
        return (window, main);
    }

    private string Picture(string name, int width, int height, string from, string to)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        using var paint = new SKPaint();
        paint.Shader = SKShader.CreateLinearGradient(
            new SKPoint(0, 0), new SKPoint(width, height),
            [SKColor.Parse(from), SKColor.Parse(to)], SKShaderTileMode.Clamp);
        surface.Canvas.DrawPaint(paint);
        paint.Shader = null;
        paint.Color = SKColors.White.WithAlpha(70);
        surface.Canvas.DrawCircle(width * 0.7f, height * 0.4f, height * 0.22f, paint);
        var path = Path.Combine(_world.Root, name);
        using var file = File.Create(path);
        surface.Snapshot().Encode().SaveTo(file);
        return path;
    }

    private static void Click(Window window, string text)
    {
        Dispatcher.UIThread.RunJobs();
        var button = window.GetVisualDescendants().OfType<Button>().First(b =>
            b is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true }
            && (b.Content as string == text || b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text)));
        var middle = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseDown(middle, MouseButton.Left);
        window.MouseUp(middle, MouseButton.Left);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
            await Task.Delay(10);
        Assert.True(condition());
    }

    private static void Shoot(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("SAVEFILESYNC_SHOTS") is not { } folder)
            return;
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(20);
        window.CaptureRenderedFrame()!.Save(Path.Combine(folder, name + ".png"), new PngBitmapEncoderOptions());
    }
}

public sealed class FakeDesktop : IDesktop
{
    public string? Folder { get; set; }
    public string? File { get; set; }

    public Task<string?> PickFolderAsync(string title, string? start = null) => Task.FromResult(Folder);

    public Task<string?> PickFileAsync(string title, string? start = null, params string[] patterns) =>
        Task.FromResult(File);

    public void OpenFolder(string path) { }
    public void OpenLink(string url) { }
}

public sealed class TestAccount(ICloudStore store) : ICloudAccount
{
    public bool SignedIn { get; set; } = true;
    public Exception? Failure { get; set; }
    public ICloudStore? Store => SignedIn ? store : null;
    public string? Email => "player@example.com";

    public Task<bool> ResumeAsync(CancellationToken ct = default) =>
        Failure is null ? Task.FromResult(SignedIn) : Task.FromException<bool>(Failure);

    public Task SignInAsync(CancellationToken ct = default)
    {
        SignedIn = true;
        return Task.CompletedTask;
    }

    public Task SignOutAsync()
    {
        SignedIn = false;
        return Task.CompletedTask;
    }
}

/// <summary>Uploads that hang halfway until they're cancelled.</summary>
public sealed class SlowStore(ICloudStore inner) : ICloudStore
{
    private readonly TaskCompletionSource _started = new();

    public Task Started => _started.Task;

    public Task<List<CloudFile>> ListAsync(CancellationToken ct) => inner.ListAsync(ct);
    public Task DeleteAsync(string name, CancellationToken ct) => inner.DeleteAsync(name, ct);

    public Task<bool> DownloadAsync(string name, Stream destination, CancellationToken ct) =>
        inner.DownloadAsync(name, destination, ct);

    public async Task UploadAsync(string name, Stream content, IProgress<long>? progress, CancellationToken ct)
    {
        progress?.Report(content.Length / 2);
        _started.TrySetResult();
        await Task.Delay(Timeout.Infinite, ct);
    }
}

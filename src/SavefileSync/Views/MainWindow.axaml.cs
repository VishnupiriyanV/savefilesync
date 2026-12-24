using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SavefileSync.ViewModels;

namespace SavefileSync.Views;

public partial class MainWindow : Window, IDesktop
{
    private bool _readyToClose;

    public MainWindow()
    {
        InitializeComponent();
        Activated += async (_, _) =>
        {
            if (Main is { } main)
                await main.RecheckAsync();
        };

        // Move the keyboard into a dialog as soon as it opens.
        DialogLayer.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && DialogLayer.IsVisible)
                Dispatcher.UIThread.Post(() => DialogHost.MoveFocusInside(), DispatcherPriority.Loaded);
        };
    }

    private MainViewModel? Main => DataContext as MainViewModel;

    public async Task<string?> PickFolderAsync(string title, string? start = null)
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            SuggestedStartLocation = await FindStartAsync(start),
        });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }

    public async Task<string?> PickFileAsync(string title, string? start = null, params string[] patterns)
    {
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            SuggestedStartLocation = await FindStartAsync(start),
            FileTypeFilter = patterns.Length == 0 ? null : [new FilePickerFileType(title) { Patterns = patterns }],
        });
        return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
    }

    public void OpenFolder(string path)
    {
        if (Directory.Exists(path))
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    public void OpenLink(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && Main?.Dialog is { } dialog)
        {
            dialog.Dismiss();
            e.Handled = true;
        }
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_readyToClose || Main is not { IsTransferring: true } main)
            return;
        e.Cancel = true;
        if (await main.PrepareToCloseAsync())
        {
            _readyToClose = true;
            Close();
        }
    }

    private async Task<IStorageFolder?> FindStartAsync(string? path)
    {
        // Fall back to the nearest folder that exists.
        while (!string.IsNullOrEmpty(path) && !Directory.Exists(path))
            path = Path.GetDirectoryName(path);
        return string.IsNullOrEmpty(path) ? null : await StorageProvider.TryGetFolderFromPathAsync(path);
    }
}

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using SavefileSync.Core;
using SavefileSync.ViewModels;
using SavefileSync.Views;

namespace SavefileSync;

public partial class App : Application
{
    public static Options Options { get; set; } = new(LocalStore.DefaultRoot, null);

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            var local = new LocalStore(Options.DataFolder);
            local.CleanTemp();
            var main = new MainViewModel(
                local, PathMapper.ForThisPc(), Accounts.Create(Options), window, Environment.MachineName);
            window.DataContext = main;
            window.Opened += async (_, _) => await main.StartAsync();
            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}

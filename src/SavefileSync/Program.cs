using System.Runtime.InteropServices;
using Avalonia;
using SavefileSync.Core;

namespace SavefileSync;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var options = Options.Parse(args);
        Directory.CreateDirectory(options.DataFolder);

        // Two copies syncing at once would trip over each other's state.
        using var running = TryLock(Path.Combine(options.DataFolder, "running.lock"));
        if (running is null)
        {
            if (OperatingSystem.IsWindows())
                MessageBox(0, "Savefile Sync is already open.", "Savefile Sync", 0x40);
            return 1;
        }

        App.Options = options;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(nint owner, string text, string title, uint type);

    private static FileStream? TryLock(string path)
    {
        try
        {
            return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }
}

/// <param name="CloudFolder">Stand-in for Google Drive, for trying the app without an account.</param>
public sealed record Options(string DataFolder, string? CloudFolder)
{
    public static Options Parse(string[] args)
    {
        string? Value(string name)
        {
            var i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? Path.GetFullPath(args[i + 1]) : null;
        }

        return new Options(Value("--data") ?? LocalStore.DefaultRoot, Value("--cloud-folder"));
    }
}

using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace SavefileSync.Core;

/// <summary>
/// Translates between real paths and portable ones, so a save folder under C:\Users\alice
/// lands in the right place on a PC where the user is called bob.
/// </summary>
public sealed class PathMapper
{
    private static readonly StringComparison Comparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly List<(string Token, string Path)> _folders;

    public PathMapper(IEnumerable<KeyValuePair<string, string>> folders)
    {
        // Longest first, otherwise {Home} would swallow everything below it.
        _folders = folders
            .Where(f => !string.IsNullOrWhiteSpace(f.Value))
            .Select(f => (f.Key, Clean(f.Value)))
            .OrderByDescending(f => f.Item2.Length)
            .ToList();
    }

    public static PathMapper ForThisPc()
    {
        var folders = new Dictionary<string, string>
        {
            ["Home"] = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ["AppData"] = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            ["LocalAppData"] = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            ["Documents"] = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            ["ProgramData"] = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            ["PublicDocuments"] = Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments),
        };

        if (OperatingSystem.IsWindows())
        {
            folders["LocalLow"] = KnownFolder("A520A1A4-1780-4FF6-BD18-167343C5AF16");
            folders["SavedGames"] = KnownFolder("4C5C32FF-BB9D-43B0-B5B4-2D72E54EAAA4");
            using var steam = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            folders["Steam"] = steam?.GetValue("SteamPath") as string ?? "";
        }

        return new PathMapper(folders);
    }

    public string ToPortable(string path)
    {
        path = Clean(path);
        foreach (var (token, folder) in _folders)
        {
            if (IsSameOrInside(path, folder))
                return ("{" + token + "}" + path[folder.Length..]).Replace('\\', '/');
        }

        return OperatingSystem.IsWindows() ? path.Replace('\\', '/') : path;
    }

    /// <summary>Returns null when the path has no meaning on this PC, like a drive that isn't there.</summary>
    public string? ToLocal(string portable)
    {
        if (portable.Split('/', '\\').Contains(".."))
            return null;

        var path = portable;
        if (portable.StartsWith('{'))
        {
            var end = portable.IndexOf('}');
            if (end < 0)
                return null;
            var token = portable[1..end];
            var folder = _folders.FirstOrDefault(f => f.Token == token).Path;
            if (folder is null)
                return null;
            path = folder + portable[(end + 1)..];
        }

        path = path.Replace('/', Path.DirectorySeparatorChar);
        if (!Path.IsPathFullyQualified(path) || !Directory.Exists(Path.GetPathRoot(path)))
            return null;
        return Clean(path);
    }

    /// <summary>
    /// True for places like the home folder or a drive root. Restoring mirrors the
    /// folder, so pointing it at one of these would be a disaster.
    /// </summary>
    public bool IsTooBroad(string path)
    {
        path = Clean(path);
        return Path.GetPathRoot(path) == path || _folders.Any(f => IsSameOrInside(f.Path, path));
    }

    public static bool SamePath(string a, string b) => string.Equals(Clean(a), Clean(b), Comparison);

    private static bool IsSameOrInside(string path, string folder)
    {
        if (!path.StartsWith(folder, Comparison))
            return false;
        return path.Length == folder.Length
            || Path.EndsInDirectorySeparator(folder)
            || path[folder.Length] == Path.DirectorySeparatorChar;
    }

    private static string Clean(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static string KnownFolder(string id) =>
        SHGetKnownFolderPath(new Guid(id), 0, 0, out var path) == 0 ? path : "";

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(
        [MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, nint token, out string path);
}

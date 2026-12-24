namespace SavefileSync.ViewModels;

/// <summary>The bits of the operating system the view models need.</summary>
public interface IDesktop
{
    Task<string?> PickFolderAsync(string title, string? start = null);
    Task<string?> PickFileAsync(string title, string? start = null, params string[] patterns);
    void OpenFolder(string path);
    void OpenLink(string url);
}

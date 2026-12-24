using SavefileSync.Core;
using SavefileSync.Core.Cloud;

namespace SavefileSync.Tests;

/// <summary>A cloud and any number of pretend PCs, all in one temp folder.</summary>
public sealed class World : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("savefilesync-").FullName;
    public string CloudFolder => Path.Combine(Root, "cloud");

    public Pc NewPc(string user, Func<ICloudStore, ICloudStore>? wrap = null)
    {
        ICloudStore cloud = new FolderStore(CloudFolder);
        return new Pc(Path.Combine(Root, user), user, wrap?.Invoke(cloud) ?? cloud);
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}

public sealed class Pc
{
    public Pc(string root, string user, ICloudStore cloud)
    {
        Home = Path.Combine(root, "Users", user);
        AppData = Path.Combine(Home, "AppData", "Roaming");
        Directory.CreateDirectory(AppData);
        Paths = new PathMapper(new Dictionary<string, string> { ["Home"] = Home, ["AppData"] = AppData });
        Local = new LocalStore(Path.Combine(root, "savefilesync"));
        Engine = new SyncEngine(cloud, Local, Paths, user + "-pc");
    }

    public string Home { get; }
    public string AppData { get; }
    public PathMapper Paths { get; }
    public LocalStore Local { get; }
    public SyncEngine Engine { get; }

    public string Saves => Path.Combine(AppData, "Game");

    public void Write(string name, string content)
    {
        var path = Path.Combine(Saves, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    public string Read(string name) => File.ReadAllText(Path.Combine(Saves, name));
    public bool Has(string name) => File.Exists(Path.Combine(Saves, name));

    public async Task<GameState> State() => (await Engine.LoadAsync()).Single();

    public async Task<GameState> Upload(bool replaceCloud = false) =>
        await Engine.UploadAsync((await State()).Game, replaceCloud);

    public async Task<GameState> Restore(Snapshot? snapshot = null) =>
        await Engine.RestoreAsync(await Engine.PlanRestoreAsync((await State()).Game, snapshot));
}

using System.Text.Json;
using SavefileSync.Core;
using SavefileSync.Core.Cloud;

namespace SavefileSync;

public static class Accounts
{
    private const string KeyFile = "client_secret.json";

    /// <summary>Null when there is no Google login key yet.</summary>
    public static ICloudAccount? Create(Options options)
    {
        if (options.CloudFolder is not null)
            return new FolderAccount(options.CloudFolder);

        var saved = Path.Combine(options.DataFolder, KeyFile);
        using var key = File.Exists(saved)
            ? File.OpenRead(saved)
            : typeof(Accounts).Assembly.GetManifestResourceStream(KeyFile);
        return key is null ? null : new GoogleAccount(key, Path.Combine(options.DataFolder, "login"));
    }

    /// <summary>Checks a downloaded key and keeps a copy of it.</summary>
    public static ICloudAccount Import(Options options, string path)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            if (!json.RootElement.TryGetProperty("installed", out var key) || !key.TryGetProperty("client_id", out _))
                throw new SavefileSyncException("That isn't a desktop app login key. In Google Cloud, create the OAuth client with type \"Desktop app\".");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new SavefileSyncException("That file isn't a Google login key. It should be the JSON file you downloaded.", e);
        }

        File.Copy(path, Path.Combine(options.DataFolder, KeyFile), overwrite: true);
        return Create(options)!;
    }
}

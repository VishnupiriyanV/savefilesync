using System.Security.Cryptography;
using System.Text.Json;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Drive.v3;
using Google.Apis.Services;
using Google.Apis.Util.Store;

namespace SavefileSync.Core.Cloud;

/// <summary>Where the saves go and who is signed in there.</summary>
public interface ICloudAccount
{
    ICloudStore? Store { get; }
    string? Email { get; }

    /// <summary>Picks up the login from last time. False means the user has to sign in.</summary>
    Task<bool> ResumeAsync(CancellationToken ct = default);

    Task SignInAsync(CancellationToken ct = default);
    Task SignOutAsync();
}

public sealed class GoogleAccount(Stream clientSecret, string tokenFolder) : ICloudAccount
{
    private const string User = "me";
    private static readonly string[] Scopes = [DriveService.Scope.DriveAppdata];

    private readonly ClientSecrets _secrets = GoogleClientSecrets.FromStream(clientSecret).Secrets;
    private readonly TokenStore _tokens = new(tokenFolder);
    private UserCredential? _credential;
    private DriveService? _drive;

    public ICloudStore? Store { get; private set; }
    public string? Email { get; private set; }

    public async Task<bool> ResumeAsync(CancellationToken ct = default)
    {
        var token = await _tokens.GetAsync<TokenResponse>(User);
        if (token?.RefreshToken is null)
            return false;

        var flow = new GoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer
        {
            ClientSecrets = _secrets,
            Scopes = Scopes,
            DataStore = _tokens,
        });
        var credential = new UserCredential(flow, User, token);
        try
        {
            await credential.GetAccessTokenForRequestAsync(cancellationToken: ct);
        }
        catch (TokenResponseException e) when (e.Error?.Error == "invalid_grant")
        {
            await _tokens.ClearAsync();
            return false;
        }

        await ConnectAsync(credential, ct);
        return true;
    }

    public async Task SignInAsync(CancellationToken ct = default)
    {
        // Opens the browser and waits for Google to send the user back to localhost.
        var credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(_secrets, Scopes, User, ct, _tokens);

        // Google lets people untick the Drive permission on the consent page.
        if (credential.Token.Scope is { } granted && !granted.Contains(Scopes[0]))
        {
            await _tokens.ClearAsync();
            throw new SavefileSyncException("Savefile Sync needs the Google Drive permission to store your saves. Sign in again and leave it ticked.");
        }

        await ConnectAsync(credential, ct);
    }

    public async Task SignOutAsync()
    {
        // Only forget the login here. Revoking it would sign out the user's other PCs too.
        await _tokens.ClearAsync();
        _drive?.Dispose();
        _drive = null;
        _credential = null;
        Store = null;
        Email = null;
    }

    private async Task ConnectAsync(UserCredential credential, CancellationToken ct)
    {
        _credential = credential;
        _drive = new DriveService(new BaseClientService.Initializer
        {
            HttpClientInitializer = _credential,
            ApplicationName = "Savefile Sync",
        });
        Store = new DriveStore(_drive);

        var about = _drive.About.Get();
        about.Fields = "user(emailAddress)";
        Email = (await about.ExecuteAsync(ct)).User?.EmailAddress;
    }
}

/// <summary>Uses a folder instead of Google, for trying things out without an account.</summary>
public sealed class FolderAccount(string folder) : ICloudAccount
{
    public ICloudStore? Store { get; private set; }
    public string? Email => "Local test cloud";

    public Task<bool> ResumeAsync(CancellationToken ct = default)
    {
        Store = new FolderStore(folder);
        return Task.FromResult(true);
    }

    public Task SignInAsync(CancellationToken ct = default) => ResumeAsync(ct);

    public Task SignOutAsync()
    {
        Store = null;
        return Task.CompletedTask;
    }
}

/// <summary>Keeps the Google login on disk, encrypted for the current Windows user.</summary>
internal sealed class TokenStore(string folder) : IDataStore
{
    public Task StoreAsync<T>(string key, T value)
    {
        Directory.CreateDirectory(folder);
        var data = JsonSerializer.SerializeToUtf8Bytes(value);
        if (OperatingSystem.IsWindows())
            data = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);

        var path = PathFor(key);
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        using var file = new FileStream(path, options);
        file.Write(data);
        return Task.CompletedTask;
    }

    public Task<T> GetAsync<T>(string key)
    {
        var path = PathFor(key);
        if (!File.Exists(path))
            return Task.FromResult<T>(default!);
        try
        {
            var data = File.ReadAllBytes(path);
            if (OperatingSystem.IsWindows())
                data = ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);
            return Task.FromResult(JsonSerializer.Deserialize<T>(data)!);
        }
        catch (Exception e) when (e is CryptographicException or JsonException)
        {
            return Task.FromResult<T>(default!);
        }
    }

    public Task DeleteAsync<T>(string key)
    {
        File.Delete(PathFor(key));
        return Task.CompletedTask;
    }

    public Task ClearAsync()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    private string PathFor(string key) => Path.Combine(folder, key + ".login");
}

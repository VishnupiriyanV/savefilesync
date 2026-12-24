using System.Text;
using Google.Apis.Auth.OAuth2.Responses;
using SavefileSync.Core.Cloud;
using Xunit;

namespace SavefileSync.Tests;

public sealed class GoogleAccountTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("savefilesync-login-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Login_survives_a_restart()
    {
        var token = new TokenResponse
        {
            AccessToken = "access",
            RefreshToken = "refresh",
            Scope = "https://www.googleapis.com/auth/drive.appdata",
            TokenType = "Bearer",
            ExpiresInSeconds = 3599,
            IssuedUtc = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
        };
        await new TokenStore(_folder).StoreAsync("me", token);

        var read = await new TokenStore(_folder).GetAsync<TokenResponse>("me");
        Assert.Equal(token.AccessToken, read.AccessToken);
        Assert.Equal(token.RefreshToken, read.RefreshToken);
        Assert.Equal(token.Scope, read.Scope);
        Assert.Equal(token.ExpiresInSeconds, read.ExpiresInSeconds);
        Assert.Equal(token.IssuedUtc, read.IssuedUtc);
        Assert.Equal(DateTimeKind.Utc, read.IssuedUtc.Kind);
    }

    [Fact]
    public async Task First_start_needs_a_sign_in()
    {
        const string Key = """
            {"installed":{"client_id":"id.apps.googleusercontent.com","client_secret":"x",
            "auth_uri":"https://accounts.google.com/o/oauth2/auth","token_uri":"https://oauth2.googleapis.com/token",
            "redirect_uris":["http://localhost"]}}
            """;
        var account = new GoogleAccount(new MemoryStream(Encoding.UTF8.GetBytes(Key)), Path.Combine(_folder, "none"));
        Assert.False(await account.ResumeAsync());
        Assert.Null(account.Store);
    }
}

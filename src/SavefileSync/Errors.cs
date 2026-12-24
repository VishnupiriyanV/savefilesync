using System.Net;
using System.Net.Sockets;
using Google;
using Google.Apis.Auth.OAuth2.Responses;
using SavefileSync.Core;

namespace SavefileSync;

public static class Errors
{
    public static bool IsLoginExpired(Exception e) => e is TokenResponseException { Error.Error: "invalid_grant" };

    public static string Describe(Exception e) => e switch
    {
        SavefileSyncException => e.Message,
        TokenResponseException { Error.Error: "access_denied" } => "Google sign-in was cancelled.",
        TokenResponseException when IsLoginExpired(e) => "Your Google login has expired. Sign in again to keep syncing.",
        TokenResponseException t => $"Google refused the login: {t.Error?.ErrorDescription ?? t.Error?.Error}",
        GoogleApiException g when Reason(g) == "storageQuotaExceeded" =>
            "Your Google Drive is full. Free up some space and sync again.",
        GoogleApiException g when Reason(g) == "accessNotConfigured" =>
            "The Google Drive API isn't turned on for this login key. Enable it in Google Cloud and try again.",
        GoogleApiException { HttpStatusCode: HttpStatusCode.TooManyRequests } =>
            "Google Drive is asking us to slow down. Try again in a minute.",
        GoogleApiException g => $"Google Drive returned an error: {g.Error?.Message ?? g.Message}",
        HttpRequestException or SocketException or TimeoutException or TaskCanceledException =>
            "Can't reach Google Drive. Check your internet connection and try again.",
        UnauthorizedAccessException => $"Windows wouldn't allow that. {e.Message}",
        _ => e.Message,
    };

    private static string? Reason(GoogleApiException e) => e.Error?.Errors?.FirstOrDefault()?.Reason;
}

using System.Net;
using System.Net.Http;
using SteamKit2;
using STS2Mobile.Steam.Auth;
using STS2Mobile.Steam.Connection;
using STS2Mobile.Steam.Network;

namespace STS2Mobile.Launcher;

/// <summary>
/// Turns Steam Cloud transfer and listing failures into messages that say what to do, without signed URL paths or tokens.
/// </summary>
public static class CloudDiagnostics
{
    public static string Describe(Exception error, string operation, string device = "iPhone")
    {
        if (error is NetworkPolicyException policy)
        {
            string host = string.IsNullOrEmpty(policy.Destination) ? "an unrecognized server" : policy.Destination;
            return policy.Failure switch
            {
                NetworkPolicyFailure.Redirect =>
                    $"Steam Cloud redirected the {operation} to {host}, which this app does not follow. Try again, or report this address if it keeps happening.",
                NetworkPolicyFailure.InvalidDestination =>
                    $"Steam Cloud tried to use {host}, which is outside this app's allowed storage hosts. Report this address so it can be reviewed.",
                _ => $"The {operation} was blocked by this app's network policy ({policy.Failure}, {host}).",
            };
        }
        if (error is SteamTokenUnavailableException token)
            return token.InnerException == null
                ? $"The Steam sign-in on this {device} can no longer be read. Sign in again under Steam account."
                : "Steam Cloud was not used because the stored sign-in was not unlocked. Try again and complete Face ID or passcode verification.";
        if (error is SteamLoginFailedException login)
            return SignInFailure.Describe(login, device);
        if (error is CloudRequestException cloud)
            return cloud.Result switch
            {
                EResult.LimitExceeded or EResult.DiskFull => "Your Steam Cloud storage quota for Slay the Spire 2 is full.",
                EResult.AccessDenied or EResult.NotLoggedOn or EResult.InvalidLoginAuthCode =>
                    "Steam refused the Cloud request (" + cloud.Result + "). Sign in again under Steam account.",
                EResult.TooManyPending or EResult.Busy or EResult.ServiceUnavailable or EResult.TryAnotherCM or EResult.RateLimitExceeded =>
                    "Steam Cloud is busy right now (" + cloud.Result + "). Wait a moment and try again.",
                EResult.RemoteFileConflict =>
                    "Steam Cloud reported a file conflict. Try Get from Steam Cloud first, or wait for your other device to finish syncing.",
                EResult.FileNotFound =>
                    "A file listed by Steam Cloud is no longer there. Try again to refresh the list.",
                _ => $"Steam Cloud refused the {operation} ({cloud.Method}: {cloud.Result}). Try again.",
            };
        if (error is HttpRequestException http)
            return http.StatusCode switch
            {
                HttpStatusCode.Forbidden =>
                    $"Steam Cloud storage refused the {operation} (HTTP 403). The signed transfer link may have expired; try again.",
                HttpStatusCode.NotFound =>
                    $"A file was not found on Steam Cloud storage (HTTP 404). Try again to refresh the list.",
                HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout =>
                    $"Steam Cloud storage is temporarily unavailable (HTTP {(int)http.StatusCode}). Wait a moment and try again.",
                { } status =>
                    $"Steam Cloud storage returned HTTP {(int)status} during the {operation}. Try again.",
                _ => $"Could not reach Steam Cloud storage during the {operation}. Check your internet connection and try again.",
            };
        if (error is TimeoutException)
            return $"Steam Cloud took too long to respond during the {operation}. Check your connection and try again.";
        if (error is NotSupportedException unsupported)
            return unsupported.Message;
        if (error is FileNotFoundException missing)
            return missing.Message + " Try again to refresh the list.";
        if (error is InvalidDataException invalid)
            return invalid.Message + " Try again.";
        if (error is IOException { HResult: 28 })
            return $"This {device} ran out of storage space. Free up space and try again.";
        return $"The Steam Cloud {operation} failed ({error.GetType().Name}). Check your connection and try again.";
    }
}

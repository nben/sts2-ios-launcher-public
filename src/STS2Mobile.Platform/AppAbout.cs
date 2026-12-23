using System.Runtime.InteropServices;

namespace STS2Mobile.Platform;

/// <summary>What the launcher's About screen asks iOS for (<c>native/app_version.mm</c> and <c>native/link_prompts.mm</c>).</summary>
public static unsafe class AppAbout
{
    /// <summary>The version and build iOS has for the app, or null off the phone.</summary>
    public static (string Version, string Build)? Version()
    {
        var read = (delegate* unmanaged<byte*>)NativeExports.Find("sts2_app_version");
        if (read == null) return null;
        string[] parts = (Marshal.PtrToStringUTF8((nint)read()) ?? "").Split('\t');
        return parts.Length == 2 ? (parts[0], parts[1]) : null;
    }

    /// <summary>
    /// Shows the game's Steam Store address and opens it in the system browser only if the player presses Open. False when it could not ask.
    /// </summary>
    public static bool RequestStorePage()
    {
        var prompt = (delegate* unmanaged<int>)NativeExports.Find("sts2_request_store_page");
        return prompt != null && prompt() != 0;
    }

    /// <summary>
    /// Shows the address of the app's releases on GitHub and opens it in the system browser only if the player presses Open. False when it
    /// could not ask.
    /// </summary>
    public static bool RequestReleasesPage()
    {
        var prompt = (delegate* unmanaged<int>)NativeExports.Find("sts2_request_releases_page");
        return prompt != null && prompt() != 0;
    }
}

namespace STS2Mobile.Launcher;

/// <summary>
/// What the player reads on the About screen: the app's version, what the project is, what it sends where (NETWORK.md), and the
/// third-party components the app holds with their licenses (THIRD_PARTY_NOTICES.md has the full notices).
/// </summary>
public static class AboutScreen
{
    public const string Heading = "About";
    public const string StoreLabel = "Slay the Spire 2 on the Steam Store";
    public const string ReleasesLabel = "STS2 Mobile releases on GitHub";
    public const string NoticesHeading = "Third-party components";
    public const string NoticesFooter = "The notices, and where each license text comes from, are in THIRD_PARTY_NOTICES.md in the app's source repository.";

    /// <param name="version">The version and build iOS has for the app, or null where it cannot say. A local build has its version as its build number.</param>
    public static string Status((string Version, string Build)? version, string device = "iPhone") =>
        (version is not { } known ? "STS2 Mobile"
            : known.Build == known.Version ? $"STS2 Mobile {known.Version}"
            : $"STS2 Mobile {known.Version} (build {known.Build})") + "\n"
        + "An unofficial fan project, not made or endorsed by Mega Crit. The app holds none of the game: it downloads Slay the Spire 2 from Steam after you sign in with an account that owns it.\n"
        + Privacy(device);

    /// <summary>What the app sends where and how it keeps the sign-in, as the About screen's privacy card says it.</summary>
    public static string Privacy(string device = "iPhone") =>
        "Without code mods, the app connects only to Steam and the storage Steam Cloud uses, to Mega Crit for the game's own requests, and to relays you approve for mods, "
        + "and sends no logs, screenshots or usage data to anyone. Your saves and runs go to your Steam Cloud only when you press Send and confirm. A code mod is trusted code that runs inside the app and is not held to this. "
        + $"Your password goes only to Steam and is not stored; the sign-in is kept in an encrypted file whose key stays in this {device}'s Keychain.";

    /// <summary>Each component the built app holds, with its license, in the order of THIRD_PARTY_NOTICES.md.</summary>
    public static readonly IReadOnlyList<(string Component, string License)> Notices =
    [
        ("Steam code from Eky's StS2-Launcher", "MIT"),
        ("Atkinson Hyperlegible typefaces", "SIL OFL 1.1"),
        ("Mono runtime and .NET libraries", "MIT"),
        ("GodotSharp", "MIT"),
        ("SteamKit2", "LGPL-2.1-only"),
        ("protobuf-net", "Apache-2.0"),
        ("ZstdSharp, System.IO.Hashing, QRCoder, Mono.Cecil", "MIT"),
        ("Harmony 2.4.2 (Lib.Harmony, with MonoMod and Iced)", "MIT"),
        ("astc-encoder", "Apache-2.0"),
        ("bcdec", "MIT"),
        ("Godot Engine", "MIT"),
        ("MoltenVK", "Apache-2.0"),
        ("FMOD Godot integration", "MIT"),
        ("FMOD Engine, Firelight Technologies", "FMOD license"),
        ("Spine runtime, Esoteric Software", "Spine Runtimes License"),
    ];
}

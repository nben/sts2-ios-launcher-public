using System.Text.Json;
using STS2Mobile.Steam.Abstractions;

namespace STS2Mobile.Steam.Auth;

/// <summary>
/// The signed-in account, kept in two encrypted files. The profile (account name, and once Steam has confirmed that this sign-in owns the
/// game, its Steam ID and Steam name) is read at every launch with no prompt, so the game can start without a connection. The refresh
/// token is sealed apart by <see cref="ITokenVault"/>, by default under a key locked to the device owner, and read only when something
/// needs Steam.
/// </summary>
public sealed class SteamCredentialStore
{
    private const string Tag = "Credentials";
    private readonly string _profilePath;
    private readonly string _tokenPath;
    private readonly string _legacyPath;
    private readonly ISecureStorage _secure;
    private readonly ITokenVault _vault;
    private readonly ILogger _logger;
    private readonly Action<string, string> _writeAtomically;
    private readonly object _tokenGate = new();
    private SteamProfile? _profile;
    private string? _token;

    public SteamCredentialStore(string dataDirectory, ISecureStorage secure, ITokenVault vault, ILogger logger)
        : this(dataDirectory, secure, vault, logger, WriteAtomically)
    {
    }

    internal SteamCredentialStore(string dataDirectory, ISecureStorage secure, ITokenVault vault, ILogger logger, Action<string, string> writeAtomically)
    {
        _profilePath = Path.Combine(dataDirectory, "steam_profile.enc");
        _tokenPath = Path.Combine(dataDirectory, "steam_refresh.enc");
        _legacyPath = Path.Combine(dataDirectory, "steam_credentials.enc");
        _secure = secure;
        _vault = vault;
        _logger = logger;
        _writeAtomically = writeAtomically;
    }

    public string? AccountName => HasCredentials ? _profile!.AccountName : null;

    public bool HasCredentials => _profile?.AccountName != null && (_token != null || File.Exists(_tokenPath));

    /// <summary>The account's Steam ID, kept only once Steam has confirmed this sign-in owns the game; null before then.</summary>
    public ulong? SteamId => HasCredentials && _profile!.SteamId is > 0 ? _profile.SteamId : null;

    /// <summary>The account's Steam name as Steam last sent it, kept with <see cref="SteamId"/>; null if Steam had not sent one.</summary>
    public string? PersonaName => HasCredentials ? _profile!.PersonaName : null;

    /// <summary>A sign-in is stored and Steam has confirmed, with it, that the account owns the game.</summary>
    public bool OwnershipConfirmed => SteamId != null;

    /// <summary>The player's choice that reading the token asks for Face ID, Touch ID or the passcode. On unless they turned it off.</summary>
    public bool LockToken => _profile?.LockToken ?? true;

    /// <summary>Whether reading the stored token does ask: false when the player turned it off or the device has no passcode.</summary>
    public bool TokenLocked => _profile?.TokenLocked ?? false;

    public void Load()
    {
        try
        {
            if (File.Exists(_profilePath)) _profile = ReadProfile();
            else if (File.Exists(_legacyPath)) Migrate();
        }
        // The Keychain reports its own failures as InvalidOperationException.
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            _logger.Warn(Tag, "Stored credentials could not be read", error);
            _profile = null;
        }
    }

    private SteamProfile? ReadProfile()
    {
        string? json = _secure.Decrypt(File.ReadAllText(_profilePath));
        if (json != null) return JsonSerializer.Deserialize(json, SteamStorageJsonContext.Default.SteamProfile);
        // The key is gone (for example after a restore to another device), so neither file can be read again.
        _logger.Warn(Tag, "The stored profile could not be decrypted; removing the sign-in");
        File.Delete(_profilePath);
        File.Delete(_tokenPath);
        return null;
    }

    /// <summary>Moves a sign-in stored in the single-file form into the two files. Until that succeeds, the single file stays.</summary>
    private void Migrate()
    {
        string? json = _secure.Decrypt(File.ReadAllText(_legacyPath));
        var legacy = json == null ? null : JsonSerializer.Deserialize(json, SteamStorageJsonContext.Default.LegacyCredentials);
        if (legacy is not { AccountName: not null, RefreshToken: not null })
        {
            _logger.Warn(Tag, "Stored credentials could not be decrypted; removing them");
            File.Delete(_legacyPath);
            return;
        }
        var profile = new SteamProfile { AccountName = legacy.AccountName, SteamId = legacy.SteamId, PersonaName = legacy.PersonaName };
        _profile = profile;
        _token = legacy.RefreshToken;
        if (SealToken(legacy.RefreshToken, profile) is not { } sealedProfile || !WriteProfile(sealedProfile)) return;
        _profile = sealedProfile;
        File.Delete(_legacyPath);
        _logger.Info(Tag, $"Moved the sign-in to its profile and token files (token locked: {sealedProfile.TokenLocked})");
    }

    /// <summary>
    /// The refresh token: this launch's copy, or read from its file, which may show the system's Face ID or passcode prompt and blocks
    /// until the player answers. Null when no sign-in is stored, or the token can no longer be read, in which case it is removed. Throws
    /// <see cref="SteamTokenUnavailableException"/> when the player did not unlock it.
    /// </summary>
    public string? ReadRefreshToken()
    {
        lock (_tokenGate) return _token ??= OpenRefreshToken();
    }

    /// <summary>
    /// The refresh token read from its file every time, keeping no copy here, for a connection that holds the token only while it
    /// signs in. Prompts, returns null and throws as <see cref="ReadRefreshToken"/> does.
    /// </summary>
    public string? OpenRefreshToken()
    {
        lock (_tokenGate)
        {
            if (!HasCredentials) return null;
            string? token;
            try
            {
                token = _vault.Open(File.ReadAllText(_tokenPath));
            }
            catch (InvalidOperationException error)
            {
                throw new SteamTokenUnavailableException(error);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                _logger.Warn(Tag, "The stored token could not be read", error);
                return null;
            }
            if (token == null)
            {
                _logger.Warn(Tag, "The stored token could not be decrypted; removing it");
                File.Delete(_tokenPath);
            }
            else _logger.Info(Tag, $"Read the stored token (locked: {TokenLocked})");
            return token;
        }
    }

    /// <summary>Forgets this launch's copy of the token. The next <see cref="ReadRefreshToken"/> reads the file again.</summary>
    public void DropRefreshToken()
    {
        lock (_tokenGate) _token = null;
    }

    /// <summary>
    /// Replaces the stored sign-in, keeping the player's choice about locking the token. A new sign-in has not been checked for the game
    /// yet, so no Steam ID is kept with it. False, with nothing stored, when it could not be encrypted or written.
    /// </summary>
    public bool Save(string accountName, string refreshToken)
    {
        var profile = new SteamProfile { AccountName = accountName, LockToken = _profile?.LockToken };
        if (SealToken(refreshToken, profile) is { } sealedProfile && WriteProfile(sealedProfile))
        {
            File.Delete(_legacyPath);
            _profile = sealedProfile;
            lock (_tokenGate) _token = refreshToken;
            return true;
        }
        // The two files may now belong to different sign-ins.
        Delete();
        return false;
    }

    /// <summary>
    /// Stores the token again under a new key, locked to the device owner or not. Turning the lock off reads the token from its file,
    /// not this launch's copy, so it asks for Face ID or the passcode as reading a locked token does; this blocks. False when it could
    /// not be read or stored.
    /// </summary>
    public bool SetTokenLock(bool lockToken)
    {
        if ((lockToken ? ReadRefreshToken() : OpenRefreshToken()) is not { } token) return false;
        var current = _profile!;
        // The profile on disk never says the token is locked while it is not: if a later write fails, the next launch sees an
        // unlocked token and offers to lock it, instead of letting code mods read it with no prompt while the launcher shows it locked.
        if (!WriteProfile(current with { LockToken = lockToken, TokenLocked = false })) return false;
        if (SealToken(token, current with { LockToken = lockToken }) is not { } profile)
        {
            WriteProfile(current);
            return false;
        }
        _profile = profile;
        return WriteProfile(profile);
    }

    /// <summary>
    /// When the player wants the token locked but it was stored unlocked (for example before a passcode was set),
    /// tries to seal it again under a locked key without changing the player's choice. Returns whether the token is
    /// now locked, and keeps no in-memory copy of the token if none was cached.
    /// </summary>
    public bool TryRelockToken()
    {
        if (!HasCredentials || !LockToken) return false;
        if (TokenLocked) return true;
        string? token;
        lock (_tokenGate) token = _token ?? OpenRefreshToken();
        if (token == null) return false;
        if (SealToken(token, _profile! with { LockToken = true }, requireLock: true) is not { } profile) return false;
        bool changed = profile.TokenLocked != _profile!.TokenLocked;
        _profile = profile;
        if (changed) WriteProfile(profile);
        return profile.TokenLocked;
    }

    /// <summary>
    /// Steam has just confirmed that the stored sign-in owns the game: keeps the account's Steam ID and Steam name with it. A name Steam
    /// did not send this time keeps the one stored for the same account. Kept in memory even if the file cannot be written, so this
    /// launch can still play; the next launch then asks Steam again. False when the file was not written.
    /// </summary>
    public bool RecordOwnership(ulong steamId, string? personaName)
    {
        if (!HasCredentials) throw new InvalidOperationException("No stored sign-in to record ownership for.");
        if (steamId == 0) throw new ArgumentException("Authenticated Steam ID required.", nameof(steamId));
        var current = _profile!;
        string? name = !string.IsNullOrWhiteSpace(personaName) ? personaName : current.SteamId == steamId ? current.PersonaName : null;
        if (current.SteamId == steamId && current.PersonaName == name) return true;
        _profile = current with { SteamId = steamId, PersonaName = name };
        return WriteProfile(_profile);
    }

    /// <summary>
    /// Steam said the account does not own the game (for example after a refund): the sign-in stays, but no longer starts the game
    /// without asking Steam. Forgotten in memory even if the file cannot be written.
    /// </summary>
    public bool ForgetOwnership()
    {
        if (_profile is not { SteamId: not null } current) return true;
        _profile = current with { SteamId = null, PersonaName = null };
        return WriteProfile(_profile);
    }

    /// <summary>The profile, recording whether the token's new key is locked; null when the token could not be sealed or written.</summary>
    private SteamProfile? SealToken(string token, SteamProfile profile, bool requireLock = false)
    {
        string? existingCiphertext = TryReadExistingToken();
        try
        {
            if (!_vault.Seal(token, profile.LockToken ?? true, requireLock, existingCiphertext,
                sealedToken => _writeAtomically(_tokenPath, sealedToken), out bool locked))
                return null;
            return profile with { TokenLocked = locked };
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.Warn(Tag, "The token could not be saved", error);
            return null;
        }
    }

    private string? TryReadExistingToken()
    {
        try { return File.Exists(_tokenPath) ? File.ReadAllText(_tokenPath) : null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    private bool WriteProfile(SteamProfile profile)
    {
        try
        {
            string? encrypted = _secure.Encrypt(JsonSerializer.Serialize(profile, SteamStorageJsonContext.Default.SteamProfile));
            if (encrypted == null)
            {
                _logger.Warn(Tag, "The profile could not be encrypted");
                return false;
            }
            _writeAtomically(_profilePath, encrypted);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _logger.Warn(Tag, "The profile could not be saved", error);
            return false;
        }
    }

    private static void WriteAtomically(string path, string contents)
    {
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(temporary, contents);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    /// <summary>
    /// Forgets the sign-in: deletes the files, then the keys they were encrypted with. The sign-in is gone from memory either way. A
    /// profile whose key is gone is never read again, and a profile without a token file is no sign-in, so this is false only when both
    /// would be found at the next launch, which could then play offline.
    /// </summary>
    public bool Delete()
    {
        _profile = null;
        DropRefreshToken();
        bool profileFileGone = TryDelete(_profilePath) & TryDelete(_legacyPath);
        bool tokenFileGone = TryDelete(_tokenPath);
        bool profileKeyGone = TryDeleteKey(_secure.DeleteKey);
        TryDeleteKey(_vault.DeleteKey);
        return profileFileGone || profileKeyGone || tokenFileGone;
    }

    private bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _logger.Warn(Tag, "Stored credentials could not be deleted", error);
            return false;
        }
    }

    private bool TryDeleteKey(Action deleteKey)
    {
        try
        {
            deleteKey();
            return true;
        }
        // The Keychain reports its own failures as InvalidOperationException.
        catch (InvalidOperationException error)
        {
            _logger.Warn(Tag, "A credentials key could not be deleted", error);
            return false;
        }
    }

    /// <summary>What the profile file holds. <see cref="LockToken"/> is null until the player chooses, which means locked.</summary>
    internal sealed record SteamProfile
    {
        public string? AccountName { get; init; }

        public ulong? SteamId { get; init; }

        public string? PersonaName { get; init; }

        public bool? LockToken { get; init; }

        public bool TokenLocked { get; init; }
    }

    /// <summary>
    /// A sign-in in the single-file form. It may carry a GuardData field, which reading skips, and may lack a Steam ID, in which case
    /// the next Play asks Steam once and keeps it.
    /// </summary>
    internal sealed class LegacyCredentials
    {
        public string? AccountName { get; set; }

        public string? RefreshToken { get; set; }

        public ulong? SteamId { get; set; }

        public string? PersonaName { get; set; }
    }
}

using System.Text;
using STS2Mobile.Launcher;
using STS2Mobile.Steam.Abstractions;
using STS2Mobile.Steam.Auth;

namespace STS2Mobile.Steam.Tests;

// The stored sign-in: what the file keeps, playing with it and no connection once Steam has confirmed ownership, and signing out, which
// asks Steam to end the sign-in and forgets it here whatever Steam says.
public sealed class SignOutTests : IDisposable
{
    private const ulong Player = 76561198000000001;
    private readonly string _root = Directory.CreateTempSubdirectory("sign-out-").FullName;
    private readonly FakeKeychain _keychain = new();
    private readonly FakeVault _vault = new();
    private string ProfileFile => Path.Combine(_root, "steam_profile.enc");
    private string TokenFile => Path.Combine(_root, "steam_refresh.enc");
    private string LegacyFile => Path.Combine(_root, "steam_credentials.enc");

    public void Dispose() => Directory.Delete(_root, true);

    private SteamCredentialStore Store()
    {
        var store = new SteamCredentialStore(_root, _keychain, _vault, new QuietLogger());
        store.Load();
        return store;
    }

    [Fact]
    public void TheProfileHoldsNoTokenAndTheTokenIsSealedApartLockedByDefault()
    {
        Assert.True(Store().Save("player_one", "refresh-token"));
        string profile = _keychain.Decrypt(File.ReadAllText(ProfileFile))!;
        Assert.DoesNotContain("refresh-token", profile);
        Assert.DoesNotContain("Guard", profile);
        Assert.True(_vault.Locked);
        Assert.Equal("refresh-token", _vault.Open(File.ReadAllText(TokenFile)));
        var reread = Store();
        Assert.Equal("player_one", reread.AccountName);
        Assert.True(reread.TokenLocked);
    }

    [Fact]
    public void LoadingAndPlayingOfflineNeverReadTheToken()
    {
        var stored = Store();
        stored.Save("player_one", "refresh-token");
        stored.RecordOwnership(Player, "Player One");
        _vault.Opened = 0;
        using var session = new SteamLoginSession(_root, _keychain, _vault, new QuietLogger(), (_, _, _) => Task.CompletedTask);
        Assert.True(session.PrepareToPlayAsync(CancellationToken.None).IsCompletedSuccessfully);
        Assert.Equal(Player, session.SteamId);
        Assert.False(session.Connection.IsConnected);
        Assert.Equal(0, _vault.Opened);
    }

    [Fact]
    public void TheTokenIsReadOnceWhenNeededAndAgainAfterItIsDropped()
    {
        Store().Save("player_one", "refresh-token");
        var store = Store();
        Assert.Equal("refresh-token", store.ReadRefreshToken());
        Assert.Equal("refresh-token", store.ReadRefreshToken());
        Assert.Equal(1, _vault.Opened);
        store.DropRefreshToken();
        Assert.Equal("refresh-token", store.ReadRefreshToken());
        Assert.Equal(2, _vault.Opened);
    }

    [Fact]
    public void ReleasingTheTokenBeforeTheGameMakesTheNextConnectionReadItAgain()
    {
        var stored = Store();
        stored.Save("player_one", "refresh-token");
        stored.RecordOwnership(Player, "Player One");
        using var session = new SteamLoginSession(_root, _keychain, _vault, new QuietLogger(), (_, _, _) => Task.CompletedTask);
        var launcherConnection = session.Connection;
        session.ReleaseRefreshToken();
        Assert.NotSame(launcherConnection, session.Connection);
        Assert.Equal(0, _vault.Opened);
    }

    [Fact]
    public void TheGamesConnectionReadsTheTokenWithoutTheStoreKeepingACopy()
    {
        var stored = Store();
        stored.Save("player_one", "refresh-token");
        stored.RecordOwnership(Player, "Player One");
        var store = Store();
        Assert.Equal("refresh-token", store.OpenRefreshToken());
        Assert.Equal("refresh-token", store.OpenRefreshToken());
        Assert.Equal(2, _vault.Opened);
        using var session = new SteamLoginSession(_root, _keychain, _vault, new QuietLogger(), (_, _, _) => Task.CompletedTask);
        var game = session.ConnectionForGame(signInOnce: true);
        Assert.Same(game, session.Connection);
        Assert.False(game.IsConnected);
        Assert.Equal(2, _vault.Opened);
    }

    [Fact]
    public async Task ACancelledGameSignInLeavesTheLauncherAConnectionThatReadsTheTokenAgain()
    {
        var stored = Store();
        stored.Save("player_one", "refresh-token");
        stored.RecordOwnership(Player, "Player One");
        using var session = new SteamLoginSession(_root, _keychain, _vault, new QuietLogger(), (_, _, _) => Task.CompletedTask);
        var game = session.ConnectionForGame(signInOnce: true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.SignInForGameAsync(game, new CancellationToken(true)));
        var next = session.Connection;
        Assert.NotSame(game, next);
        Assert.Same(next, session.Connection);
        Assert.Equal(0, _vault.Opened);
    }

    [Fact]
    public async Task AFailedGameSignInLeavesTheLauncherAConnectionThatReadsTheTokenAgain()
    {
        var stored = Store();
        stored.Save("player_one", "refresh-token");
        stored.RecordOwnership(Player, "Player One");
        using var session = new SteamLoginSession(_root, _keychain, _vault, new QuietLogger(), (_, _, _) => Task.CompletedTask);
        var game = session.ConnectionForGame(signInOnce: true);
        _vault.Decline = true;
        await Assert.ThrowsAsync<SteamTokenUnavailableException>(() => session.SignInForGameAsync(game, CancellationToken.None));
        Assert.NotSame(game, session.Connection);
    }

    [Fact]
    public void ADeclinedUnlockKeepsTheSignIn()
    {
        Store().Save("player_one", "refresh-token");
        var store = Store();
        _vault.Decline = true;
        var error = Assert.Throws<SteamTokenUnavailableException>(() => store.ReadRefreshToken());
        Assert.NotNull(error.InnerException);
        Assert.True(store.HasCredentials);
        Assert.True(File.Exists(TokenFile));
        _vault.Decline = false;
        Assert.Equal("refresh-token", store.ReadRefreshToken());
    }

    [Fact]
    public void ATokenWhoseKeyIsGoneIsRemovedAndTheSignInEnds()
    {
        Store().Save("player_one", "refresh-token");
        _vault.DeleteKey();
        var store = Store();
        Assert.Null(store.ReadRefreshToken());
        Assert.False(store.HasCredentials);
        Assert.False(File.Exists(TokenFile));
    }

    [Fact]
    public void TheLockCanBeTurnedOffAndOnAndTheChoiceOutlivesANewSignIn()
    {
        var store = Store();
        store.Save("player_one", "refresh-token");
        Assert.True(store.SetTokenLock(false));
        Assert.False(_vault.Locked);
        var reread = Store();
        Assert.False(reread.LockToken);
        Assert.False(reread.TokenLocked);
        Assert.Equal("refresh-token", reread.ReadRefreshToken());
        reread.Save("player_two", "other-token");
        Assert.False(_vault.Locked);
        Assert.True(reread.SetTokenLock(true));
        Assert.True(Store().TokenLocked);
    }

    [Fact]
    public void TurningTheLockOffAsksForTheOwnerEvenWhenTheTokenWasReadThisLaunch()
    {
        var store = Store();
        store.Save("player_one", "refresh-token");
        Assert.Equal("refresh-token", store.ReadRefreshToken());

        _vault.Decline = true;
        Assert.Throws<SteamTokenUnavailableException>(() => store.SetTokenLock(false));
        Assert.True(_vault.Locked);
        Assert.True(Store().TokenLocked);

        _vault.Decline = false;
        Assert.True(store.SetTokenLock(false));
        Assert.False(_vault.Locked);
    }

    [Fact]
    public void AProfileThatCannotBeWrittenNeverSaysAnUnlockedTokenIsLocked()
    {
        Store().Save("player_one", "refresh-token");
        bool tokenStored = false;
        var store = new SteamCredentialStore(_root, _keychain, _vault, new QuietLogger(), (path, contents) =>
        {
            if (path == ProfileFile && tokenStored) throw new IOException("simulated disk full");
            tokenStored |= path == TokenFile;
            File.WriteAllText(path, contents);
        });
        store.Load();

        Assert.False(store.SetTokenLock(false));
        Assert.False(_vault.Locked);
        var reread = Store();
        Assert.False(reread.TokenLocked);
        Assert.Equal("refresh-token", reread.ReadRefreshToken());

        // When even the first profile write fails, the token is not stored again.
        Store().SetTokenLock(true);
        int key = _vault.CurrentKeyId;
        var unwritable = new SteamCredentialStore(_root, _keychain, _vault, new QuietLogger(), (path, contents) =>
        {
            if (path == ProfileFile) throw new IOException("simulated disk full");
            File.WriteAllText(path, contents);
        });
        unwritable.Load();
        Assert.False(unwritable.SetTokenLock(false));
        Assert.Equal(key, _vault.CurrentKeyId);
        Assert.True(_vault.Locked);
        Assert.True(Store().TokenLocked);
    }

    [Fact]
    public void WithoutAPasscodeTheLockIsWantedButNotInUse()
    {
        _vault.NoPasscode = true;
        Store().Save("player_one", "refresh-token");
        var store = Store();
        Assert.True(store.LockToken);
        Assert.False(store.TokenLocked);
    }

    [Fact]
    public async Task TryRelockTokenSealsUnlockedTokenOnceAPasscodeIsAvailable()
    {
        _vault.NoPasscode = true;
        Store().Save("player_one", "refresh-token");
        _vault.Opened = 0;
        int keyBeforeRelock = _vault.CurrentKeyId;
        int sealsBeforeRelock = _vault.SealedCount;
        string tokenBeforeRelock = File.ReadAllText(TokenFile);

        // Without a passcode, silent relock stays unlocked without rotating the key or rewriting steam_refresh.enc.
        using (var stillNoPasscode = new SteamLoginSession(_root, _keychain, _vault, new QuietLogger(), (_, _, _) => Task.CompletedTask))
        {
            Assert.True(stillNoPasscode.LockToken);
            Assert.False(stillNoPasscode.TokenLocked);
            Assert.False(await stillNoPasscode.TryRelockTokenAsync(CancellationToken.None));
            Assert.False(await stillNoPasscode.TryRelockTokenAsync(CancellationToken.None));
            Assert.True(stillNoPasscode.LockToken);
            Assert.False(stillNoPasscode.TokenLocked);
        }
        Assert.Equal(keyBeforeRelock, _vault.CurrentKeyId);
        Assert.Equal(sealsBeforeRelock, _vault.SealedCount);
        Assert.Equal(tokenBeforeRelock, File.ReadAllText(TokenFile));

        // Once a passcode is set, silent relock locks the vault, persists TokenLocked, and caches no token.
        _vault.NoPasscode = false;
        _vault.Opened = 0;
        var store = Store();
        Assert.True(store.TryRelockToken());
        Assert.True(store.TokenLocked);
        Assert.True(_vault.Locked);
        Assert.NotEqual(keyBeforeRelock, _vault.CurrentKeyId);
        Assert.Equal(sealsBeforeRelock + 1, _vault.SealedCount);
        Assert.Equal(1, _vault.Opened);
        Assert.Equal("refresh-token", store.ReadRefreshToken());
        Assert.Equal(2, _vault.Opened);

        // Already locked: TryRelockToken does not open the vault again.
        var reread = Store();
        Assert.True(reread.TokenLocked);
        Assert.True(reread.TryRelockToken());
        Assert.Equal(2, _vault.Opened);

        // When the player turned the lock off, TryRelockToken leaves it off.
        Assert.True(reread.SetTokenLock(false));
        Assert.False(reread.TryRelockToken());
        Assert.False(reread.LockToken);
        Assert.False(reread.TokenLocked);
    }

    [Fact]
    public void TokenWriteFailureKeepsPreviousKeyAndExistingSignInIntact()
    {
        Store().Save("player_one", "refresh-token");
        string originalCiphertext = File.ReadAllText(TokenFile);
        int originalKey = _vault.CurrentKeyId;
        bool previousReadableDuringWrite = false;

        var failingStore = new SteamCredentialStore(_root, _keychain, _vault, new QuietLogger(), (path, contents) =>
        {
            if (path == TokenFile)
            {
                // Previous key must still decrypt the live file while the new file is being written.
                previousReadableDuringWrite = _vault.Open(originalCiphertext) == "refresh-token"
                    && _vault.Open(contents) == "refresh-token";
                throw new IOException("simulated disk full");
            }
            File.WriteAllText(path, contents);
        });
        failingStore.Load();

        Assert.False(failingStore.SetTokenLock(false));
        Assert.True(previousReadableDuringWrite);
        Assert.Equal(originalKey, _vault.CurrentKeyId);
        Assert.True(_vault.Locked);
        Assert.Equal(originalCiphertext, File.ReadAllText(TokenFile));
        Assert.Equal("refresh-token", Store().ReadRefreshToken());

        // Same preservation guarantee during TryRelockToken when writing steam_refresh.enc fails.
        _vault.NoPasscode = true;
        Store().Save("player_one", "refresh-token");
        string unlockedCiphertext = File.ReadAllText(TokenFile);
        int unlockedKey = _vault.CurrentKeyId;
        _vault.NoPasscode = false;

        var failingRelockStore = new SteamCredentialStore(_root, _keychain, _vault, new QuietLogger(), (path, _) =>
        {
            if (path == TokenFile) throw new IOException("simulated disk full");
        });
        failingRelockStore.Load();

        Assert.False(failingRelockStore.TryRelockToken());
        Assert.Equal(unlockedKey, _vault.CurrentKeyId);
        Assert.False(_vault.Locked);
        Assert.Equal(unlockedCiphertext, File.ReadAllText(TokenFile));
        Assert.Equal("refresh-token", Store().ReadRefreshToken());
    }

    [Fact]
    public void ASignInFromTheSingleOldFileMovesToTheTwoFiles()
    {
        File.WriteAllText(LegacyFile, _keychain.Encrypt($"{{\"AccountName\":\"player_one\",\"RefreshToken\":\"refresh-token\",\"SteamId\":{Player},\"PersonaName\":\"Player One\"}}"));
        var store = Store();
        Assert.True(store.OwnershipConfirmed);
        Assert.Equal("Player One", store.PersonaName);
        Assert.False(File.Exists(LegacyFile));
        Assert.True(store.TokenLocked);
        Assert.Equal("refresh-token", _vault.Open(File.ReadAllText(TokenFile)));
        var reread = Store();
        Assert.True(reread.OwnershipConfirmed);
        Assert.Equal("refresh-token", reread.ReadRefreshToken());
    }

    [Fact]
    public void AnOldFileThatCannotBeMovedYetStillSignsInAndStays()
    {
        File.WriteAllText(LegacyFile, _keychain.Encrypt("{\"AccountName\":\"player_one\",\"RefreshToken\":\"refresh-token\"}"));
        _vault.FailSeal = true;
        var store = Store();
        Assert.True(store.HasCredentials);
        Assert.Equal("refresh-token", store.ReadRefreshToken());
        Assert.True(File.Exists(LegacyFile));
        _vault.FailSeal = false;
        Assert.True(Store().HasCredentials);
        Assert.False(File.Exists(LegacyFile));
    }

    [Fact]
    public void AnOldFileThatStillHasSteamGuardDataIsRead()
    {
        File.WriteAllText(LegacyFile, _keychain.Encrypt("{\"AccountName\":\"player_one\",\"RefreshToken\":\"refresh-token\",\"GuardData\":\"old\"}"));
        var store = Store();
        Assert.True(store.HasCredentials);
        Assert.Equal("refresh-token", store.ReadRefreshToken());
        // The file has no ownership record: the sign-in works, and the next Play asks Steam once.
        Assert.False(store.OwnershipConfirmed);
        Assert.Null(store.SteamId);
    }

    [Fact]
    public void ANewSignInIsNotConfirmedUntilSteamHasCheckedIt()
    {
        var store = Store();
        Assert.Throws<InvalidOperationException>(() => store.RecordOwnership(Player, "Name"));
        Assert.True(store.Save("player_one", "refresh-token"));
        Assert.False(store.OwnershipConfirmed);
        Assert.Null(store.SteamId);
        Assert.Throws<ArgumentException>(() => store.RecordOwnership(0, "Name"));
        Assert.False(store.OwnershipConfirmed);
    }

    [Fact]
    public void ConfirmedOwnershipIsKeptEncryptedWithTheSignIn()
    {
        var store = Store();
        store.Save("player_one", "refresh-token");
        Assert.True(store.RecordOwnership(Player, "Player One"));
        Assert.Contains($"\"SteamId\":{Player}", _keychain.Decrypt(File.ReadAllText(ProfileFile))!);

        var reread = Store();
        Assert.True(reread.OwnershipConfirmed);
        Assert.Equal(Player, reread.SteamId);
        Assert.Equal("Player One", reread.PersonaName);
        Assert.Equal("refresh-token", reread.ReadRefreshToken());
    }

    [Fact]
    public void ANameSteamDidNotSendKeepsTheOneStoredForTheSameAccount()
    {
        var store = Store();
        store.Save("player_one", "refresh-token");
        store.RecordOwnership(Player, "Player One");
        store.RecordOwnership(Player, null);
        Assert.Equal("Player One", Store().PersonaName);
        store.RecordOwnership(Player, "Renamed");
        Assert.Equal("Renamed", Store().PersonaName);
        store.RecordOwnership(Player + 1, null);
        Assert.Null(Store().PersonaName);
    }

    [Fact]
    public void SigningInAgainNeedsItsOwnOwnershipCheck()
    {
        var store = Store();
        store.Save("player_one", "refresh-token");
        store.RecordOwnership(Player, "Player One");
        store.Save("player_two", "other-token");
        Assert.False(store.OwnershipConfirmed);
        Assert.False(Store().OwnershipConfirmed);
        Assert.Null(Store().PersonaName);
    }

    [Fact]
    public void ACheckThatFailsLaterKeepsTheSignInButEndsPlayWithoutSteam()
    {
        var store = Store();
        store.Save("player_one", "refresh-token");
        store.RecordOwnership(Player, "Player One");
        Assert.True(store.ForgetOwnership());
        Assert.False(store.OwnershipConfirmed);
        var reread = Store();
        Assert.True(reread.HasCredentials);
        Assert.False(reread.OwnershipConfirmed);
        Assert.Null(reread.PersonaName);
    }

    [Fact]
    public void AConfirmedSignInPlaysWithItsStoredIdentityAndNoConnection()
    {
        var stored = Store();
        stored.Save("player_one", "refresh-token");
        stored.RecordOwnership(Player, "Player One");
        using var session = new SteamLoginSession(_root, _keychain, _vault, new QuietLogger(), (_, _, _) => Task.CompletedTask);

        Assert.True(session.OwnershipConfirmed);
        Assert.True(session.PrepareToPlayAsync(CancellationToken.None).IsCompletedSuccessfully);
        Assert.Equal(Player, session.SteamId);
        Assert.Equal("Player One", session.PlayerName);
        // Lobbies get a connection that has not connected; it connects when first used.
        Assert.False(session.Connection.IsConnected);
    }

    [Fact]
    public void WithoutAStoredSteamNameThePlayerIsNotCalledByTheAccountName()
    {
        var stored = Store();
        stored.Save("player_one", "refresh-token");
        stored.RecordOwnership(Player, null);
        using var session = new SteamLoginSession(_root, _keychain, _vault, new QuietLogger(), (_, _, _) => Task.CompletedTask);
        Assert.Equal("Player", session.PlayerName);
    }

    [Fact]
    public async Task SigningOutEndsPlayWithoutSteam()
    {
        var stored = Store();
        stored.Save("player_one", "refresh-token");
        stored.RecordOwnership(Player, "Player One");
        using var session = new SteamLoginSession(_root, _keychain, _vault, new QuietLogger(), (_, _, _) => Task.CompletedTask);
        await session.SignOutAsync(CancellationToken.None);

        Assert.False(session.OwnershipConfirmed);
        Assert.Throws<InvalidOperationException>(() => session.SteamId);
        Assert.Throws<InvalidOperationException>(() => session.Connection);
        // With no sign-in, Play stops before anything goes to Steam.
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.PrepareToPlayAsync(CancellationToken.None));
        Assert.False(Store().OwnershipConfirmed);
    }

    [Fact]
    public void DeleteRemovesTheFilesAndTheKeys()
    {
        var store = Store();
        store.Save("player_one", "refresh-token");
        Assert.True(store.Delete());
        Assert.False(store.HasCredentials);
        Assert.False(File.Exists(ProfileFile));
        Assert.False(File.Exists(TokenFile));
        Assert.False(_keychain.HasKey);
        Assert.False(_vault.HasKey);
        Assert.False(Store().HasCredentials);
    }

    [Fact]
    public void AKeychainFailureStillLeavesNoSignIn()
    {
        var store = Store();
        store.Save("player_one", "refresh-token");
        _keychain.FailDelete = true;
        _vault.FailDelete = true;
        Assert.True(store.Delete());
        Assert.False(File.Exists(ProfileFile));
        Assert.False(Store().HasCredentials);
    }

    [Fact]
    public void AProfileWhoseKeyIsGoneIsRemovedOnLoadWithItsToken()
    {
        Store().Save("player_one", "refresh-token");
        _keychain.DeleteKey();
        Assert.False(Store().HasCredentials);
        Assert.False(File.Exists(ProfileFile));
        Assert.False(File.Exists(TokenFile));
    }

    [Fact]
    public async Task SignOutRevokesTheStoredTokenThenForgetsIt()
    {
        Store().Save("player_one", "refresh-token");
        var revoked = new List<(string, string)>();
        using var session = new SteamLoginSession(_root, _keychain, _vault, new QuietLogger(), (account, token, _) => { revoked.Add((account, token)); return Task.CompletedTask; });
        Assert.True(session.HasStoredCredentials);
        var result = await session.SignOutAsync(CancellationToken.None);
        Assert.Equal(new SignOutResult(Revoked: true, Forgotten: true), result);
        Assert.Equal([("player_one", "refresh-token")], revoked);
        Assert.False(session.HasStoredCredentials);
        Assert.False(File.Exists(ProfileFile));
        Assert.False(File.Exists(TokenFile));
        Assert.False(_keychain.HasKey);
    }

    [Fact]
    public async Task ASteamFailureDoesNotKeepTheSignIn()
    {
        Store().Save("player_one", "refresh-token");
        using var session = new SteamLoginSession(_root, _keychain, _vault, new QuietLogger(), (_, _, _) => throw new TimeoutException("Steam connection timed out"));
        var result = await session.SignOutAsync(CancellationToken.None);
        Assert.Equal(new SignOutResult(Revoked: false, Forgotten: true), result);
        Assert.False(session.HasStoredCredentials);
        Assert.False(Store().HasCredentials);
    }

    [Fact]
    public async Task GivingUpOnSteamStillSignsOutHere()
    {
        Store().Save("player_one", "refresh-token");
        using var session = new SteamLoginSession(_root, _keychain, _vault, new QuietLogger(), (_, _, wait) => Task.Delay(Timeout.Infinite, wait));
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        var result = await session.SignOutAsync(stop.Token);
        Assert.Equal(new SignOutResult(Revoked: false, Forgotten: true), result);
        Assert.False(session.HasStoredCredentials);
    }

    [Fact]
    public void TheNoticeSaysWhetherSteamWasTold()
    {
        Assert.True(SignOut.Result(new(Revoked: true, Forgotten: true)).Succeeded);
        var local = SignOut.Result(new(Revoked: false, Forgotten: true));
        Assert.False(local.Succeeded);
        Assert.Contains("could not be told", local.Text);
        Assert.Contains("Authorized Devices", local.Text);
        Assert.Contains("may come back", SignOut.Result(new(Revoked: false, Forgotten: false)).Text);
        foreach (bool revoked in new[] { true, false })
            foreach (bool forgotten in new[] { true, false })
                Assert.Contains("saves are still on this iPhone", SignOut.Result(new(revoked, forgotten)).Text);
    }

    /// <summary>Stands in for the Keychain-backed storage: reversible "encryption" that stops working once the key is deleted.</summary>
    private sealed class FakeKeychain : ISecureStorage
    {
        public bool HasKey { get; private set; }
        public bool FailDelete { get; set; }

        public string? Encrypt(string plaintext)
        {
            HasKey = true;
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(plaintext));
        }

        public string? Decrypt(string ciphertext) => HasKey ? Encoding.UTF8.GetString(Convert.FromBase64String(ciphertext)) : null;

        public void DeleteKey()
        {
            if (FailDelete) throw new InvalidOperationException("Keychain delete failed with status -1");
            HasKey = false;
        }
    }

    /// <summary>Stands in for the Keychain token vault: stages a fresh key per seal and retires superseded keys only after commit.</summary>
    private sealed class FakeVault : ITokenVault
    {
        private readonly Dictionary<int, bool> _activeKeys = new();
        private int _nextKeyId;
        private int _currentKey;
        public bool HasKey => _activeKeys.Count > 0;
        public bool Locked => _currentKey != 0 && _activeKeys.TryGetValue(_currentKey, out bool locked) && locked;
        public bool NoPasscode { get; set; }
        public bool Decline { get; set; }
        public bool FailSeal { get; set; }
        public bool FailDelete { get; set; }
        public int Opened { get; set; }
        public int SealedCount { get; private set; }
        public int CurrentKeyId => _currentKey;

        public bool Seal(string plaintext, bool lockToOwner, bool requireLock, string? existingCiphertext, Action<string> commit, out bool locked)
        {
            if (FailSeal) throw new InvalidOperationException("Keychain write failed.");
            if (lockToOwner && requireLock && NoPasscode)
            {
                locked = false;
                return false;
            }
            int newKey = ++_nextKeyId;
            bool newLocked = lockToOwner && !NoPasscode;
            _activeKeys[newKey] = newLocked;
            try
            {
                commit(newKey + ":" + plaintext);
            }
            catch
            {
                _activeKeys.Remove(newKey);
                throw;
            }
            foreach (int oldKey in _activeKeys.Keys.Where(id => id != newKey).ToList())
                _activeKeys.Remove(oldKey);
            _currentKey = newKey;
            SealedCount++;
            locked = newLocked;
            return true;
        }

        public string? Open(string ciphertext)
        {
            string[] parts = ciphertext.Split(':', 2);
            if (!int.TryParse(parts[0], out int keyId) || !_activeKeys.TryGetValue(keyId, out bool isLocked))
            {
                Opened++;
                return null;
            }
            if (isLocked && Decline) throw new InvalidOperationException("Keychain read failed with status -128");
            Opened++;
            return parts[1];
        }

        public void DeleteKey()
        {
            if (FailDelete) throw new InvalidOperationException("Keychain delete failed with status -1");
            _activeKeys.Clear();
            _currentKey = 0;
        }
    }

    private sealed class QuietLogger : ILogger
    {
        public void Info(string tag, string message, Exception? exception = null) { }
        public void Warn(string tag, string message, Exception? exception = null) { }
        public void Error(string tag, string message, Exception? exception = null) { }
    }
}

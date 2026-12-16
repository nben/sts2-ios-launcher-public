using System;
using System.Security.Cryptography;
using STS2Mobile.Platform;
using STS2Mobile.Steam.Abstractions;

namespace STS2Mobile.FullGame;

/// <summary>The Steam refresh token's storage: alternating Keychain key slots so the previous key stays intact until the token file commits.</summary>
public sealed class KeychainTokenVault : ITokenVault
{
    private const string LegacyKeyAccount = "steam-token-key-v1";
    private static readonly string[] SlotAccounts = ["steam-token-key-v2-0", "steam-token-key-v2-1"];
    private static readonly string[] AllKeyAccounts = [LegacyKeyAccount, SlotAccounts[0], SlotAccounts[1]];
    private readonly AppleKeychain _keychain = SteamKeychain.Open();
    private readonly object _gate = new();

    public bool Seal(string plaintext, bool lockToOwner, bool requireLock, string? existingCiphertext, Action<string> commit, out bool locked)
    {
        lock (_gate)
        {
            byte nextSlot = SteamKeychain.TryReadSlot(existingCiphertext, out byte currentSlot) && currentSlot == 0
                ? (byte)1
                : (byte)0;
            string nextAccount = SlotAccounts[nextSlot];
            byte[] key = RandomNumberGenerator.GetBytes(SteamKeychain.KeySize);
            bool keyStored = false;
            try
            {
                if (!_keychain.TryReplace(nextAccount, key, lockToOwner, allowUnlockedFallback: !requireLock, out locked))
                    return false;
                keyStored = true;
                string sealedToken = SteamKeychain.Seal(key, nextSlot, plaintext);
                commit(sealedToken);
            }
            catch
            {
                if (keyStored) TryDeleteQuietly(nextAccount);
                throw;
            }
            finally { CryptographicOperations.ZeroMemory(key); }

            // Retire superseded keys only after the new ciphertext is committed on disk.
            TryDeleteQuietly(LegacyKeyAccount);
            TryDeleteQuietly(SlotAccounts[1 - nextSlot]);
            return true;
        }
    }

    // A locked key shows the system's Face ID or passcode prompt here and blocks until the player answers, so callers stay off the UI thread.
    public string? Open(string ciphertext)
    {
        lock (_gate) return SteamKeychain.Open(_keychain, LegacyKeyAccount, slot => SlotAccounts[slot], ciphertext);
    }

    public void DeleteKey()
    {
        lock (_gate)
        {
            InvalidOperationException? failure = null;
            foreach (string account in AllKeyAccounts)
            {
                try { _keychain.Delete(account); }
                catch (InvalidOperationException error) { failure ??= error; }
            }
            if (failure != null) throw failure;
        }
    }

    private void TryDeleteQuietly(string account)
    {
        try { _keychain.Delete(account); }
        catch (InvalidOperationException) { }
    }
}

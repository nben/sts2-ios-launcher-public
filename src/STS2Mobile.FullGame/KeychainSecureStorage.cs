using System;
using System.Security.Cryptography;
using STS2Mobile.Platform;
using STS2Mobile.Steam.Abstractions;

namespace STS2Mobile.FullGame;

/// <summary>
/// Protects the Steam account's details with AES-GCM under a key that only exists in the Apple Keychain (device-only, unavailable while
/// the phone is locked). Failures surface as exceptions or null, never as a silently unprotected value.
/// </summary>
public sealed class KeychainSecureStorage : ISecureStorage
{
    private const string KeyAccount = "steam-storage-key-v1";
    private readonly AppleKeychain _keychain = SteamKeychain.Open();
    private readonly object _gate = new();

    public string? Encrypt(string plaintext)
    {
        lock (_gate)
        {
            byte[]? key = null;
            try
            {
                key = _keychain.Read(KeyAccount);
                if (key == null) { key = RandomNumberGenerator.GetBytes(SteamKeychain.KeySize); _keychain.Write(KeyAccount, key); }
                return SteamKeychain.Seal(key, plaintext);
            }
            finally { if (key != null) CryptographicOperations.ZeroMemory(key); }
        }
    }

    public string? Decrypt(string ciphertext)
    {
        lock (_gate) return SteamKeychain.Open(_keychain, KeyAccount, ciphertext);
    }

    public void DeleteKey()
    {
        lock (_gate) _keychain.Delete(KeyAccount);
    }
}

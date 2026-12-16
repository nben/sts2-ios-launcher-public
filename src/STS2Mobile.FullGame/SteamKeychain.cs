using System;
using System.Security.Cryptography;
using System.Text;
using STS2Mobile.Platform;

namespace STS2Mobile.FullGame;

/// <summary>AES-GCM sealing of the Steam secrets under keys kept in the app's Keychain.</summary>
internal static class SteamKeychain
{
    public const int KeySize = 32;
    // Format v1: [version=1 (1)][nonce (12)][tag (16)][ciphertext]
    // Format v2: [version=2 (1)][slot (1)][nonce (12)][tag (16)][ciphertext] with [version, slot] as AAD.
    private const byte FormatVersion = 1;
    private const byte FormatVersionWithSlot = 2;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int NonceOffsetV1 = 1;
    private const int TagOffsetV1 = NonceOffsetV1 + NonceSize;
    private const int HeaderSizeV1 = TagOffsetV1 + TagSize;
    private const int SlotOffsetV2 = 1;
    private const int NonceOffsetV2 = 2;
    private const int TagOffsetV2 = NonceOffsetV2 + NonceSize;
    private const int HeaderSizeV2 = TagOffsetV2 + TagSize;

    public static AppleKeychain Open() => new(AppleKeychain.ApplicationIdentifier() + ".steam");

    public static string Seal(byte[] key, string plaintext)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(plaintext);
        try
        {
            var result = new byte[HeaderSizeV1 + bytes.Length];
            result[0] = FormatVersion;
            RandomNumberGenerator.Fill(result.AsSpan(NonceOffsetV1, NonceSize));
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(result.AsSpan(NonceOffsetV1, NonceSize), bytes, result.AsSpan(HeaderSizeV1), result.AsSpan(TagOffsetV1, TagSize));
            return Convert.ToBase64String(result);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public static string Seal(byte[] key, byte slot, string plaintext)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(plaintext);
        try
        {
            var result = new byte[HeaderSizeV2 + bytes.Length];
            result[0] = FormatVersionWithSlot;
            result[SlotOffsetV2] = slot;
            RandomNumberGenerator.Fill(result.AsSpan(NonceOffsetV2, NonceSize));
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(
                result.AsSpan(NonceOffsetV2, NonceSize),
                bytes,
                result.AsSpan(HeaderSizeV2),
                result.AsSpan(TagOffsetV2, TagSize),
                result.AsSpan(0, NonceOffsetV2));
            return Convert.ToBase64String(result);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public static bool TryReadSlot(string? ciphertext, out byte slot)
    {
        slot = 0;
        if (string.IsNullOrEmpty(ciphertext)) return false;
        try
        {
            byte[] data = Convert.FromBase64String(ciphertext);
            if (data.Length < HeaderSizeV2 || data[0] != FormatVersionWithSlot || data[SlotOffsetV2] > 1) return false;
            slot = data[SlotOffsetV2];
            return true;
        }
        catch (FormatException) { return false; }
    }

    public static string? Open(AppleKeychain keychain, string keyAccount, string ciphertext) =>
        Open(keychain, keyAccount, null, ciphertext);

    public static string? Open(AppleKeychain keychain, string legacyAccount, Func<byte, string>? slotAccount, string ciphertext)
    {
        byte[]? key = null, plaintext = null;
        try
        {
            byte[] data = Convert.FromBase64String(ciphertext);
            if (data.Length == 0) return null;
            if (data[0] == FormatVersionWithSlot)
            {
                if (slotAccount == null || data.Length < HeaderSizeV2 || data[SlotOffsetV2] > 1) return null;
                key = keychain.Read(slotAccount(data[SlotOffsetV2]));
                if (key == null) return null;
                plaintext = new byte[data.Length - HeaderSizeV2];
                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(
                    data.AsSpan(NonceOffsetV2, NonceSize),
                    data.AsSpan(HeaderSizeV2),
                    data.AsSpan(TagOffsetV2, TagSize),
                    plaintext,
                    data.AsSpan(0, NonceOffsetV2));
                return Encoding.UTF8.GetString(plaintext);
            }
            if (data[0] == FormatVersion)
            {
                if (data.Length < HeaderSizeV1) return null;
                key = keychain.Read(legacyAccount);
                if (key == null) return null;
                plaintext = new byte[data.Length - HeaderSizeV1];
                using var aes = new AesGcm(key, TagSize);
                aes.Decrypt(data.AsSpan(NonceOffsetV1, NonceSize), data.AsSpan(HeaderSizeV1), data.AsSpan(TagOffsetV1, TagSize), plaintext);
                return Encoding.UTF8.GetString(plaintext);
            }
            return null;
        }
        catch (FormatException) { return null; }
        catch (CryptographicException) { return null; }
        finally
        {
            if (key != null) CryptographicOperations.ZeroMemory(key);
            if (plaintext != null) CryptographicOperations.ZeroMemory(plaintext);
        }
    }
}

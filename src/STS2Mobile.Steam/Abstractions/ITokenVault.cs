namespace STS2Mobile.Steam.Abstractions;

/// <summary>
/// Encrypts one secret under a key of its own that is made new on each <see cref="Seal"/>, so storing a secret never has to unlock the
/// last key. A key can be locked to the device owner, so that reading it asks for Face ID, Touch ID or the passcode.
/// </summary>
public interface ITokenVault
{
    /// <summary>
    /// Encrypts <paramref name="plaintext"/> under a new key without touching the key protecting <paramref name="existingCiphertext"/>,
    /// invokes <paramref name="commit"/> with the sealed value, and retires superseded keys only after <paramref name="commit"/> returns.
    /// When <paramref name="requireLock"/> is true and the device cannot lock a key to the owner, returns false without rotating any key or
    /// calling <paramref name="commit"/>. Throws <see cref="InvalidOperationException"/> when the key store fails.
    /// </summary>
    bool Seal(string plaintext, bool lockToOwner, bool requireLock, string? existingCiphertext, Action<string> commit, out bool locked);

    /// <summary>
    /// Null when the key is gone or the value is not one it sealed. Throws <see cref="InvalidOperationException"/> when the key store fails,
    /// including when the owner did not unlock it.
    /// </summary>
    string? Open(string ciphertext);

    /// <summary>Deletes all keys held by the vault. Throws <see cref="InvalidOperationException"/> when the key store fails.</summary>
    void DeleteKey();
}

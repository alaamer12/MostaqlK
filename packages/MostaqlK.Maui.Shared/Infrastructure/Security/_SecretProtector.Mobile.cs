using System.Security.Cryptography;
using System.Text;
using Microsoft.Maui.Storage;

namespace MostaqlK.Infrastructure.Security;

/// <summary>
/// Shared Mobile OS family (Android/iOS/MacCatalyst) implementation for <see cref="SecretProtector"/>.
/// <para>
/// Current writes use AES-256-GCM with a random 32-byte data-encryption key that is generated once
/// and stored through <see cref="SecureStorage"/> — Android Keystore / iOS-Keychain-backed, so the
/// key never sits next to the ciphertext in the database. The blob is versioned with an ASCII
/// magic prefix so readers can tell it apart from legacy blobs.
/// </para>
/// <para>
/// Legacy blobs (pre-keystore, deterministic HKDF over <c>MachineName|UserName</c>) remain
/// readable through <see cref="DeriveMobileKey"/> so existing installs keep their session cookie
/// across the upgrade; new writes never use that path again.
/// </para>
/// </summary>
public static partial class SecretProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;
    private const string DekStorageKey = "mostaqlk.secret-store.dek.v1";

    private static readonly byte[] V2Magic = Encoding.ASCII.GetBytes("MostaqlK.Keystore.v2:");

    // PublicationOnly: a transient SecureStorage failure (keystore locked, first-call race)
    // must not be cached for the process lifetime — the next Protect/TryUnprotect retries.
    private static readonly Lazy<byte[]> MobileKey = new(LoadOrCreateMobileKey, LazyThreadSafetyMode.PublicationOnly);

    private static void ApplyMobileProtect(byte[] plainBytes, ref byte[]? cipherBytes)
    {
        var key = MobileKey.Value;
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plainBytes.Length];
        var tag = new byte[TagSize];

        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plainBytes, cipher, tag);

        var output = new byte[V2Magic.Length + NonceSize + TagSize + cipher.Length];
        V2Magic.CopyTo(output, 0);
        nonce.CopyTo(output, V2Magic.Length);
        tag.CopyTo(output, V2Magic.Length + NonceSize);
        cipher.CopyTo(output, V2Magic.Length + NonceSize + TagSize);
        cipherBytes = output;
    }

    private static void ApplyMobileUnprotect(byte[] cipherBytes, ref byte[]? plainBytes)
    {
        var isV2 = cipherBytes.AsSpan().StartsWith(V2Magic);
        var key = isV2 ? MobileKey.Value : DeriveMobileKey();
        var offset = isV2 ? V2Magic.Length : 0;

        if (cipherBytes.Length < offset + NonceSize + TagSize)
        {
            throw new CryptographicException("Secret blob is too short to be valid.");
        }

        var nonce = cipherBytes.AsSpan(offset, NonceSize);
        var tag = cipherBytes.AsSpan(offset + NonceSize, TagSize);
        var cipher = cipherBytes.AsSpan(offset + NonceSize + TagSize);
        var plain = new byte[cipher.Length];

        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(nonce, cipher, tag, plain);
        plainBytes = plain;
    }

    /// <summary>
    /// Loads the keystore-held data-encryption key, generating and persisting one on first use.
    /// <see cref="SecureStorage"/> is async-only while <see cref="SecretProtector.Protect"/> is
    /// synchronous, so the call is marshalled onto the thread pool once per process — the Lazy
    /// guarantees a single keystore round-trip regardless of caller threads.
    /// </summary>
    private static byte[] LoadOrCreateMobileKey()
    {
        try
        {
            var existing = Task.Run(() => SecureStorage.Default.GetAsync(DekStorageKey))
                .GetAwaiter().GetResult();
            if (!string.IsNullOrEmpty(existing))
            {
                var key = Convert.FromBase64String(existing);
                if (key.Length == KeySize)
                {
                    return key;
                }
            }

            var created = RandomNumberGenerator.GetBytes(KeySize);
            Task.Run(() => SecureStorage.Default.SetAsync(DekStorageKey, Convert.ToBase64String(created)))
                .GetAwaiter().GetResult();
            return created;
        }
        catch (Exception ex) when (ex is not CryptographicException)
        {
            throw new CryptographicException("Failed to access the platform keystore for secret protection.", ex);
        }
    }

    /// <summary>
    /// Legacy read path only: derives the pre-keystore deterministic key so blobs written before
    /// the SecureStorage migration still decrypt. Never used for new writes.
    /// </summary>
    private static byte[] DeriveMobileKey()
    {
        var material = string.Join(
            '|',
            Environment.MachineName,
            Environment.UserName,
            "MostaqlK.Mobile.Keystore.v1");

        return HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            Encoding.UTF8.GetBytes(material),
            outputLength: KeySize,
            salt: Entropy,
            info: Encoding.UTF8.GetBytes("mobile-cookie"));
    }
}

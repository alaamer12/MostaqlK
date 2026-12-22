using System.Security.Cryptography;
using System.Text;
using Microsoft.Maui.Storage;
using MostaqlK.Core.Platform;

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
    private const string LegacyDekStorageKey = "mostaqlk.secret-store.dek.v1";

    private static string DekStorageKey =>
        $"{ChannelIdentity.AppName}.secret-store.dek.v1".ToLowerInvariant();

    private static readonly byte[] V2Magic = Encoding.ASCII.GetBytes("MostaqlK.Keystore.v2:");

    // Serializes SecureStorage lookup + creation so concurrent threads can never race and
    // overwrite each other's DEK on first launch, while leaving failed reads uncached to retry.
    private static readonly Lock KeyLock = new();
    private static byte[]? _cachedKey;

    private static void ApplyMobileProtect(byte[] plainBytes, ref byte[]? cipherBytes)
    {
        var key = GetOrCreateMobileKey();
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
        var key = isV2 ? GetOrCreateMobileKey() : DeriveMobileKey();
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
    /// synchronous, so the call is marshalled onto the thread pool inside <see cref="KeyLock"/>
    /// once per process so concurrent threads never overwrite each other's generated key.
    /// </summary>
    private static byte[] GetOrCreateMobileKey()
    {
        lock (KeyLock)
        {
            if (_cachedKey is { } cached)
            {
                return cached;
            }

#pragma warning disable VSTHRD002 // Sync-over-async is deliberate: SecretProtector is a synchronous API and Task.Run escapes the sync context, so GetResult cannot deadlock.
            try
            {
                var primaryKey = DekStorageKey;
                var existing = Task.Run(() => SecureStorage.Default.GetAsync(primaryKey))
                    .GetAwaiter().GetResult();
                if (TryDecodeKey(existing, out var key))
                {
                    _cachedKey = key;
                    return key;
                }

                if (!string.Equals(primaryKey, LegacyDekStorageKey, StringComparison.Ordinal))
                {
                    var legacy = Task.Run(() => SecureStorage.Default.GetAsync(LegacyDekStorageKey))
                        .GetAwaiter().GetResult();
                    if (TryDecodeKey(legacy, out var legacyKey))
                    {
                        Task.Run(() => SecureStorage.Default.SetAsync(primaryKey, legacy!))
                            .GetAwaiter().GetResult();
                        _cachedKey = legacyKey;
                        return legacyKey;
                    }
                }

                var created = RandomNumberGenerator.GetBytes(KeySize);
                Task.Run(() => SecureStorage.Default.SetAsync(primaryKey, Convert.ToBase64String(created)))
                    .GetAwaiter().GetResult();
                _cachedKey = created;
                return created;
            }
#pragma warning restore VSTHRD002
            catch (Exception ex) when (ex is not CryptographicException)
            {
                throw new CryptographicException("Failed to access the platform keystore for secret protection.", ex);
            }
        }
    }

    private static bool TryDecodeKey(string? encoded, out byte[] key)
    {
        if (!string.IsNullOrEmpty(encoded))
        {
            var candidate = Convert.FromBase64String(encoded);
            if (candidate.Length == KeySize)
            {
                key = candidate;
                return true;
            }
        }

        key = [];
        return false;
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

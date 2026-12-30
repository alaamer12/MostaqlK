using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using MostaqlK.Core.Primitives;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// AES-GCM-backed opaque pagination cursor for Platform API v1. Payload
/// <c>{ seq, filterDigest, issuedAtUtc }</c> is protected via
/// <see cref="IDataProtectionProvider"/> purpose <c>"MostaqlK.PlatformApi.PageToken.v1"/>
/// — never raw Base64. Uniform 60-minute TTL; tokens bound to the issuing
/// <paramref name="filterDigest"/> so a cursor cannot be replayed against a different filter.
/// </summary>
public sealed class EncryptedPageTokenService(
    IDataProtectionProvider dataProtection,
    TimeProvider? timeProvider = null)
{
    /// <summary>Data-protection purpose isolating page tokens from every other protected payload.</summary>
    public const string Purpose = "MostaqlK.PlatformApi.PageToken.v1";

    /// <summary>Uniform token lifetime — every token dies 60 minutes after issue.</summary>
    public static readonly TimeSpan TokenTtl = TimeSpan.FromMinutes(60);

    private readonly IDataProtector _protector = dataProtection.CreateProtector(Purpose);
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    /// <summary>SHA-256 hex digest binding a token to its filter expression (empty filter digests too).</summary>
    public static string FilterDigest(string? filter)
    {
        var canonical = filter ?? string.Empty;
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }

    /// <summary>Decrypts and validates a token; returns the feed <c>seq</c> to resume after.</summary>
    /// <returns><see langword="false"/> on tamper, malformed payload, or expiry.</returns>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Ignored, Label = "undecodable token payload is a non-match, not an error")]
    public bool TryDecode(
        PlainString token,
        string expectedFilterDigest,
        out long afterSeq)
    {
        afterSeq = 0;
        byte[] plaintext;
        try
        {
            plaintext = _protector.Unprotect(Convert.FromBase64String(token.Value));
        }
        catch (Exception)
        {
            return false;
        }

        PageTokenPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<PageTokenPayload>(plaintext);
        }
        catch (JsonException)
        {
            return false;
        }

        if (payload is null
            || payload.Seq < 0
            || !CanonicalTimestamp.TryParseUtc(payload.IssuedAtUtc, out var issuedAt)
            || issuedAt + TokenTtl <= _time.GetUtcNow()
            || !string.Equals(payload.FilterDigestHash, expectedFilterDigest, StringComparison.Ordinal))
        {
            return false;
        }

        afterSeq = payload.Seq;
        return true;
    }

    /// <summary>Encrypts a cursor positioned just after <paramref name="afterSeq"/>.</summary>
    public string Encode(long afterSeq, string filterDigest)
    {
        var payload = new PageTokenPayload(
            afterSeq,
            filterDigest,
            CanonicalTimestamp.NowUtcIso(_time));
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(payload);
        return Convert.ToBase64String(_protector.Protect(plaintext));
    }

    private sealed record PageTokenPayload(long Seq, string FilterDigestHash, string IssuedAtUtc);
}

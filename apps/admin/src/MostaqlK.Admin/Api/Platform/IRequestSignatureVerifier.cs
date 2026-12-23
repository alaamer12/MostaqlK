namespace MostaqlK.Admin.Api.Platform;

/// <summary>Outcome of an HTTP message signature verification attempt.</summary>
public enum SignatureVerification
{
    /// <summary>No signature material was presented — key-only tier applies.</summary>
    NotPresent,

    /// <summary>Signature verified against the consumer's registered key material.</summary>
    Verified,

    /// <summary>Signature material was present but failed verification.</summary>
    Rejected,
}

/// <summary>
/// Upgrade seam for asymmetric request signing (<c>RFC 9421</c> HTTP Message Signatures +
/// <c>RFC 9530 Content-Digest</c>, Ed25519/ECDSA P-256, 5-minute replay window, strict
/// <c>alg</c> allowlist, mandatory covered components). Phase 6 wires the real verifier;
/// the key-only internal tier ships <see cref="NoOpRequestSignatureVerifier"/>.
/// </summary>
public interface IRequestSignatureVerifier
{
    /// <summary>
    /// Verifies the request's signature headers against the already-authenticated consumer.
    /// Implementations must verify over the raw buffered body bytes and enforce the replay
    /// window; they must never throw for malformed input — return
    /// <see cref="SignatureVerification.Rejected"/> instead.
    /// </summary>
    public Task<SignatureVerification> VerifyAsync(
        Microsoft.AspNetCore.Http.HttpContext context,
        ApiConsumerContext consumer,
        CancellationToken cancellationToken);
}

/// <summary>
/// Key-only tier verifier: accepts requests carrying no signature material and rejects any
/// request that does (fail-closed until the RFC 9421 verifier lands — a forged
/// <c>Signature</c> header can never silently downgrade to key-only auth).
/// </summary>
public sealed class NoOpRequestSignatureVerifier : IRequestSignatureVerifier
{
    /// <inheritdoc />
    public Task<SignatureVerification> VerifyAsync(
        Microsoft.AspNetCore.Http.HttpContext context,
        ApiConsumerContext consumer,
        CancellationToken cancellationToken)
    {
        var hasSignature = context.Request.Headers.ContainsKey("Signature")
            || context.Request.Headers.ContainsKey("Signature-Input")
            || context.Request.Headers.ContainsKey("Content-Digest");
        return Task.FromResult(hasSignature
            ? SignatureVerification.Rejected
            : SignatureVerification.NotPresent);
    }
}

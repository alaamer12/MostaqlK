using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Infrastructure.Http.Transport;

/// <summary>
/// One outbound HTTP exchange requested from a transport plugin. URLs arrive already approved by
/// the pipeline's Ladder-A security rungs; plugins must NOT follow redirects, re-validate URLs,
/// or exceed <see cref="MaxBodyBytes"/> — those are engine-owned guarantees.
/// </summary>
public sealed record TransportSendRequest(
    HttpMethod Method,
    Uri Url,
    IReadOnlyList<KeyValuePair<string, string>> Headers,
    byte[]? Body,
    TimeSpan Timeout,
    PositiveLong MaxBodyBytes);

/// <summary>
/// Transport-neutral response returned by every plugin: status, headers (duplicates preserved,
/// e.g. <c>Set-Cookie</c>), and a body already bounded by <see cref="TransportSendRequest.MaxBodyBytes"/>.
/// </summary>
public sealed record TransportSendResponse(
    HttpStatusCodeValue Status,
    IReadOnlyList<KeyValuePair<string, string>> Headers,
    byte[] Body)
{
    /// <summary>Looks up the first header value by case-insensitive name, or null.</summary>
    public string? Header(string name) =>
        Headers.Where(pair => string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value)
            .FirstOrDefault();
}

/// <summary>
/// Typed outcome of a full ladder run — totality guarantee: exactly one of
/// <see cref="Won"/>/<see cref="Exhausted"/>, never null, never an unhandled exception escaping
/// the interpret boundary (unexpected plugin faults are captured into <c>LastError</c>).
/// </summary>
public abstract record TransportAttemptOutcome
{
    private TransportAttemptOutcome(TransportAuditTrail audit) => Audit = audit;

    /// <summary>The audit trail every outcome carries (winner, rule id, witnesses, budgets).</summary>
    public TransportAuditTrail Audit { get; }

    /// <summary>A rung produced the response; the ladder won.</summary>
    public sealed record Won(TransportSendResponse Response, TransportAuditTrail Audit)
        : TransportAttemptOutcome(Audit);

    /// <summary>The ladder terminated without a winning response.</summary>
    /// <param name="LastResponse">
    /// The final response the ladder saw before terminating, when one existed — carried so the
    /// caller can honor transport hints the <see cref="DomainError"/> cannot express (e.g. a 429's
    /// <c>Retry-After</c> header, Delta or HTTP-Date form). Null when every attempt failed before
    /// a response arrived.
    /// </param>
    public sealed record Exhausted(
        TransportAuditTrail Audit,
        LadderRuleId TerminalRuleId,
        DomainError LastError,
        TransportSendResponse? LastResponse = null)
        : TransportAttemptOutcome(Audit);
}

/// <summary>
/// Fail-loud contract violation carrying its <see cref="DomainError"/> (TR-001 missing custom
/// key, TR-002 duplicate key). These are programmer errors — thrown, never returned as
/// <see cref="Result{T}.Err"/> — so they bypass the ladder's totality guarantee on purpose.
/// </summary>
public sealed class TransportContractException : Exception
{
    /// <summary>Creates an empty contract violation.</summary>
    public TransportContractException()
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    public TransportContractException(string? message) : base(message)
    {
    }

    /// <summary>Creates the exception wrapping an inner exception.</summary>
    public TransportContractException(string? message, Exception? innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Creates the exception wrapping <paramref name="error"/>.</summary>
    public TransportContractException(DomainError error)
        : base(error.ToString()) => Error = error ?? throw new ArgumentNullException(nameof(error));

    /// <summary>The structured transport error this violation maps to (null for message-only ctors).</summary>
    public DomainError? Error { get; }
}

/// <summary>
/// Optional WAF-token mint seam consumed by the interpret boundary on
/// <see cref="LadderActionKind.MintAndRetryOnce"/> decisions. Implementations live in the source
/// modules (e.g. Mostaql's WebView mint); the pipeline calls it at most once per rung attempt.
/// </summary>
public interface IWafTokenProvider
{
    /// <summary>Attempts to mint a fresh session token; returns the <c>Cookie</c> header value or null.</summary>
    public Task<string?> MintAsync(ISourceDescriptor descriptor, Uri url, CancellationToken cancellationToken);

    /// <summary>
    /// Drops any cached token for <paramref name="descriptor"/> so the next
    /// <see cref="MintAsync"/> call forces a fresh mint instead of replaying a rejected token.
    /// </summary>
    public void Invalidate(ISourceDescriptor descriptor)
    {
    }
}

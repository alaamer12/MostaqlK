using MostaqlK.Core;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// One structured validation failure inside a Platform API request (filter predicate, field mask,
/// page token segment). Serialized into the RFC 9457 <c>errors[]</c> array — the machine-first
/// channel that survives deletion of the human <c>detail</c> string.
/// </summary>
public sealed record PlatformApiErrorInfo(
    string? Field,
    int? Offset,
    string? Token,
    string? Reason,
    string? Suggestion,
    string? Detail = null);

/// <summary>
/// Carries a fully-formed RFC 9457 problem payload from a Platform API handler to the response
/// writer: HTTP status, stable machine <see cref="Code"/> (API-001..API-015), machine-readable
/// <paramref name="Errors"/>, and the optional human <paramref name="Detail"/>.
/// </summary>
public sealed record PlatformApiProblem(
    int Status,
    string Code,
    string Title,
    string? Detail,
    string? Instance,
    IReadOnlyList<PlatformApiErrorInfo>? Errors = null);

/// <summary>
/// Single-origin factory for every Platform API v1 error. Codes are locked by
/// <c>docs/api/API-CONTRACT.md</c> §6; new codes append, never reuse.
/// </summary>
public static class PlatformApiErrors
{
    private static NonEmptyString Code(string value) => NonEmptyString.From(PlainString.From(value));

    /// <summary>API-001 — missing/invalid consumer credentials.</summary>
    public static PlatformApiProblem Unauthenticated(string? detail = null) =>
        new(401, "API-001", "Unauthenticated", detail ?? "A valid consumer API key is required.", null);

    /// <summary>API-002 — unknown, expired, or revoked consumer key.</summary>
    public static PlatformApiProblem InvalidKey(string? detail = null) =>
        new(401, "API-002", "Invalid consumer key", detail ?? "The supplied API key is not recognized or has been revoked.", null);

    /// <summary>API-003 — authenticated consumer lacks the required scope (BFLA).</summary>
    public static PlatformApiProblem InsufficientScope(string? detail = null) =>
        new(403, "API-003", "Insufficient scope", detail ?? "The consumer key does not carry the required scope.", null);

    /// <summary>API-004 — invalid filter syntax or non-allowlisted field.</summary>
    public static PlatformApiProblem InvalidFilter(string? detail, IReadOnlyList<PlatformApiErrorInfo>? errors = null) =>
        new(400, "API-004", "Invalid filter", detail ?? "The filter expression is invalid.", null, errors);

    /// <summary>API-005 — tampered, expired, or filter-mismatched page token.</summary>
    public static PlatformApiProblem InvalidPageToken(string? detail = null) =>
        new(400, "API-005", "Invalid page token", detail ?? "The page token is invalid, expired, or does not match this filter.", null);

    /// <summary>API-006 — invalid field mask expression.</summary>
    public static PlatformApiProblem InvalidFieldMask(string? detail, IReadOnlyList<PlatformApiErrorInfo>? errors = null) =>
        new(400, "API-006", "Invalid field mask", detail ?? "The fieldMask parameter is invalid.", null, errors);

    /// <summary>API-007 — resource id failed format or checksum validation.</summary>
    public static PlatformApiProblem InvalidResourceId(string? detail = null) =>
        new(400, "API-007", "Invalid resource id", detail ?? "The resource identifier is malformed or fails its checksum.", null);

    /// <summary>API-008 — resource absent or masked from this consumer.</summary>
    public static PlatformApiProblem NotFound(string? detail = null) =>
        new(404, "API-008", "Not found", detail ?? "The requested resource does not exist.", null);

    /// <summary>API-009 — method not supported on this resource.</summary>
    public static PlatformApiProblem MethodNotAllowed(string? detail = null) =>
        new(405, "API-009", "Method not allowed", detail ?? "This resource supports GET and HEAD only.", null);

    /// <summary>API-010 — consumer rate limit exceeded.</summary>
    public static PlatformApiProblem RateLimited(int retryAfterSeconds) =>
        new(429, "API-010", "Rate limited", $"Rate limit exceeded; retry after {retryAfterSeconds} seconds.", null);

    /// <summary>API-011 — request body exceeds the configured cap.</summary>
    public static PlatformApiProblem PayloadTooLarge(string? detail = null) =>
        new(413, "API-011", "Payload too large", detail ?? "The request body exceeds the maximum allowed size.", null);

    /// <summary>API-012 — idempotency key conflict (in-flight or hash mismatch).</summary>
    public static PlatformApiProblem IdempotencyConflict(string? detail = null) =>
        new(409, "API-012", "Idempotency conflict", detail ?? "The Idempotency-Key conflicts with an in-flight or different request.", null);

    /// <summary>API-013 — conditional request precondition failed.</summary>
    public static PlatformApiProblem PreconditionFailed(string? detail = null) =>
        new(412, "API-013", "Precondition failed", detail ?? "The If-Match precondition does not match the current resource.", null);

    /// <summary>API-014 — backing store unavailable.</summary>
    public static PlatformApiProblem StoreUnavailable(string? detail = null) =>
        new(503, "API-014", "Store unavailable", detail ?? "The backing store is temporarily unavailable.", null);

    /// <summary>API-015 — sanitized internal error.</summary>
    public static PlatformApiProblem Internal(string? detail = null) =>
        new(500, "API-015", "Internal error", detail ?? "An unexpected error occurred.", null);

    /// <summary>API-016 — the source's own listing fetch rejected the saved query.</summary>
    public static PlatformApiProblem QueryRejected(string? detail = null) =>
        new(422, "API-016", "Query rejected", detail ?? "The source could not serve this query.", null);

    /// <summary>API-004 variant — saved-query text failed shape validation.</summary>
    public static PlatformApiProblem InvalidQuery(string? detail = null,
        IReadOnlyList<PlatformApiErrorInfo>? errors = null) =>
        new(400, "API-004", "Invalid query", detail ?? "The query text is invalid.", null, errors);

    /// <summary>API-004 variant — pasted URL host or sourceId is not a registered source.</summary>
    public static PlatformApiProblem UnknownQuerySource(string? detail = null) =>
        new(400, "API-004", "Unknown source", detail ?? "The query does not belong to a monitored source.", null);

    /// <summary>Non-NFC string ingress rejection (contract §5.3).</summary>
    public static PlatformApiProblem NonNfcString(string field) =>
        new(400, "API-004", "Invalid string", $"Field '{field}' must be UTF-8 NFC normalized.", null,
        [new PlatformApiErrorInfo(field, null, null, "non_nfc", null)]);

    /// <summary>Duplicate single-valued query parameter rejection (HTTP Parameter Pollution guard).</summary>
    public static PlatformApiProblem DuplicateQueryParameter(string field) =>
        new(400, "API-004", "Duplicate query parameter",
            $"Query parameter '{field}' must appear at most once.", null,
            [new PlatformApiErrorInfo(field, null, null, "duplicate_parameter", null)]);

    /// <summary>Audit-write failure mapped cleanly to RFC 9457 without inline DomainError literals.</summary>
    public static PlatformApiProblem AnalyticsAuditFailed() =>
        new(500, "analytics.audit_failed", "Analytics request failed",
            "The export was not started because its required audit record could not be written.", null);

    /// <summary>Generic bad request for query-shape violations.</summary>
    public static PlatformApiProblem BadRequest(string code, string title, string? detail, IReadOnlyList<PlatformApiErrorInfo>? errors = null) =>
        new(400, code, title, detail, null, errors);

    /// <summary>Rotate-key failure as a typed DomainError (preferred over throwing exceptions).</summary>
    public static DomainError ConsumerRotationFailedError(ApiConsumerId consumerId) =>
        new(
            Code("API-008"),
            NonEmptyString.From(PlainString.From($"Cannot rotate key: consumer '{consumerId}' is missing or revoked.")),
            NonEmptyString.From(PlainString.From("The consumer account could not be rotated.")),
            NonEmptyString.From(PlainString.From("Verify the consumer id exists and is active.")));

    /// <summary>Rotate-key failure: consumer missing or revoked (kept for ApiConsumerStore outside W5 scope).</summary>
    public static InvalidOperationException ConsumerRotationFailed(string consumerId) =>
        new($"Cannot rotate key: consumer '{consumerId}' is missing or revoked.");

    /// <summary>CLI argument failure: unknown scope literal.</summary>
    public static ArgumentException UnknownScopeArgument(string scope, IEnumerable<string> valid) =>
        new($"Unknown scope '{scope}'. Valid: {string.Join(", ", valid.OrderBy(v => v, StringComparer.Ordinal))}");
}

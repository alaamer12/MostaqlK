using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FlowControl;

/// <summary>
/// Single-origin flow-control error registry (<c>FLW-001</c>..<c>FLW-010</c>).
/// Strictly free of embedded Arabic literals: <see cref="DomainError.ExternalMessage"/> and
/// <see cref="DomainError.FixMessage"/> hold canonical <c>Core/Languages/</c> keys resolved
/// at the display boundary.
/// </summary>
public static class FlowControlErrors
{
    private const string CodeInvalidBound = "FLW-001";
    private const string CodeDuplicateTributary = "FLW-002";
    private const string CodeCreditsExhausted = "FLW-003";
    private const string CodeCodelShed = "FLW-004";
    private const string CodeWriteBarrierTimeout = "FLW-005";
    private const string CodeRateLimitedBackoff = "FLW-006";
    private const string CodeTransportDisallowed = "FLW-007";
    private const string CodeDelayWheelFull = "FLW-008";
    private const string CodeMobileQuotaExhausted = "FLW-009";
    private const string CodeCloudPushUnavailable = "FLW-010";

    private static DomainError Make(
        string code,
        string internalMessage,
        string externalKey,
        string fixKey,
        Exception? cause = null) =>
        new(
            NonEmptyString.From(PlainString.From(code)),
            NonEmptyString.From(PlainString.From(internalMessage)),
            NonEmptyString.From(PlainString.From(externalKey)),
            NonEmptyString.From(PlainString.From(fixKey)),
            cause);

    /// <summary>FLW-001 (Throw) — invalid flow bound configuration.</summary>
    public static ArgumentOutOfRangeException InvalidBound(NonEmptyString field, PlainString value) =>
        new(field.Value, value.Value, $"{CodeInvalidBound}: Invalid flow bound for '{field.Value}'.");

    /// <summary>FLW-002 (Throw) — duplicate tributary registration.</summary>
    public static InvalidOperationException DuplicateTributary(NonEmptyString tributaryKey) =>
        new($"{CodeDuplicateTributary}: Duplicate tributary '{tributaryKey.Value}' registered.");

    /// <summary>FLW-003 (Result.Err) — credit pool exhausted; caller must yield.</summary>
    public static DomainError CreditsExhausted(FlowStageId stage, UtcInstant wakeAtUtc, ResourcePressureLevel pressure) =>
        Make(
            CodeCreditsExhausted,
            $"Credit pool exhausted on stage={stage} pressure={pressure}; yield until {wakeAtUtc}.",
            "flow.err.credits_exhausted",
            "flow.fix.auto_retry");

    /// <summary>FLW-004 (Result.Err) — non-critical Cold-lane work shed by CoDel guard.</summary>
    public static DomainError CodelShed(NonNegativeLong sojournMs) =>
        Make(
            CodeCodelShed,
            $"Cold lane item shed by CoDel; sojournMs={sojournMs.Value}.",
            "flow.err.codel_shed",
            "flow.fix.defer_cold_work");

    /// <summary>FLW-005 (Result.Err) — SqliteWriteBarrier queue full or flush timed out.</summary>
    public static DomainError WriteBarrierTimeout(Exception? cause = null) =>
        Make(
            CodeWriteBarrierTimeout,
            "Write barrier queue full or flush timeout.",
            "flow.err.write_barrier_timeout",
            "flow.fix.retry_commit",
            cause);

    /// <summary>FLW-006 (Result.Err) — tributary backing off until external Retry-After / cooldown.</summary>
    public static DomainError RateLimitedBackoff(UtcInstant retryAtUtc, FlowReasonCode reason) =>
        Make(
            CodeRateLimitedBackoff,
            $"Tributary backing off until {retryAtUtc} (reason={reason}).",
            "flow.err.rate_limited_backoff",
            "flow.fix.wait_retry_after");

    /// <summary>FLW-007 (Result.Err) — requested transport tier disallowed by active surface envelope.</summary>
    public static DomainError TransportDisallowed(TransportTier requestedTier, NonEmptyString surfaceName) =>
        Make(
            CodeTransportDisallowed,
            $"TransportTier={requestedTier} disallowed by surface envelope '{surfaceName}'.",
            "flow.err.transport_disallowed",
            "flow.fix.switch_surface_or_mode");

    /// <summary>FLW-008 (Result.Err) — DelayWheel capacity ceiling reached; persisted to durable DB queue.</summary>
    public static DomainError DelayWheelFull(PositiveInt capacity) =>
        Make(
            CodeDelayWheelFull,
            $"DelayWheel capacity={capacity.Value} reached; persisted to DB.",
            "flow.err.delay_wheel_full",
            "flow.fix.db_fallback_active");

    /// <summary>FLW-009 (Result.Err) — OS background execution quota reached and checkpointed.</summary>
    public static DomainError MobileQuotaExhausted(NonEmptyString reason) =>
        Make(
            CodeMobileQuotaExhausted,
            $"OS background quota reached; checkpointed ({reason}).",
            "flow.err.mobile_quota_exhausted",
            "flow.fix.enable_cloud_push_or_wait");

    /// <summary>FLW-010 (Result.Err) — Cloud Push channel unreachable or device token revoked.</summary>
    public static DomainError CloudPushUnavailable(Exception? cause = null) =>
        Make(
            CodeCloudPushUnavailable,
            "Cloud push channel unreachable or token revoked.",
            "flow.err.cloud_push_unavailable",
            "flow.fix.retry_or_temp_local_scan",
            cause);
}

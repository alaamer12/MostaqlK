using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Access;

/// <summary>
/// Single-origin access-snapshot error factories (ACC-001..008). Expected
/// failures return <see cref="DomainError"/> — never thrown, never
/// stringly-typed. Souls treat any error as "no commercial data" and fail
/// closed per their tier contract.
/// </summary>
public static class AccessErrors
{
    private const string CodeSnapshotUnavailable = "ACC-001";
    private const string CodeSnapshotCorrupt = "ACC-002";
    private const string CodePlanUnknown = "ACC-003";
    private const string CodeQuotaWindowInvalid = "ACC-004";
    private const string CodeSubjectUnknown = "ACC-005";
    private const string CodeProviderUnreachable = "ACC-006";
    private const string CodeSnapshotStale = "ACC-007";
    private const string CodeInternal = "ACC-008";

    private static DomainError Make(string code, string message) =>
        new(
            NonEmptyString.From(PlainString.From(code)),
            NonEmptyString.From(PlainString.From(message)),
            NonEmptyString.From(PlainString.From(message)));

    /// <summary>ACC-001 — snapshot store unreachable.</summary>
    public static DomainError SnapshotUnavailable() =>
        Make(CodeSnapshotUnavailable, "The entitlement/quota snapshot store is unavailable.");

    /// <summary>ACC-002 — snapshot payload corrupt or unparseable.</summary>
    public static DomainError SnapshotCorrupt() =>
        Make(CodeSnapshotCorrupt, "The entitlement/quota snapshot payload is corrupt.");

    /// <summary>ACC-003 — plan tier referenced by the snapshot is unknown.</summary>
    public static DomainError PlanUnknown() =>
        Make(CodePlanUnknown, "The snapshot references an unknown plan tier.");

    /// <summary>ACC-004 — quota metering window is invalid (start &gt;= reset).</summary>
    public static DomainError QuotaWindowInvalid() =>
        Make(CodeQuotaWindowInvalid, "The quota snapshot window is invalid.");

    /// <summary>ACC-005 — subject identity cannot be resolved.</summary>
    public static DomainError SubjectUnknown() =>
        Make(CodeSubjectUnknown, "The subject identity cannot be resolved.");

    /// <summary>ACC-006 — remote billing/quota provider unreachable.</summary>
    public static DomainError ProviderUnreachable() =>
        Make(CodeProviderUnreachable, "The remote billing/quota provider is unreachable.");

    /// <summary>ACC-007 — snapshot is stale beyond the allowed grace window.</summary>
    public static DomainError SnapshotStale() =>
        Make(CodeSnapshotStale, "The snapshot is stale beyond the allowed grace window.");

    /// <summary>ACC-008 — internal snapshot pipeline failure.</summary>
    public static DomainError Internal() =>
        Make(CodeInternal, "An internal snapshot pipeline failure occurred.");
}

using MostaqlK.Core;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Single-origin /ff error factories (FF-001..FF-008). Expected failures return
/// <see cref="DomainError"/> — never thrown, never stringly-typed. Throw contract
/// is reserved for startup/registration invariants (parent cycle, duplicate rule
/// id/priority, unregistered key in dev/test), enforced by
/// <see cref="FlagRuleEngine.ValidateCatalog"/>.
/// </summary>
public static class FeatureFlagErrors
{
    private const string CodeInvalidFlagKey = "FF-001";
    private const string CodeParentCycleOrMissing = "FF-002";
    private const string CodeUnregisteredFlag = "FF-003";
    private const string CodeRemoteFetchFailed = "FF-004";
    private const string CodeCorruptSnapshot = "FF-005";
    private const string CodeOverrideRejected = "FF-006";
    private const string CodePreconditionFailed = "FF-007";
    private const string CodeIdempotencyConflict = "FF-008";

    private static DomainError Make(string code, string message, string fix) =>
        new(
            NonEmptyString.From(PlainString.From(code)),
            NonEmptyString.From(PlainString.From(message)),
            NonEmptyString.From(PlainString.From(message)),
            NonEmptyString.From(PlainString.From(fix)));

    /// <summary>FF-001 — malformed or default <see cref="Types.Brands.FeatureFlagKey"/>.</summary>
    public static DomainError InvalidFlagKey() =>
        Make(CodeInvalidFlagKey, "The feature flag key is invalid.", "Use a canonical <type>.<domain>.<feature> key.");

    /// <summary>FF-002 — parent chain cycles or references an unregistered flag.</summary>
    public static DomainError ParentCycleOrMissing(PlainString detail) =>
        Make(CodeParentCycleOrMissing, $"Flag parent chain is invalid: {detail}.", "Fix the parent reference in the owning flag catalog.");

    /// <summary>FF-003 — evaluation requested for a key absent from every catalog.</summary>
    public static DomainError UnregisteredFlag(PlainString key) =>
        Make(CodeUnregisteredFlag, $"Feature flag '{key}' is not registered.", "Register the flag in its owning tier catalog or fix the key.");

    /// <summary>FF-004 — remote flag fetch failed; caller serves stale snapshot or safe default.</summary>
    public static DomainError RemoteFetchFailed(PlainString detail) =>
        Make(CodeRemoteFetchFailed, $"Feature flag fetch failed: {detail}.", "Verify connectivity to the Platform API; stale snapshot may be served within grace.");

    /// <summary>FF-005 — persisted snapshot is corrupt; file preserved for forensics.</summary>
    public static DomainError CorruptSnapshot(PlainString path) =>
        Make(CodeCorruptSnapshot, $"Feature flag snapshot at '{path}' is corrupt and was preserved.", "Inspect the file, then delete it to force a fresh fetch.");

    /// <summary>FF-006 — override rejected because the environment forbids overrides.</summary>
    public static DomainError OverrideRejected(PlainString detail) =>
        Make(CodeOverrideRejected, $"Flag override rejected: {detail}.", "Overrides are only permitted where CanOverrideFeatureFlags is true.");

    /// <summary>FF-007 — ETag/If-Match precondition failed on a flag mutation.</summary>
    public static DomainError PreconditionFailed() =>
        Make(CodePreconditionFailed, "The flag resource changed since it was read.", "Re-read the flag and retry with the current ETag.");

    /// <summary>FF-008 — Idempotency-Key replayed with a different request body.</summary>
    public static DomainError IdempotencyConflict() =>
        Make(CodeIdempotencyConflict, "The Idempotency-Key was already used with a different request.", "Use a fresh Idempotency-Key for a new mutation.");
}

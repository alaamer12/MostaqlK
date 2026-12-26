using MostaqlK.Core;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Capabilities;

/// <summary>
/// Single-origin /fc error factories (FC-001..FC-006). Expected failures return
/// <see cref="DomainError"/> — never thrown, never stringly-typed. Throw contract
/// is reserved for startup/registration invariants (duplicate declarations,
/// unregistered capability ids in dev/test), enforced by manifest/evaluator
/// constructors and gates.
/// </summary>
public static class CapabilityErrors
{
    private const string CodeUndeclaredCapability = "FC-001";
    private const string CodeRestrictiveCeiling = "FC-002";
    private const string CodeInvalidResolution = "FC-003";
    private const string CodeMissingArtifactBinding = "FC-004";
    private const string CodeFlagBindingMissing = "FC-005";
    private const string CodeDegradationProfileMissing = "FC-006";

    private static DomainError Make(string code, string message, string fix) =>
        new(
            NonEmptyString.From(PlainString.From(code)),
            NonEmptyString.From(PlainString.From(message)),
            NonEmptyString.From(PlainString.From(message)),
            NonEmptyString.From(PlainString.From(fix)));

    /// <summary>FC-001 — capability is not declared by the source or any ancestor (fail-closed baseline).</summary>
    public static DomainError UndeclaredCapability(PlainString capabilityId) =>
        Make(CodeUndeclaredCapability, $"Capability '{capabilityId}' is not declared by this source.", "Declare the capability in the source manifest or a catalog baseline.");

    /// <summary>FC-002 — an ancestor declaration caps a descendant as Unsupported (restrictive ceiling).</summary>
    public static DomainError RestrictiveCeiling(PlainString capabilityId, PlainString ancestorId) =>
        Make(CodeRestrictiveCeiling, $"Capability '{capabilityId}' is capped Unsupported by ancestor '{ancestorId}'.", "Declare an explicit override on the sub-path, or widen the ancestor declaration.");

    /// <summary>FC-003 — manifest or evaluator received an uninitialized/default capability id.</summary>
    public static DomainError InvalidResolution(PlainString detail) =>
        Make(CodeInvalidResolution, $"Capability resolution is invalid: {detail}.", "Pass an initialized CapabilityId and a non-null source descriptor.");

    /// <summary>FC-004 — a surface requested a concrete artifact binding the declaration does not carry.</summary>
    public static DomainError MissingArtifactBinding(PlainString capabilityId, PlainString artifactKind) =>
        Make(CodeMissingArtifactBinding, $"Capability '{capabilityId}' has no '{artifactKind}' artifact binding.", "Add the binding to the capability declaration or gate the surface on availability.");

    /// <summary>FC-005 — flag-gated capability evaluation was requested without an evaluator.</summary>
    public static DomainError FlagBindingMissing(PlainString capabilityId) =>
        Make(CodeFlagBindingMissing, $"Capability '{capabilityId}' is flag-bound but no IFeatureFlagEvaluator was supplied.", "Compose RuntimeFeatureFlagEvaluator or pass flagEvaluator: null deliberately for structural-only checks.");

    /// <summary>FC-006 — no degradation profile exists for the requested consumer surface kind.</summary>
    public static DomainError DegradationProfileMissing(PlainString surfaceKind) =>
        Make(CodeDegradationProfileMissing, $"No degradation profile is registered for surface '{surfaceKind}'.", "Add the surface kind to CapabilityDegradationProfiles or use a registered kind.");
}

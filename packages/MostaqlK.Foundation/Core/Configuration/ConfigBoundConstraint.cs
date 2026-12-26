using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Configuration;

/// <summary>
/// One constraint row contributed by a bound layer for a single
/// <see cref="SettingKey"/>: which layer, which interval, why, and — for the
/// plan layer — the upgrade remediation the UI may show. All fields are data;
/// no layer logic lives here.
/// </summary>
/// <param name="Layer">The bound layer this constraint belongs to.</param>
/// <param name="Key">Setting the constraint applies to.</param>
/// <param name="Bound">The layer's interval for the setting.</param>
/// <param name="ReasonCode">Machine vocabulary for why the bound exists.</param>
/// <param name="EnvelopeId">Surface-envelope identity when <paramref name="Layer"/> is <see cref="BoundLimitingLayer.Surface"/>.</param>
/// <param name="RequiredPlan">Plan tier required to lift a plan-layer bound.</param>
/// <param name="UpgradeActionKey">Deep-link/telemetry key for the upgrade CTA.</param>
/// <param name="Message">Optional human-readable explanation.</param>
public sealed record ConfigBoundConstraint(
    BoundLimitingLayer Layer,
    SettingKey Key,
    NumericBound Bound,
    BoundReasonCode ReasonCode,
    ConfigEnvelopeId? EnvelopeId = null,
    PlanTierId? RequiredPlan = null,
    UpgradeActionKey? UpgradeActionKey = null,
    NonEmptyString? Message = null);

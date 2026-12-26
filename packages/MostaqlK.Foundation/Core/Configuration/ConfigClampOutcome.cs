using Dunet;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Configuration;

/// <summary>
/// Why and how a requested value was clamped (or passed through) by
/// <see cref="EffectiveConfigResolver"/>. Exactly one member per resolution.
/// Presentation layers map outcomes to badges/CTAs — they never re-derive
/// which layer bound the value.
/// </summary>
[Union]
public abstract partial record ConfigClampOutcome
{
    /// <summary>The requested value passed through every layer untouched.</summary>
    public static ConfigClampOutcome Unclamped { get; } = new ConfigUnclamped();

    /// <summary>No clamp applied — the user's value is the effective value.</summary>
    public partial record ConfigUnclamped();

    /// <summary>
    /// Clamped by a safety layer (<see cref="BoundLimitingLayer.System"/>,
    /// <see cref="BoundLimitingLayer.Source"/>, or
    /// <see cref="BoundLimitingLayer.ChannelEnvironment"/>). Never paywall —
    /// these are technical limits, not upgrade levers.
    /// </summary>
    /// <param name="Layer">The safety layer that imposed the bound.</param>
    /// <param name="ReasonCode">Why the bound exists.</param>
    /// <param name="Message">Optional human-readable explanation.</param>
    public partial record ConfigClampedBySafety(
        BoundLimitingLayer Layer,
        BoundReasonCode ReasonCode,
        NonEmptyString? Message = null);

    /// <summary>
    /// Clamped by the host surface envelope. Never paywall — host capability is a
    /// technical property, not a commercial one.
    /// </summary>
    /// <param name="EnvelopeId">The envelope that imposed the bound.</param>
    /// <param name="ReasonCode">Why the bound exists.</param>
    /// <param name="Message">Optional human-readable explanation.</param>
    public partial record ConfigClampedBySurface(
        ConfigEnvelopeId EnvelopeId,
        BoundReasonCode ReasonCode,
        NonEmptyString? Message = null);

    /// <summary>
    /// Clamped by the plan entitlement layer — the ONLY outcome that may render an
    /// upgrade CTA, and only when no safety/surface layer ties the same cap
    /// (safety-first tie-break guarantees this).
    /// </summary>
    /// <param name="RequiredPlan">Plan tier that lifts the bound; null when the contributing layer cannot name it (the entitlement snapshot carries bounds, not upgrade targets).</param>
    /// <param name="UpgradeActionKey">Deep-link/telemetry key for the upgrade CTA.</param>
    /// <param name="Message">Optional human-readable explanation.</param>
    public partial record ConfigClampedByPlan(
        PlanTierId? RequiredPlan,
        UpgradeActionKey? UpgradeActionKey = null,
        NonEmptyString? Message = null);

    /// <summary>
    /// Layers were disjoint (<c>EffectiveMin &gt; EffectiveMax</c>) and the resolver
    /// failed closed to the safest boundary for the setting's direction. Always a
    /// diagnostic — never silently resolved.
    /// </summary>
    /// <param name="MinOwner">Layer owning the highest minimum.</param>
    /// <param name="MaxOwner">Layer owning the lowest maximum.</param>
    /// <param name="ReasonCode">Why the disjoint set was detected.</param>
    public partial record ConfigDisjointFallback(
        BoundLimitingLayer MinOwner,
        BoundLimitingLayer MaxOwner,
        BoundReasonCode ReasonCode);
}

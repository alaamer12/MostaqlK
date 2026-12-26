using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Configuration;

/// <summary>
/// Complete result of one <see cref="EffectiveConfigResolver.Resolve"/> call:
/// the clamped value plus the exact provenance — which layer bounded it, the
/// clamp outcome, the effective interval, and every constraint evaluated.
/// UI renders provenance badges from <see cref="Outcome"/>; enforcement code
/// consumes <see cref="Effective"/> only.
/// </summary>
/// <param name="Key">Setting resolved.</param>
/// <param name="Requested">Value the user/layer asked for.</param>
/// <param name="Effective">Clamped value enforcement must use.</param>
/// <param name="EffectiveMin">Highest minimum across layers, when any.</param>
/// <param name="EffectiveMax">Lowest maximum across layers, when any.</param>
/// <param name="LimitingLayer">Layer attributed for the binding bound (<see cref="BoundLimitingLayer.User"/> when unclamped).</param>
/// <param name="Outcome">Typed clamp provenance.</param>
/// <param name="EvaluatedConstraints">Every constraint row that participated.</param>
public sealed record EffectiveNumericResolution(
    SettingKey Key,
    PlainInt Requested,
    PlainInt Effective,
    PlainInt? EffectiveMin,
    PlainInt? EffectiveMax,
    BoundLimitingLayer LimitingLayer,
    ConfigClampOutcome Outcome,
    IReadOnlyList<ConfigBoundConstraint> EvaluatedConstraints);

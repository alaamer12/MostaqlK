using MostaqlK.Core.Environment;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// One declarative targeting rule for a flag. Every nullable axis is a wildcard
/// (<see langword="null"/> matches anything) — the single definition of wildcard
/// semantics shared with the <c>ff_targeting_rules</c> SQL schema, where NULL
/// columns mean the same thing. Rules are evaluated in ascending
/// <see cref="Priority"/> order; the first matching enabled rule decides.
/// </summary>
/// <param name="RuleId">Stable rule identifier.</param>
/// <param name="FlagKey">Flag this rule targets.</param>
/// <param name="Priority">Evaluation order; lower wins. Unique per flag.</param>
/// <param name="Enabled">Disabled rules are ignored entirely.</param>
/// <param name="Surface">Target surface wildcard.</param>
/// <param name="Channel">Target release-channel wildcard.</param>
/// <param name="Environment">Target environment-mode wildcard.</param>
/// <param name="SourceId">Target source wildcard.</param>
/// <param name="MinAppVersion">Minimum normalized app version (inclusive).</param>
/// <param name="RolloutPermille">Sticky-bucket rollout size 0..10000; requires <see cref="FlagEvaluationContext.Subject"/>.</param>
/// <param name="RequiredCapabilities">Client must support ALL listed capabilities.</param>
/// <param name="TargetValue">Value returned when this rule matches; <see langword="null"/> defaults to <see cref="PlainBool.True"/>.</param>
public sealed record FlagTargetingRule(
    FlagRuleId RuleId,
    FeatureFlagKey FlagKey,
    NonNegativeInt Priority,
    PlainBool Enabled,
    FeatureSurface? Surface = null,
    ReleaseChannel? Channel = null,
    EnvironmentMode? Environment = null,
    SourceId? SourceId = null,
    PlainString? MinAppVersion = null,
    NonNegativeInt? RolloutPermille = null,
    IReadOnlyList<CapabilityId>? RequiredCapabilities = null,
    PlainBool? TargetValue = null);

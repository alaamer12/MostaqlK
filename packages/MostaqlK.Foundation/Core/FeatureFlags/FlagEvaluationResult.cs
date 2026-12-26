using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>Which step of the evaluation chain produced the effective value.</summary>
public enum FlagDecisionOrigin
{
    /// <summary>An ancestor flag evaluated OFF — restrictive ceiling applied.</summary>
    AncestorCeiling = 0,

    /// <summary>A live <c>IAuthorityBus</c> override decided the value.</summary>
    Override = 1,

    /// <summary>A <c>MOSTAQLK_FF_*</c> environment variable decided the value.</summary>
    Environment = 2,

    /// <summary>An <see cref="IFeatureFlagSource"/> snapshot supplied an explicit value.</summary>
    Source = 3,

    /// <summary>A matching <see cref="FlagTargetingRule"/> decided the value.</summary>
    TargetingRule = 4,

    /// <summary>No input matched; the definition's safe default was used.</summary>
    SafeDefault = 5,

    /// <summary>The key is not registered; evaluation failed closed.</summary>
    Unregistered = 6,
}

/// <summary>Outcome of one flag evaluation: the value plus its provenance.</summary>
/// <param name="Value">Effective boolean.</param>
/// <param name="Origin">Pipeline step that produced <paramref name="Value"/>.</param>
/// <param name="MatchedRuleId">Targeting rule that matched, when <see cref="FlagDecisionOrigin.TargetingRule"/>.</param>
public readonly record struct FlagEvaluationResult(
    PlainBool Value,
    FlagDecisionOrigin Origin,
    FlagRuleId? MatchedRuleId = null)
{
    /// <summary>True when the flag evaluated enabled.</summary>
    public PlainBool IsEnabled => Value;
}

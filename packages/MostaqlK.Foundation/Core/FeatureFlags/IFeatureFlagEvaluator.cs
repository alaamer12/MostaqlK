using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Evaluates feature flags for a specific application surface.
/// </summary>
public interface IFeatureFlagEvaluator
{
    /// <summary>Host application surface evaluated by this instance.</summary>
    public FeatureSurface Surface { get; }

    /// <summary>Evaluates whether <paramref name="flagKey"/> is enabled for <see cref="Surface"/>.</summary>
    public PlainBool IsEnabled(FeatureFlagKey flagKey);

    /// <summary>
    /// Evaluates <paramref name="flagKey"/> with full provenance
    /// (<see cref="FlagEvaluationResult.Origin"/>/<see cref="FlagEvaluationResult.MatchedRuleId"/>)
    /// for the Access Vessel's Tier-10 soul and audit surfaces.
    /// </summary>
    public FlagEvaluationResult Evaluate(FeatureFlagKey flagKey);
}

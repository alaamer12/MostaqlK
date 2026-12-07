namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Evaluates feature flags for a specific application surface.
/// </summary>
public interface IFeatureFlagEvaluator
{
    public FeatureSurface Surface { get; }

    public bool IsEnabled(string flagKey);
}

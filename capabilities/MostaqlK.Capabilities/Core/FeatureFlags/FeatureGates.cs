using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Domain facade over <see cref="IFeatureFlagEvaluator"/> so application surfaces query
/// business-level feature gates rather than raw flag constants. Cross-surface
/// product decisions live here; host-only decisions use the owning app's facade
/// (<c>IMobileFeatureFacade</c>, <c>IPlatformApiFeatureFacade</c>,
/// <c>ITelegramFeatureFacade</c>).
/// </summary>
public sealed class FeatureGates
{
    private readonly IFeatureFlagEvaluator _evaluator;

    /// <summary>
    /// Initializes a <see cref="FeatureGates"/> facade backed by <paramref name="evaluator"/>.
    /// </summary>
    public FeatureGates(IFeatureFlagEvaluator evaluator)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        _evaluator = evaluator;
    }

    /// <summary>Host application surface evaluated by the underlying flag evaluator.</summary>
    public FeatureSurface Surface => _evaluator.Surface;

    /// <summary>Indicates whether profile and personalization features are enabled.</summary>
    public PlainBool CanUsePersonalization => _evaluator.IsEnabled(MostaqlKFlags.OpsPersonalizationModule);

    /// <summary>Indicates whether bid history and competitor analysis features are enabled.</summary>
    public PlainBool CanUseBidHistory => _evaluator.IsEnabled(MostaqlKFlags.OpsAnalyticsBidHistory);

    /// <summary>Indicates whether passive parity/drift metrics emission is enabled.</summary>
    public PlainBool CanEmitParityMetrics => _evaluator.IsEnabled(MostaqlKFlags.OpsDiagnosticsParityMetrics);

    /// <summary>Evaluates an arbitrary <paramref name="key"/> against the underlying evaluator.</summary>
    public PlainBool IsEnabled(FeatureFlagKey key)
    {
        if (key == default)
        {
            throw new ArgumentException("FeatureFlagKey must be initialized.", nameof(key));
        }

        return _evaluator.IsEnabled(key);
    }
}

using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Cross-surface read facade over the sources-module and per-source release
/// flags. UI and pipelines ask business questions (<c>IsSourceEnabled</c>) and
/// never see flag keys or the evaluator (FacadeBoundaryGate G10).
/// </summary>
public interface ISourcesFeatureFacade
{
    /// <summary>Master switch for the whole monitored-sources surface.</summary>
    public PlainBool IsSourcesModuleEnabled { get; }

    /// <summary>Whether <paramref name="source"/> rollout is enabled (release flag under the module ceiling).</summary>
    public PlainBool IsSourceEnabled(SourceId source);
}

/// <summary><see cref="ISourcesFeatureFacade"/> backed by <see cref="IFeatureFlagEvaluator"/>.</summary>
public sealed class SourcesFeatureFacade : ISourcesFeatureFacade
{
    private readonly IFeatureFlagEvaluator _evaluator;

    /// <summary>Initializes the facade over <paramref name="evaluator"/>.</summary>
    public SourcesFeatureFacade(IFeatureFlagEvaluator evaluator)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        _evaluator = evaluator;
    }

    /// <inheritdoc />
    public PlainBool IsSourcesModuleEnabled =>
        _evaluator.IsEnabled(MostaqlKFlags.OpsSourcesModule);

    /// <inheritdoc />
    public PlainBool IsSourceEnabled(SourceId source)
    {
        if (source == default || !IsSourcesModuleEnabled.Value)
        {
            return PlainBool.False;
        }

        var key = FeatureFlagKey.From(PlainString.From(
            $"rel.sources.{source.AsPlain().Value}.enabled"));
        return _evaluator.IsEnabled(key);
    }
}

/// <summary>
/// Cross-surface read facade over the personalization-module flag.
/// </summary>
public interface IPersonalizationFeatureFacade
{
    /// <summary>Whether profile/personalization features are enabled.</summary>
    public PlainBool CanUsePersonalization { get; }
}

/// <summary><see cref="IPersonalizationFeatureFacade"/> backed by <see cref="IFeatureFlagEvaluator"/>.</summary>
public sealed class PersonalizationFeatureFacade : IPersonalizationFeatureFacade
{
    private readonly IFeatureFlagEvaluator _evaluator;

    /// <summary>Initializes the facade over <paramref name="evaluator"/>.</summary>
    public PersonalizationFeatureFacade(IFeatureFlagEvaluator evaluator)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        _evaluator = evaluator;
    }

    /// <inheritdoc />
    public PlainBool CanUsePersonalization =>
        _evaluator.IsEnabled(MostaqlKFlags.OpsPersonalizationModule);
}

/// <summary>
/// Cross-surface read facade over the analytics flags (bid history, parity metrics).
/// </summary>
public interface IAnalyticsFeatureFacade
{
    /// <summary>Whether bid history / competitor analysis is enabled.</summary>
    public PlainBool CanUseBidHistory { get; }

    /// <summary>Whether passive parity/drift metrics emission is enabled.</summary>
    public PlainBool CanEmitParityMetrics { get; }
}

/// <summary><see cref="IAnalyticsFeatureFacade"/> backed by <see cref="IFeatureFlagEvaluator"/>.</summary>
public sealed class AnalyticsFeatureFacade : IAnalyticsFeatureFacade
{
    private readonly IFeatureFlagEvaluator _evaluator;

    /// <summary>Initializes the facade over <paramref name="evaluator"/>.</summary>
    public AnalyticsFeatureFacade(IFeatureFlagEvaluator evaluator)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        _evaluator = evaluator;
    }

    /// <inheritdoc />
    public PlainBool CanUseBidHistory =>
        _evaluator.IsEnabled(MostaqlKFlags.OpsAnalyticsBidHistory);

    /// <inheritdoc />
    public PlainBool CanEmitParityMetrics =>
        _evaluator.IsEnabled(MostaqlKFlags.OpsDiagnosticsParityMetrics);
}

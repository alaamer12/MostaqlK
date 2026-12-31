using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Cross-surface read facade over the flow-control and Mobile CloudPush feature flags.
/// Coordinators, barriers, and UI query domain questions and never see raw flag keys
/// or <see cref="IFeatureFlagEvaluator"/> (FacadeBoundaryGate G10).
/// </summary>
public interface IFlowControlFeatureFacade
{
    /// <summary>Whether Loop A adaptive rate/concurrency governance (<c>DualLoopGradient2AimdGovernor</c>) is active.</summary>
    public PlainBool IsAdaptiveGovernorEnabled { get; }

    /// <summary>Whether Stage-4 <c>SqliteWriteBarrier</c> micro-batch coalescing is active (OFF keeps single-writer <c>BEGIN IMMEDIATE</c>).</summary>
    public PlainBool IsWriteCoalescingEnabled { get; }

    /// <summary>Whether Mobile <c>CloudPush</c> 24/7 delivery mode is enabled for selection and runtime coordination.</summary>
    public PlainBool CanUseCloudPushMode { get; }
}

/// <summary><see cref="IFlowControlFeatureFacade"/> backed by <see cref="IFeatureFlagEvaluator"/>.</summary>
public sealed class FlowControlFeatureFacade : IFlowControlFeatureFacade
{
    private readonly IFeatureFlagEvaluator _evaluator;

    /// <summary>Initializes the facade over <paramref name="evaluator"/>.</summary>
    public FlowControlFeatureFacade(IFeatureFlagEvaluator evaluator)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        _evaluator = evaluator;
    }

    /// <inheritdoc />
    public PlainBool IsAdaptiveGovernorEnabled =>
        _evaluator.IsEnabled(MostaqlKFlags.OpsFlowAdaptiveGovernor);

    /// <inheritdoc />
    public PlainBool IsWriteCoalescingEnabled =>
        _evaluator.IsEnabled(MostaqlKFlags.OpsFlowWriteCoalescing);

    /// <inheritdoc />
    public PlainBool CanUseCloudPushMode =>
        _evaluator.IsEnabled(MostaqlKFlags.RelMobileCloudPushMode);
}

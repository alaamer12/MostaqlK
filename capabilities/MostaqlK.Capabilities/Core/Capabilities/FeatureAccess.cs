using MostaqlK.Core.Access;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Capabilities;

/// <summary>
/// Combined structural (<c>/fc</c>) and runtime flag (<c>/ff</c>) availability status for a capability.
/// </summary>
public enum FeatureAvailabilityStatus
{
    /// <summary>All selected sources support the capability and any associated feature flag is enabled.</summary>
    Available,

    /// <summary>Some selected sources support the capability while others do not, and any associated flag is enabled.</summary>
    Partial,

    /// <summary>No selected source supports the capability (or no sources are selected).</summary>
    UnavailableBySource,

    /// <summary>The capability is turned off by an operational <c>/ff</c> feature flag.</summary>
    DisabledByFlag,
}

/// <summary>
/// Unified capability availability verdict combining source capability coverage and feature-flag state.
/// </summary>
/// <param name="CapabilityId">Evaluated capability identifier.</param>
/// <param name="Status">Effective availability status.</param>
/// <param name="GateFlag">Optional <see cref="FeatureFlagKey"/> guarding the capability, if supplied.</param>
/// <param name="Reason">Optional user-facing explanation when coverage is partial, unsupported, or flag-disabled.</param>
public sealed record FeatureAvailability(
    CapabilityId CapabilityId,
    FeatureAvailabilityStatus Status,
    FeatureFlagKey? GateFlag,
    NonEmptyString? Reason)
{
    /// <summary>
    /// Returns <see cref="PlainBool.True"/> when <see cref="Status"/> is
    /// <see cref="FeatureAvailabilityStatus.Available"/> or <see cref="FeatureAvailabilityStatus.Partial"/>.
    /// </summary>
    public PlainBool IsUsable =>
        PlainBool.From(Status is FeatureAvailabilityStatus.Available or FeatureAvailabilityStatus.Partial);

    /// <summary>
    /// Exhaustively dispatches on <see cref="Status"/> to produce a <typeparamref name="TResult"/>.
    /// </summary>
    public TResult Match<TResult>(
        Func<TResult> available,
        Func<NonEmptyString?, TResult> partial,
        Func<NonEmptyString?, TResult> unavailableBySource,
        Func<FeatureFlagKey?, TResult> disabledByFlag)
    {
        ArgumentNullException.ThrowIfNull(available);
        ArgumentNullException.ThrowIfNull(partial);
        ArgumentNullException.ThrowIfNull(unavailableBySource);
        ArgumentNullException.ThrowIfNull(disabledByFlag);

        return Status switch
        {
            FeatureAvailabilityStatus.Available => available(),
            FeatureAvailabilityStatus.Partial => partial(Reason),
            FeatureAvailabilityStatus.UnavailableBySource => unavailableBySource(Reason),
            FeatureAvailabilityStatus.DisabledByFlag => disabledByFlag(GateFlag),
            _ => throw new ArgumentOutOfRangeException(nameof(Status), Status, "Unknown feature availability status."),
        };
    }
}

/// <summary>
/// Shorthand entry point composing structural <c>/fc</c> capability evaluation with optional
/// <c>/ff</c> runtime flag gating at a single chokepoint.
/// </summary>
public static class FeatureAccess
{
    private static readonly NonEmptyString NoSourcesSelectedReason =
        NonEmptyString.From(PlainString.From("No sources are selected to evaluate this capability."));

    /// <summary>
    /// Evaluates <paramref name="capabilityId"/> across <paramref name="selectedSources"/>,
    /// applying optional <paramref name="gateFlag"/> gating through <paramref name="featureFlags"/>.
    /// </summary>
    public static FeatureAvailability Check(
        IReadOnlyList<ISourceDescriptor> selectedSources,
        IReadOnlyList<ISourceDescriptor> allSources,
        CapabilityId capabilityId,
        FeatureFlagKey? gateFlag = null,
        IFeatureFlagEvaluator? featureFlags = null)
    {
        ArgumentNullException.ThrowIfNull(selectedSources);
        ArgumentNullException.ThrowIfNull(allSources);

        if (capabilityId == default)
        {
            throw new ArgumentException("CapabilityId must be initialized.", nameof(capabilityId));
        }

        if (gateFlag is { } rawFlag && rawFlag == default)
        {
            throw new ArgumentException("FeatureFlagKey must be initialized.", nameof(gateFlag));
        }

        // Effective gate: explicit flag wins, else the registered CapabilityFlagBindings entry.
        // Gating applies only when an evaluator is supplied; flag OFF yields DisabledByFlag.
        FeatureFlagKey? effectiveFlag = CapabilityFlagBindings.ResolveGateFlag(capabilityId, gateFlag);
        PlainBool flagDisabled = featureFlags is not null
            && effectiveFlag is { } effective && effective != default
            && !featureFlags.IsEnabled(effective).Value
            ? PlainBool.True
            : PlainBool.False;

        CapabilityEvaluation evaluation = CapabilityEvaluator.EvaluateEffective(
            selectedSources,
            capabilityId,
            allSources,
            featureFlags,
            gateFlag);

        if (flagDisabled.Value)
        {
            return new FeatureAvailability(
                capabilityId,
                FeatureAvailabilityStatus.DisabledByFlag,
                effectiveFlag,
                NonEmptyString.From(PlainString.From($"Disabled by feature flag '{effectiveFlag}'.")));
        }

        return MapEvaluation(capabilityId, evaluation, effectiveFlag);
    }

    /// <summary>
    /// Convenience overload evaluating <paramref name="capabilityId"/> for a single <paramref name="source"/>,
    /// applying optional <paramref name="gateFlag"/> gating through <paramref name="featureFlags"/>.
    /// </summary>
    public static FeatureAvailability Check(
        ISourceDescriptor source,
        CapabilityId capabilityId,
        FeatureFlagKey? gateFlag = null,
        IFeatureFlagEvaluator? featureFlags = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Check([source], [source], capabilityId, gateFlag, featureFlags);
    }

    /// <summary>
    /// Evaluates a feature through the full access vessel (ADR-0021): the fixed-tier
    /// soul ladder decides <see cref="AccessVerdict"/> — Hidden, Forbidden,
    /// UnsupportedOnHost, UnavailableBySource, RequiresUpgrade, QuotaExceeded,
    /// Allowed, or Degraded — with the audit trail attached. This is the
    /// verdict-returning path for gated user-facing features; <see cref="Check"/>
    /// remains the legacy structural+flag shorthand for non-vessel callers.
    /// </summary>
    /// <param name="pipeline">Configured access pipeline (souls in tier order).</param>
    /// <param name="context">Immutable evaluation input — feature, surface, channel, environment, source scope, snapshots.</param>
    public static AccessVerdict Evaluate(AccessPipeline pipeline, AccessContext context)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        return pipeline.Evaluate(context);
    }

    private static FeatureAvailability MapEvaluation(
        CapabilityId capabilityId,
        CapabilityEvaluation evaluation,
        FeatureFlagKey? gateFlag) =>
        evaluation.CoverageMode switch
        {
            CapabilityCoverageMode.Full => new FeatureAvailability(
                capabilityId,
                FeatureAvailabilityStatus.Available,
                gateFlag,
                Reason: null),
            CapabilityCoverageMode.Partial => new FeatureAvailability(
                capabilityId,
                FeatureAvailabilityStatus.Partial,
                gateFlag,
                BuildUnsupportedReason(evaluation.UnsupportedSources)),
            CapabilityCoverageMode.Unavailable => new FeatureAvailability(
                capabilityId,
                FeatureAvailabilityStatus.UnavailableBySource,
                gateFlag,
                BuildUnsupportedReason(evaluation.UnsupportedSources)),
            _ => throw new ArgumentOutOfRangeException(
                nameof(evaluation),
                evaluation.CoverageMode,
                "Unknown capability coverage mode."),
        };

    private static NonEmptyString BuildUnsupportedReason(
        IReadOnlyList<UnsupportedCapabilitySource> unsupportedSources)
    {
        if (unsupportedSources.Count == 0)
        {
            return NoSourcesSelectedReason;
        }

        if (unsupportedSources.Count == 1)
        {
            return unsupportedSources[0].Reason;
        }

        string combined = string.Join(
            "; ",
            unsupportedSources.Select(static unsupported => $"{unsupported.Source.DisplayNameLatin}: {unsupported.Reason}"));
        return NonEmptyString.From(PlainString.From(combined));
    }
}

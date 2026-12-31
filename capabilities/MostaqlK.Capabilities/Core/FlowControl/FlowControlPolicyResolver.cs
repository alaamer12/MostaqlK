using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FlowControl;

/// <summary>
/// Immutable intersection result produced by <see cref="FlowControlPolicyResolver"/>
/// combining a <see cref="SurfaceFlowEnvelope"/>, a <see cref="SourceTrafficProfile"/>,
/// and operator/resolver bounds for a single tributary.
/// </summary>
public sealed record ResolvedTributaryPolicy(
    SourceId Source,
    FeatureSurface Surface,
    MobileSyncMode? MobileSyncMode,
    NonNegativeDouble EffectiveBaseWorkRpm,
    NonNegativeDouble EffectiveMaxWorkRpm,
    NonNegativeDouble MinWorkRpmFloor,
    NonNegativeInt DiscoveryReserveRpm,
    ConcurrencyPermitCount EffectiveDefaultConcurrency,
    ConcurrencyPermitCount EffectiveMaxConcurrency,
    SpacingMilliseconds MinWireSpacingMs,
    PositiveInt BurstAllowance,
    TributaryWeight Weight,
    NonNegativeInt RetryBudgetPercent,
    FlowCreditCount ExclusiveCredits,
    FlowCreditCount FloatingCreditsPool,
    PositiveInt MaxSinkBatchSize,
    SpacingMilliseconds SinkFlushWindowMs,
    PlainBool IsScrapingAllowed);

/// <summary>
/// Pure composer intersecting <see cref="SurfaceFlowEnvelope"/> + <see cref="SourceTrafficProfile"/>
/// + requested RPM/concurrency into a <see cref="ResolvedTributaryPolicy"/>.
/// Zero I/O, zero ambient clocks, zero marketplace literals.
/// </summary>
public static class FlowControlPolicyResolver
{
    private const double NonZeroWorkFloorWhenMultiRpm = 0.5;

    /// <summary>
    /// Resolves a tributary policy directly from an <see cref="ISourceDescriptor"/> and active <paramref name="envelope"/>.
    /// </summary>
    public static ResolvedTributaryPolicy Resolve(
        SurfaceFlowEnvelope envelope,
        ISourceDescriptor descriptor,
        RateLimitRpm? requestedRpm = null,
        ConcurrencyPermitCount? requestedConcurrency = null,
        RateLimitRpm? surfaceMaxRpm = null)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(descriptor);

        return Resolve(
            descriptor.Id,
            envelope,
            descriptor.TrafficProfile,
            descriptor.DefaultRequestsPerMinute,
            descriptor.MaxRequestsPerMinute,
            requestedRpm,
            requestedConcurrency,
            surfaceMaxRpm);
    }

    /// <summary>
    /// Resolves a tributary policy from explicit profile and RPM bounds (pure, test-friendly overload).
    /// </summary>
    public static ResolvedTributaryPolicy Resolve(
        SourceId source,
        SurfaceFlowEnvelope envelope,
        SourceTrafficProfile profile,
        RateLimitRpm sourceDefaultRpm,
        RateLimitRpm sourceMaxRpm,
        RateLimitRpm? requestedRpm = null,
        ConcurrencyPermitCount? requestedConcurrency = null,
        RateLimitRpm? surfaceMaxRpm = null)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(profile);

        var spacing = envelope.Surface == FeatureSurface.AdminWeb
            ? profile.MinWireSpacingAdminMs
            : profile.MinWireSpacingClientMs;

        if (!envelope.IsScrapingAllowed.Value)
        {
            var singlePermit = ConcurrencyPermitCount.From(PlainInt.From(1));
            return new ResolvedTributaryPolicy(
                Source: source,
                Surface: envelope.Surface,
                MobileSyncMode: envelope.SyncMode,
                EffectiveBaseWorkRpm: NonNegativeDouble.Zero,
                EffectiveMaxWorkRpm: NonNegativeDouble.Zero,
                MinWorkRpmFloor: NonNegativeDouble.Zero,
                DiscoveryReserveRpm: NonNegativeInt.Zero,
                EffectiveDefaultConcurrency: singlePermit,
                EffectiveMaxConcurrency: singlePermit,
                MinWireSpacingMs: spacing,
                BurstAllowance: profile.BurstAllowance,
                Weight: profile.InitialWeight,
                RetryBudgetPercent: profile.RetryBudgetPercent,
                ExclusiveCredits: envelope.ExclusiveCreditsPerSource,
                FloatingCreditsPool: envelope.FloatingCredits,
                MaxSinkBatchSize: envelope.MaxSinkBatchSize,
                SinkFlushWindowMs: envelope.SinkFlushWindowMs,
                IsScrapingAllowed: PlainBool.False);
        }

        var sourceCeiling = sourceMaxRpm.Primitive.Value;
        var hostCeiling = surfaceMaxRpm?.Primitive.Value ?? int.MaxValue;
        var totalMaxRpm = Math.Max(1, Math.Min(sourceCeiling, hostCeiling));
        var requestedTotalRpm = Math.Clamp(
            (requestedRpm ?? sourceDefaultRpm).Primitive.Value,
            1,
            totalMaxRpm);

        var discoveryReserve = Math.Min(
            profile.DiscoveryReserveRpm.Value,
            Math.Max(0, totalMaxRpm - 1));

        var rawFloor = profile.MinWorkRpmFloor.Value;
        var minWorkFloor = totalMaxRpm >= 2
            ? Math.Min(totalMaxRpm, Math.Max(NonZeroWorkFloorWhenMultiRpm, rawFloor))
            : Math.Min(rawFloor, totalMaxRpm);

        var maxWorkRpm = Math.Min(totalMaxRpm, Math.Max(minWorkFloor, totalMaxRpm - discoveryReserve));
        var baseWorkRpm = Math.Clamp(
            Math.Max(minWorkFloor, requestedTotalRpm - discoveryReserve),
            minWorkFloor,
            maxWorkRpm);

        var surfaceConcurrencyCap = Math.Min(
            envelope.MaxGlobalInFlightIoCeiling.Primitive.Value,
            envelope.MaxScrapingConcurrency.Value);
        var maxConcurrency = Math.Clamp(
            Math.Min(profile.MaxConcurrency.Primitive.Value, surfaceConcurrencyCap),
            1,
            Math.Max(1, surfaceConcurrencyCap));
        var defaultConcurrency = Math.Clamp(
            Math.Min((requestedConcurrency ?? profile.DefaultConcurrency).Primitive.Value, maxConcurrency),
            1,
            maxConcurrency);

        return new ResolvedTributaryPolicy(
            Source: source,
            Surface: envelope.Surface,
            MobileSyncMode: envelope.SyncMode,
            EffectiveBaseWorkRpm: NonNegativeDouble.From(PlainDouble.From(baseWorkRpm)),
            EffectiveMaxWorkRpm: NonNegativeDouble.From(PlainDouble.From(maxWorkRpm)),
            MinWorkRpmFloor: NonNegativeDouble.From(PlainDouble.From(minWorkFloor)),
            DiscoveryReserveRpm: NonNegativeInt.From(PlainInt.From(discoveryReserve)),
            EffectiveDefaultConcurrency: ConcurrencyPermitCount.From(PlainInt.From(defaultConcurrency)),
            EffectiveMaxConcurrency: ConcurrencyPermitCount.From(PlainInt.From(maxConcurrency)),
            MinWireSpacingMs: spacing,
            BurstAllowance: profile.BurstAllowance,
            Weight: profile.InitialWeight,
            RetryBudgetPercent: profile.RetryBudgetPercent,
            ExclusiveCredits: envelope.ExclusiveCreditsPerSource,
            FloatingCreditsPool: envelope.FloatingCredits,
            MaxSinkBatchSize: envelope.MaxSinkBatchSize,
            SinkFlushWindowMs: envelope.SinkFlushWindowMs,
            IsScrapingAllowed: PlainBool.True);
    }

    /// <summary>
    /// Validates that <paramref name="requestedTier"/> is allowed by <paramref name="envelope"/>,
    /// returning <c>FLW-007</c> when disallowed.
    /// </summary>
    public static Result<TransportTier> EnsureTransportAllowed(
        SurfaceFlowEnvelope envelope,
        TransportTier requestedTier)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        return envelope.AllowsTransportTier(requestedTier).Value
            ? Result<TransportTier>.Ok(requestedTier)
            : Result<TransportTier>.Err(FlowControlErrors.TransportDisallowed(requestedTier, envelope.Id.Primitive.AsNonEmpty()));
    }
}

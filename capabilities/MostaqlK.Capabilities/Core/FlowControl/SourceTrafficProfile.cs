using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FlowControl;

/// <summary>
/// Declarative per-source traffic-shaping profile consumed by <see cref="FlowControlPolicyResolver"/>
/// (ADR-0024 v2.1 §2.4). Pure data — zero I/O, zero ambient clocks, zero marketplace literals.
/// </summary>
public sealed record SourceTrafficProfile
{
    private const int MaxRetryBudgetPercent = 100;

    /// <summary>Creates a validated <see cref="SourceTrafficProfile"/>.</summary>
    public SourceTrafficProfile(
        ConcurrencyPermitCount defaultConcurrency,
        ConcurrencyPermitCount maxConcurrency,
        SpacingMilliseconds minWireSpacingAdminMs,
        SpacingMilliseconds minWireSpacingClientMs,
        PositiveInt burstAllowance,
        NonNegativeInt discoveryReserveRpm,
        NonNegativeDouble minWorkRpmFloor,
        TributaryWeight initialWeight,
        NonNegativeInt retryBudgetPercent)
    {
        if (defaultConcurrency.Primitive.Value > maxConcurrency.Primitive.Value)
        {
            throw FlowControlErrors.InvalidBound(NonEmptyString.From(PlainString.From(nameof(defaultConcurrency))), PlainString.From(defaultConcurrency.ToString()));
        }

        if (retryBudgetPercent.Value > MaxRetryBudgetPercent)
        {
            throw FlowControlErrors.InvalidBound(NonEmptyString.From(PlainString.From(nameof(retryBudgetPercent))), PlainString.From(retryBudgetPercent.ToString()));
        }

        DefaultConcurrency = defaultConcurrency;
        MaxConcurrency = maxConcurrency;
        MinWireSpacingAdminMs = minWireSpacingAdminMs;
        MinWireSpacingClientMs = minWireSpacingClientMs;
        BurstAllowance = burstAllowance;
        DiscoveryReserveRpm = discoveryReserveRpm;
        MinWorkRpmFloor = minWorkRpmFloor;
        InitialWeight = initialWeight;
        RetryBudgetPercent = retryBudgetPercent;
    }

    /// <summary>Initial concurrent in-flight fetch cap before adaptive scaling.</summary>
    public ConcurrencyPermitCount DefaultConcurrency { get; init; }

    /// <summary>Hard per-source concurrency ceiling regardless of host headroom.</summary>
    public ConcurrencyPermitCount MaxConcurrency { get; init; }

    /// <summary>Minimum inter-request wire spacing on server hosts (ms).</summary>
    public SpacingMilliseconds MinWireSpacingAdminMs { get; init; }

    /// <summary>Minimum inter-request wire spacing on interactive client hosts (ms).</summary>
    public SpacingMilliseconds MinWireSpacingClientMs { get; init; }

    /// <summary>Short-term GCRA burst allowance (tokens).</summary>
    public PositiveInt BurstAllowance { get; init; }

    /// <summary>Requests per minute reserved for P1 discovery so work never starves discovery.</summary>
    public NonNegativeInt DiscoveryReserveRpm { get; init; }

    /// <summary>Minimum work RPM retained after rate-limit backoff (prevents zeroing out work budget).</summary>
    public NonNegativeDouble MinWorkRpmFloor { get; init; }

    /// <summary>Initial HTB / Fair-Scheduler weight for sharing floating credits.</summary>
    public TributaryWeight InitialWeight { get; init; }

    /// <summary>Maximum percentage (<c>0..100</c>) of recent requests allowed to be retries.</summary>
    public NonNegativeInt RetryBudgetPercent { get; init; }

    /// <summary>
    /// Conservative baseline used when a source module does not override <c>ISourceDescriptor.TrafficProfile</c>
    /// (concurrency 1..2, wire spacing 2000ms, burst 1, discovery reserve 1, floor 0.5 RPM, weight 1, retry budget 10%).
    /// </summary>
    public static SourceTrafficProfile ConservativeDefault { get; } = new(
        defaultConcurrency: ConcurrencyPermitCount.From(PlainInt.From(1)),
        maxConcurrency: ConcurrencyPermitCount.From(PlainInt.From(2)),
        minWireSpacingAdminMs: SpacingMilliseconds.From(PlainInt.From(2000)),
        minWireSpacingClientMs: SpacingMilliseconds.From(PlainInt.From(2000)),
        burstAllowance: PositiveInt.From(PlainInt.From(1)),
        discoveryReserveRpm: NonNegativeInt.From(PlainInt.From(1)),
        minWorkRpmFloor: NonNegativeDouble.From(PlainDouble.From(0.5)),
        initialWeight: TributaryWeight.Default,
        retryBudgetPercent: NonNegativeInt.From(PlainInt.From(10)));
}

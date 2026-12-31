using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FlowControl;

/// <summary>
/// Input state supplied to an <see cref="IFlowGovernorPlugin"/> evaluation tick.
/// </summary>
public sealed record GovernorInput(
    UtcInstant NowUtc,
    NonNegativeDouble BaseWorkRpm,
    NonNegativeDouble MaxWorkRpm,
    NonNegativeDouble MinWorkRpmFloor,
    ConcurrencyPermitCount DefaultConcurrency,
    ConcurrencyPermitCount MaxConcurrency,
    NonNegativeDouble CurrentWorkRpm,
    ConcurrencyPermitCount CurrentConcurrency,
    NonNegativeDouble ShortRttEwmaMs,
    NonNegativeDouble LongRttEwmaMs,
    NonNegativeInt ConsecutiveSlowWindows,
    UtcInstant? LastCleanWindowStartUtc,
    UtcInstant? BackoffUntilUtc,
    ResourcePressureLevel Pressure);

/// <summary>
/// Output decision produced by an <see cref="IFlowGovernorPlugin"/>.
/// </summary>
public sealed record AdaptiveDecisionSnapshot(
    NonNegativeDouble EffectiveWorkRpm,
    ConcurrencyPermitCount EffectiveConcurrency,
    NonNegativeDouble RttGradient,
    FlowReasonCode Reason,
    UtcInstant? BackoffUntilUtc);

/// <summary>
/// OCP plugin contract governing Loop A adaptive rate/concurrency decisions.
/// Build-time registered; runtime selected via validated policy/flag data.
/// </summary>
public interface IFlowGovernorPlugin
{
    /// <summary>Stable plugin identifier.</summary>
    public NonEmptyString PluginId { get; }

    /// <summary>Computes the next effective work RPM and concurrency cap purely from <paramref name="input"/>.</summary>
    public AdaptiveDecisionSnapshot Evaluate(GovernorInput input);
}

/// <summary>
/// Default Loop A governor combining Netflix Gradient2 delay detection (<c>[0.85, 1.15]</c> deadband,
/// 2-window hysteresis, 5m clean recovery window) with loss-based AIMD and non-zero work floor protection.
/// </summary>
public sealed class DualLoopGradient2AimdGovernor : IFlowGovernorPlugin
{
    /// <summary>Lower bound of the anti-oscillation gradient deadband.</summary>
    public const double DeadbandLow = 0.85;

    /// <summary>Upper bound of the anti-oscillation gradient deadband.</summary>
    public const double DeadbandHigh = 1.15;

    /// <summary>Minimum consecutive slow windows before shrinking concurrency/RPM.</summary>
    public const int HysteresisWindowThreshold = 2;

    /// <summary>Minimum clean interval required before additive increase.</summary>
    public static readonly TimeSpan CleanRecoveryWindow = TimeSpan.FromMinutes(5);

    /// <inheritdoc />
    public NonEmptyString PluginId { get; } = NonEmptyString.From(PlainString.From("dual_loop_gradient2_aimd"));

    /// <inheritdoc />
    public AdaptiveDecisionSnapshot Evaluate(GovernorInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input.Pressure == ResourcePressureLevel.Hard)
        {
            return new AdaptiveDecisionSnapshot(
                input.CurrentWorkRpm,
                ConcurrencyPermitCount.From(PlainInt.From(1)),
                ComputeGradient(input.LongRttEwmaMs.Value, input.ShortRttEwmaMs.Value),
                FlowReasonCode.HardPressure,
                input.BackoffUntilUtc);
        }

        var gradient = ComputeGradient(input.LongRttEwmaMs.Value, input.ShortRttEwmaMs.Value);
        var rpm = input.CurrentWorkRpm.Value;
        var conc = input.CurrentConcurrency.Primitive.Value;
        var floor = input.MinWorkRpmFloor.Value;
        var maxRpm = Math.Max(floor, input.MaxWorkRpm.Value);
        var maxConc = Math.Max(1, input.MaxConcurrency.Primitive.Value);
        var reason = FlowReasonCode.Granted;

        if (input.BackoffUntilUtc is { } backoff && backoff.Value > input.NowUtc.Value)
        {
            return new AdaptiveDecisionSnapshot(
                NonNegativeDouble.From(PlainDouble.From(Math.Max(floor, rpm))),
                ConcurrencyPermitCount.From(PlainInt.From(1)),
                NonNegativeDouble.From(PlainDouble.From(gradient.Value)),
                FlowReasonCode.RetryAfter,
                backoff);
        }

        if (gradient.Value >= DeadbandLow && gradient.Value <= DeadbandHigh)
        {
            // Inside deadband: hold steady to eliminate micro-flapping.
            reason = input.Pressure == ResourcePressureLevel.Soft ? FlowReasonCode.SoftPressure : FlowReasonCode.Granted;
        }
        else if (gradient.Value < DeadbandLow && input.ConsecutiveSlowWindows.Value >= HysteresisWindowThreshold)
        {
            conc = Math.Max(1, (int)Math.Floor(conc * 0.8));
            rpm = Math.Max(floor, rpm * 0.9);
            reason = FlowReasonCode.GcraDeferred;
        }
        else if (gradient.Value >= DeadbandLow
            && input.LastCleanWindowStartUtc is { } cleanStart
            && (input.NowUtc.Value - cleanStart.Value) >= CleanRecoveryWindow)
        {
            conc = Math.Min(maxConc, conc + 1);
            rpm = Math.Min(maxRpm, rpm + Math.Max(0.5, rpm * 0.10));
            reason = FlowReasonCode.Granted;
        }

        if (input.Pressure == ResourcePressureLevel.Soft)
        {
            conc = Math.Max(1, (int)Math.Ceiling(conc * 0.5));
            reason = FlowReasonCode.SoftPressure;
        }

        return new AdaptiveDecisionSnapshot(
            NonNegativeDouble.From(PlainDouble.From(Math.Clamp(rpm, floor, maxRpm))),
            ConcurrencyPermitCount.From(PlainInt.From(Math.Clamp(conc, 1, maxConc))),
            gradient,
            reason,
            input.BackoffUntilUtc);
    }

    private static NonNegativeDouble ComputeGradient(double longEwmaMs, double shortEwmaMs)
    {
        if (longEwmaMs <= 0.0 || shortEwmaMs <= 0.0)
        {
            return NonNegativeDouble.From(PlainDouble.From(1.0));
        }

        return NonNegativeDouble.From(PlainDouble.From(Math.Clamp(longEwmaMs / Math.Max(shortEwmaMs, 1.0), 0.5, 2.0)));
    }
}

/// <summary>
/// Static clamped governor active when <c>ops.flow.adaptive_governor.enabled</c> is OFF.
/// Retains hard <c>Retry-After</c> backoff and Loop B pressure clamping while disabling dynamic AIMD drift.
/// </summary>
public sealed class StaticClampedGovernor : IFlowGovernorPlugin
{
    /// <inheritdoc />
    public NonEmptyString PluginId { get; } = NonEmptyString.From(PlainString.From("static_clamped"));

    /// <inheritdoc />
    public AdaptiveDecisionSnapshot Evaluate(GovernorInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var maxRpm = Math.Max(input.MinWorkRpmFloor.Value, input.MaxWorkRpm.Value);
        var rpm = Math.Clamp(input.BaseWorkRpm.Value, input.MinWorkRpmFloor.Value, maxRpm);
        var conc = input.Pressure switch
        {
            ResourcePressureLevel.Hard => 1,
            ResourcePressureLevel.Soft => Math.Max(1, (int)Math.Ceiling(input.DefaultConcurrency.Primitive.Value * 0.5)),
            _ => input.DefaultConcurrency.Primitive.Value,
        };
        var reason = input.BackoffUntilUtc is { } backoff && backoff.Value > input.NowUtc.Value
            ? FlowReasonCode.RetryAfter
            : input.Pressure == ResourcePressureLevel.Hard
                ? FlowReasonCode.HardPressure
                : input.Pressure == ResourcePressureLevel.Soft
                    ? FlowReasonCode.SoftPressure
                    : FlowReasonCode.Granted;

        return new AdaptiveDecisionSnapshot(
            NonNegativeDouble.From(PlainDouble.From(rpm)),
            ConcurrencyPermitCount.From(PlainInt.From(Math.Clamp(conc, 1, input.MaxConcurrency.Primitive.Value))),
            NonNegativeDouble.From(PlainDouble.From(1.0)),
            reason,
            input.BackoffUntilUtc);
    }
}

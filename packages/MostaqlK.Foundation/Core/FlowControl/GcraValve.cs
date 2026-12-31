using Dunet;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FlowControl;

/// <summary>
/// Closed union verdict returned by <see cref="GcraValve.TryAcquire"/> without sleeping inside any lock.
/// </summary>
[Union]
public partial record ValveVerdict
{
    /// <summary>Admission granted; next theoretical arrival time updated to <paramref name="NextAvailableAtUtc"/>.</summary>
    public partial record Granted(UtcInstant NextAvailableAtUtc);

    /// <summary>Admission deferred; caller must yield until <paramref name="RetryAtUtc"/>.</summary>
    public partial record Deferred(UtcInstant RetryAtUtc, FlowReasonCode Reason);
}

/// <summary>
/// Pure O(1) Generic Cell Rate Algorithm (GCRA) virtual-time pacing valve.
/// Zero ambient clocks (caller supplies <see cref="UtcInstant"/>), zero ambient randomness
/// (caller optionally injects a deterministic jitter delegate in <c>[0.0, 1.0]</c>), and zero blocking sleeps.
/// </summary>
public sealed class GcraValve
{
    private readonly Lock _gate = new();
    private readonly Func<PlainDouble, PlainDouble>? _jitterSource;
    private double _emissionIntervalMs;
    private double _minSpacingMs;
    private double _burstToleranceMs;
    private long _tatTicks;
    private long _externalFloorTicks;
    private bool _initialized;

    /// <summary>
    /// Creates a new <see cref="GcraValve"/>.
    /// </summary>
    /// <param name="permitsPerMinute">Target steady-state rate in permits per minute (0 pauses admission).</param>
    /// <param name="minSpacingMs">Minimum inter-request spacing floor in milliseconds.</param>
    /// <param name="burstAllowance">Burst permit tolerance (&gt;= 1).</param>
    /// <param name="jitterSource">Optional deterministic jitter function mapping a unit amplitude to <c>[-amp, +amp]</c>.</param>
    public GcraValve(
        NonNegativeDouble permitsPerMinute,
        SpacingMilliseconds minSpacingMs,
        PositiveInt burstAllowance,
        Func<PlainDouble, PlainDouble>? jitterSource = null)
    {
        _jitterSource = jitterSource;
        ApplyConfig(permitsPerMinute, minSpacingMs, burstAllowance);
    }

    /// <summary>Current effective rate in permits per minute.</summary>
    public NonNegativeDouble PermitsPerMinute
    {
        get
        {
            lock (_gate)
            {
                return _emissionIntervalMs <= 0.0
                    ? NonNegativeDouble.Zero
                    : NonNegativeDouble.From(PlainDouble.From(60_000.0 / _emissionIntervalMs));
            }
        }
    }

    /// <summary>Current minimum spacing floor in milliseconds.</summary>
    public SpacingMilliseconds MinSpacingMs
    {
        get
        {
            lock (_gate)
            {
                return SpacingMilliseconds.From(PlainInt.From((int)Math.Round(_minSpacingMs)));
            }
        }
    }

    /// <summary>
    /// Attempts to acquire <paramref name="cost"/> units at <paramref name="nowUtc"/> without blocking.
    /// </summary>
    public ValveVerdict TryAcquire(UtcInstant nowUtc, PositiveInt cost, PlainBool applyJitter = default)
    {
        lock (_gate)
        {
            var nowTicks = nowUtc.Value.UtcTicks;
            if (_externalFloorTicks > nowTicks)
            {
                return new ValveVerdict.Deferred(
                    UtcInstant.From(new DateTimeOffset(_externalFloorTicks, TimeSpan.Zero)),
                    FlowReasonCode.RetryAfter);
            }

            if (_emissionIntervalMs <= 0.0)
            {
                return new ValveVerdict.Deferred(
                    UtcInstant.From(nowUtc.Value.AddSeconds(60)),
                    FlowReasonCode.CreditsExhausted);
            }

            var effectiveIntervalMs = Math.Max(_emissionIntervalMs, _minSpacingMs);
            var incrementMs = cost.Value * effectiveIntervalMs;
            if (applyJitter.Value && _jitterSource is not null)
            {
                var delta = Math.Clamp(_jitterSource(PlainDouble.From(0.10)).Value, -0.10, 0.10);
                incrementMs = Math.Max(_minSpacingMs, incrementMs * (1.0 + delta));
            }

            var incrementTicks = (long)(incrementMs * TimeSpan.TicksPerMillisecond);
            var toleranceTicks = (long)(_burstToleranceMs * TimeSpan.TicksPerMillisecond);
            var baselineTicks = !_initialized || _tatTicks < nowTicks ? nowTicks : _tatTicks;
            var allowAtTicks = baselineTicks - toleranceTicks;

            if (allowAtTicks > nowTicks)
            {
                return new ValveVerdict.Deferred(
                    UtcInstant.From(new DateTimeOffset(Math.Max(allowAtTicks, nowTicks + TimeSpan.TicksPerMillisecond), TimeSpan.Zero)),
                    FlowReasonCode.GcraDeferred);
            }

            var candidateTatTicks = baselineTicks + incrementTicks;
            _tatTicks = candidateTatTicks;
            _initialized = true;
            var nextAvailableTicks = Math.Max(nowTicks, candidateTatTicks - toleranceTicks);
            return new ValveVerdict.Granted(UtcInstant.From(new DateTimeOffset(nextAvailableTicks, TimeSpan.Zero)));
        }
    }

    /// <summary>Peeks the earliest instant at which a single-unit acquire could succeed.</summary>
    public UtcInstant PeekNextReadyAtUtc(UtcInstant nowUtc)
    {
        lock (_gate)
        {
            var nowTicks = nowUtc.Value.UtcTicks;
            if (_externalFloorTicks > nowTicks)
            {
                return UtcInstant.From(new DateTimeOffset(_externalFloorTicks, TimeSpan.Zero));
            }

            if (_emissionIntervalMs <= 0.0)
            {
                return UtcInstant.From(nowUtc.Value.AddSeconds(60));
            }

            if (!_initialized)
            {
                return nowUtc;
            }

            var toleranceTicks = (long)(_burstToleranceMs * TimeSpan.TicksPerMillisecond);
            var baselineTicks = Math.Max(_tatTicks, nowTicks);
            var neededTicks = baselineTicks - toleranceTicks;
            return UtcInstant.From(new DateTimeOffset(Math.Max(neededTicks, nowTicks), TimeSpan.Zero));
        }
    }

    /// <summary>Reconfigures rate, spacing, and burst allowance without causing retroactive burst spikes.</summary>
    public void Reconfigure(
        NonNegativeDouble permitsPerMinute,
        SpacingMilliseconds minSpacingMs,
        PositiveInt burstAllowance,
        UtcInstant nowUtc)
    {
        lock (_gate)
        {
            var nowTicks = nowUtc.Value.UtcTicks;
            ApplyConfig(permitsPerMinute, minSpacingMs, burstAllowance);
            if (_initialized && _tatTicks < nowTicks)
            {
                _tatTicks = nowTicks;
            }
        }
    }

    /// <summary>Enforces an external hard backoff floor (e.g., HTTP <c>Retry-After</c>) overriding local GCRA math.</summary>
    public void EnforceExternalFloor(UtcInstant floorUtc)
    {
        lock (_gate)
        {
            var floorTicks = floorUtc.Value.UtcTicks;
            if (floorTicks > _externalFloorTicks)
            {
                _externalFloorTicks = floorTicks;
            }

            if (floorTicks > _tatTicks)
            {
                _tatTicks = floorTicks;
                _initialized = true;
            }
        }
    }

    private void ApplyConfig(
        NonNegativeDouble permitsPerMinute,
        SpacingMilliseconds minSpacingMs,
        PositiveInt burstAllowance)
    {
        _minSpacingMs = minSpacingMs.Primitive.Value;
        _emissionIntervalMs = permitsPerMinute.Value <= 0.0 ? 0.0 : 60_000.0 / permitsPerMinute.Value;
        var baseInterval = Math.Max(_emissionIntervalMs, _minSpacingMs);
        _burstToleranceMs = Math.Max(0.0, (burstAllowance.Value - 1) * baseInterval);
    }
}

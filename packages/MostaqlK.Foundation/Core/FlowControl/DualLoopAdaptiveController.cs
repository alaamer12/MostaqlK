using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FlowControl;

/// <summary>
/// Stateful per-tributary Loop A + Loop B adaptive controller delegating policy math to an
/// <see cref="IFlowGovernorPlugin"/> while maintaining EWMA RTTs, hysteresis counters,
/// clean recovery windows, and hard <c>Retry-After</c> floors using caller-supplied <see cref="UtcInstant"/>.
/// </summary>
public sealed class DualLoopAdaptiveController
{
    private const double AlphaShort = 0.25;
    private const double AlphaLong = 0.05;

    private readonly Lock _gate = new();
    private IFlowGovernorPlugin _governor;
    private NonNegativeDouble _baseWorkRpm;
    private NonNegativeDouble _maxWorkRpm;
    private NonNegativeDouble _minWorkRpmFloor;
    private ConcurrencyPermitCount _defaultConcurrency;
    private ConcurrencyPermitCount _maxConcurrency;
    private double _currentWorkRpm;
    private int _currentConcurrency;
    private double _shortRttEwmaMs;
    private double _longRttEwmaMs;
    private int _consecutiveSlowWindows;
    private UtcInstant? _lastCleanWindowStartUtc;
    private UtcInstant? _backoffUntilUtc;
    private UtcInstant? _lastEvaluationUtc;

    /// <summary>Creates a new <see cref="DualLoopAdaptiveController"/>.</summary>
    public DualLoopAdaptiveController(
        IFlowGovernorPlugin governor,
        NonNegativeDouble baseWorkRpm,
        NonNegativeDouble maxWorkRpm,
        NonNegativeDouble minWorkRpmFloor,
        ConcurrencyPermitCount defaultConcurrency,
        ConcurrencyPermitCount maxConcurrency)
    {
        _governor = governor ?? throw new ArgumentNullException(nameof(governor));
        _baseWorkRpm = baseWorkRpm;
        _maxWorkRpm = maxWorkRpm;
        _minWorkRpmFloor = minWorkRpmFloor;
        _defaultConcurrency = defaultConcurrency;
        _maxConcurrency = maxConcurrency;
        _currentWorkRpm = Math.Clamp(baseWorkRpm.Value, minWorkRpmFloor.Value, Math.Max(minWorkRpmFloor.Value, maxWorkRpm.Value));
        _currentConcurrency = Math.Clamp(defaultConcurrency.Primitive.Value, 1, maxConcurrency.Primitive.Value);
    }

    /// <summary>Swaps the active governor plugin at runtime (e.g., flag flip to <see cref="StaticClampedGovernor"/>).</summary>
    public void SetGovernor(IFlowGovernorPlugin governor)
    {
        ArgumentNullException.ThrowIfNull(governor);
        lock (_gate)
        {
            _governor = governor;
        }
    }

    /// <summary>Updates configured bounds cleanly without losing current backoff or EWMA history.</summary>
    public void Reconfigure(
        NonNegativeDouble baseWorkRpm,
        NonNegativeDouble maxWorkRpm,
        NonNegativeDouble minWorkRpmFloor,
        ConcurrencyPermitCount defaultConcurrency,
        ConcurrencyPermitCount maxConcurrency)
    {
        lock (_gate)
        {
            _baseWorkRpm = baseWorkRpm;
            _maxWorkRpm = maxWorkRpm;
            _minWorkRpmFloor = minWorkRpmFloor;
            _defaultConcurrency = defaultConcurrency;
            _maxConcurrency = maxConcurrency;
            _currentWorkRpm = Math.Clamp(_currentWorkRpm, minWorkRpmFloor.Value, Math.Max(minWorkRpmFloor.Value, maxWorkRpm.Value));
            _currentConcurrency = Math.Clamp(_currentConcurrency, 1, maxConcurrency.Primitive.Value);
        }
    }

    /// <summary>Records a clean fetch completion and updates short/long RTT EWMAs.</summary>
    public void RecordSuccess(UtcInstant nowUtc, NonNegativeLong latencyMs)
    {
        lock (_gate)
        {
            var sample = Math.Max(1.0, latencyMs.Value);
            if (_shortRttEwmaMs <= 0.0)
            {
                _shortRttEwmaMs = sample;
                _longRttEwmaMs = sample;
            }
            else
            {
                _shortRttEwmaMs = (AlphaShort * sample) + ((1.0 - AlphaShort) * _shortRttEwmaMs);
                _longRttEwmaMs = (AlphaLong * sample) + ((1.0 - AlphaLong) * _longRttEwmaMs);
            }

            var gradient = _longRttEwmaMs / Math.Max(_shortRttEwmaMs, 1.0);
            if (gradient < DualLoopGradient2AimdGovernor.DeadbandLow)
            {
                _consecutiveSlowWindows++;
                _lastCleanWindowStartUtc = null;
            }
            else
            {
                _consecutiveSlowWindows = 0;
                _lastCleanWindowStartUtc ??= nowUtc;
            }
        }
    }

    /// <summary>
    /// Records a fetch failure. On 429/403/WAF blocks, immediately applies multiplicative decrease (×0.5)
    /// while respecting <c>MinWorkRpmFloor</c> and honoring any explicit <paramref name="retryAfterUntilUtc"/>.
    /// </summary>
    public void RecordFailure(UtcInstant nowUtc, PlainBool isRateLimitOrBlock, UtcInstant? retryAfterUntilUtc)
    {
        lock (_gate)
        {
            if (!isRateLimitOrBlock.Value)
            {
                return;
            }

            _consecutiveSlowWindows = 0;
            _lastCleanWindowStartUtc = null;
            _currentConcurrency = 1;
            _currentWorkRpm = Math.Max(_minWorkRpmFloor.Value, _currentWorkRpm * 0.5);

            var floor = retryAfterUntilUtc is { } explicitFloor && explicitFloor.Value > nowUtc.Value
                ? explicitFloor
                : UtcInstant.From(nowUtc.Value.AddSeconds(30));
            if (_backoffUntilUtc is null || floor.Value > _backoffUntilUtc.Value.Value)
            {
                _backoffUntilUtc = floor;
            }
        }
    }

    /// <summary>Evaluates Loop A + Loop B and commits the updated decision snapshot.</summary>
    public AdaptiveDecisionSnapshot Evaluate(UtcInstant nowUtc, ResourcePressureLevel pressure)
    {
        lock (_gate)
        {
            if (_backoffUntilUtc is { } active && active.Value <= nowUtc.Value)
            {
                _backoffUntilUtc = null;
            }

            var minWindowSec = _currentWorkRpm <= 0.0
                ? 5.0
                : Math.Max(5.0, 2.0 * (60.0 / _currentWorkRpm));
            if (_lastEvaluationUtc is { } lastEval
                && (nowUtc.Value - lastEval.Value).TotalSeconds < minWindowSec
                && _backoffUntilUtc is null
                && pressure != ResourcePressureLevel.Hard)
            {
                return new AdaptiveDecisionSnapshot(
                    NonNegativeDouble.From(PlainDouble.From(_currentWorkRpm)),
                    ConcurrencyPermitCount.From(PlainInt.From(_currentConcurrency)),
                    ComputeCurrentGradient(),
                    pressure == ResourcePressureLevel.Soft ? FlowReasonCode.SoftPressure : FlowReasonCode.Granted,
                    _backoffUntilUtc);
            }

            var decision = _governor.Evaluate(new GovernorInput(
                nowUtc,
                _baseWorkRpm,
                _maxWorkRpm,
                _minWorkRpmFloor,
                _defaultConcurrency,
                _maxConcurrency,
                NonNegativeDouble.From(PlainDouble.From(_currentWorkRpm)),
                ConcurrencyPermitCount.From(PlainInt.From(_currentConcurrency)),
                NonNegativeDouble.From(PlainDouble.From(_shortRttEwmaMs)),
                NonNegativeDouble.From(PlainDouble.From(_longRttEwmaMs)),
                NonNegativeInt.From(PlainInt.From(_consecutiveSlowWindows)),
                _lastCleanWindowStartUtc,
                _backoffUntilUtc,
                pressure));

            _currentWorkRpm = decision.EffectiveWorkRpm.Value;
            _currentConcurrency = decision.EffectiveConcurrency.Primitive.Value;
            _lastEvaluationUtc = nowUtc;
            return decision;
        }
    }

    private NonNegativeDouble ComputeCurrentGradient() =>
        _longRttEwmaMs <= 0.0 || _shortRttEwmaMs <= 0.0
            ? NonNegativeDouble.From(PlainDouble.From(1.0))
            : NonNegativeDouble.From(PlainDouble.From(Math.Clamp(_longRttEwmaMs / Math.Max(_shortRttEwmaMs, 1.0), 0.5, 2.0)));
}

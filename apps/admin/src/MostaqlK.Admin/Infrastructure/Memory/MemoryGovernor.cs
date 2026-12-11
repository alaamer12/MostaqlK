using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Infrastructure.Memory;

public sealed class MemoryGovernor
{
    private const double SoftThreshold = 0.75;
    private const double SoftRecovery = 0.70;
    private const double HardThreshold = 0.88;
    private const double HardRecovery = 0.80;
    private readonly object _gate = new();
    private bool _softPressure;
    private bool _hardPressure;

    public MemoryPressureSnapshot Evaluate(NonNegativeLong currentBytes, NonNegativeLong limitBytes)
    {
        var ratioValue = limitBytes.Value > 0
            ? Math.Clamp((double)currentBytes.Value / limitBytes.Value, 0, 1)
            : 0;
        var ratio = UnitIntervalDouble.From(PlainDouble.From(ratioValue));
        lock (_gate)
        {
            _hardPressure = _hardPressure ? ratioValue > HardRecovery : ratioValue >= HardThreshold;
            _softPressure = _softPressure ? ratioValue > SoftRecovery : ratioValue >= SoftThreshold;
            return new MemoryPressureSnapshot(
                currentBytes,
                limitBytes,
                ratio,
                PlainBool.From(_softPressure),
                PlainBool.From(_hardPressure));
        }
    }
}

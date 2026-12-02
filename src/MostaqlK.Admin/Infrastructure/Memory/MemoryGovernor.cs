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

    public MemoryPressureSnapshot Evaluate(long currentBytes, long limitBytes)
    {
        var ratio = limitBytes > 0 ? Math.Clamp((double)currentBytes / limitBytes, 0, 1) : 0;
        lock (_gate)
        {
            _hardPressure = _hardPressure ? ratio > HardRecovery : ratio >= HardThreshold;
            _softPressure = _softPressure ? ratio > SoftRecovery : ratio >= SoftThreshold;
            return new MemoryPressureSnapshot(currentBytes, limitBytes, ratio, _softPressure, _hardPressure);
        }
    }
}

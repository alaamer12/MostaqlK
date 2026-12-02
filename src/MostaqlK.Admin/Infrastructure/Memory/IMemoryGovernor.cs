namespace MostaqlK.Admin.Infrastructure.Memory;

public sealed record MemoryPressureSnapshot(
    long CurrentBytes,
    long LimitBytes,
    double UsageRatio,
    bool SoftPressure,
    bool HardPressure);

public interface IMemoryGovernor
{
    public MemoryPressureSnapshot Snapshot();
}

using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Infrastructure.Memory;

public sealed record MemoryPressureSnapshot(
    NonNegativeLong CurrentBytes,
    NonNegativeLong LimitBytes,
    UnitIntervalDouble UsageRatio,
    PlainBool SoftPressure,
    PlainBool HardPressure);

public interface IMemoryGovernor
{
    public MemoryPressureSnapshot Snapshot();
}

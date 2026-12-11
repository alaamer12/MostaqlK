using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Infrastructure.Memory;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using Xunit;

namespace MostaqlK.Admin.Tests;

public sealed class MemoryGovernorTests
{
    [Fact]
    public void Unknown_snapshot_measures_managed_heap_against_the_managed_ceiling()
    {
        var ceiling = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var snapshot = AnalyticsResourceSnapshot.Unknown(FilePathBrand.From(PlainString.From(AppContext.BaseDirectory)));

        // The container pins DOTNET_GCHeapHardLimit well below its own memory limit. Measuring the
        // whole process against that ceiling read as permanent saturation on Linux and latched hard
        // pressure, which switched ingestion and exports off forever.
        Assert.True(snapshot.MemoryCurrentBytes.Primitive.Value <= ceiling);
        Assert.Equal(Math.Clamp((double)snapshot.MemoryCurrentBytes.Primitive.Value / ceiling, 0, 1), snapshot.MemoryUsageRatio.Value, 10);
        Assert.Equal(snapshot.MemoryUsageRatio.Value >= 0.88, snapshot.HardMemoryPressure.Value);
        Assert.Equal(snapshot.MemoryUsageRatio.Value >= 0.75, snapshot.SoftMemoryPressure.Value);
    }

    [Fact]
    public void Pressure_uses_documented_thresholds_and_hysteresis()
    {
        var governor = new MemoryGovernor();

        Assert.False(governor.Evaluate(NonNegativeLong.From(PlainLong.From(74)), NonNegativeLong.From(PlainLong.From(100))).SoftPressure.Value);
        var soft = governor.Evaluate(NonNegativeLong.From(PlainLong.From(75)), NonNegativeLong.From(PlainLong.From(100)));
        Assert.True(soft.SoftPressure.Value);
        Assert.False(soft.HardPressure.Value);
        Assert.True(governor.Evaluate(NonNegativeLong.From(PlainLong.From(72)), NonNegativeLong.From(PlainLong.From(100))).SoftPressure.Value);
        Assert.False(governor.Evaluate(NonNegativeLong.From(PlainLong.From(70)), NonNegativeLong.From(PlainLong.From(100))).SoftPressure.Value);

        var hard = governor.Evaluate(NonNegativeLong.From(PlainLong.From(88)), NonNegativeLong.From(PlainLong.From(100)));
        Assert.True(hard.HardPressure.Value);
        Assert.True(governor.Evaluate(NonNegativeLong.From(PlainLong.From(82)), NonNegativeLong.From(PlainLong.From(100))).HardPressure.Value);
        Assert.False(governor.Evaluate(NonNegativeLong.From(PlainLong.From(80)), NonNegativeLong.From(PlainLong.From(100))).HardPressure.Value);
    }
}

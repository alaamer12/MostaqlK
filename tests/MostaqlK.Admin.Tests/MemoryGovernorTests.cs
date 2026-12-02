using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Infrastructure.Memory;
using Xunit;

namespace MostaqlK.Admin.Tests;

public sealed class MemoryGovernorTests
{
    [Fact]
    public void Unknown_snapshot_measures_managed_heap_against_the_managed_ceiling()
    {
        var ceiling = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var snapshot = AnalyticsResourceSnapshot.Unknown(AppContext.BaseDirectory);

        // The container pins DOTNET_GCHeapHardLimit well below its own memory limit. Measuring the
        // whole process against that ceiling read as permanent saturation on Linux and latched hard
        // pressure, which switched ingestion and exports off forever.
        Assert.True(snapshot.MemoryCurrentBytes <= ceiling);
        Assert.Equal(Math.Clamp((double)snapshot.MemoryCurrentBytes / ceiling, 0, 1), snapshot.MemoryUsageRatio, 10);
        Assert.Equal(snapshot.MemoryUsageRatio >= 0.88, snapshot.HardMemoryPressure);
        Assert.Equal(snapshot.MemoryUsageRatio >= 0.75, snapshot.SoftMemoryPressure);
    }

    [Fact]
    public void Pressure_uses_documented_thresholds_and_hysteresis()
    {
        var governor = new MemoryGovernor();

        Assert.False(governor.Evaluate(74, 100).SoftPressure);
        var soft = governor.Evaluate(75, 100);
        Assert.True(soft.SoftPressure);
        Assert.False(soft.HardPressure);
        Assert.True(governor.Evaluate(72, 100).SoftPressure);
        Assert.False(governor.Evaluate(70, 100).SoftPressure);

        var hard = governor.Evaluate(88, 100);
        Assert.True(hard.HardPressure);
        Assert.True(governor.Evaluate(82, 100).HardPressure);
        Assert.False(governor.Evaluate(80, 100).HardPressure);
    }
}

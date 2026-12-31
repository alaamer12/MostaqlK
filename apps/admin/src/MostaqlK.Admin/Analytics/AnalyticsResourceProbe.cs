using MostaqlK.Admin.Infrastructure.Memory;
using MostaqlK.Core.FlowControl;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Analytics;

public sealed record AnalyticsResourceSnapshot(
    ByteSize MemoryCurrentBytes,
    ByteSize MemoryLimitBytes,
    UnitIntervalDouble MemoryUsageRatio,
    ByteSize DiskFreeBytes,
    ByteSize DiskTotalBytes,
    UnitIntervalDouble DiskFreeRatio,
    PlainBool HardMemoryPressure,
    PlainBool CriticalDiskPressure,
    PlainBool SoftMemoryPressure)
{
    public static AnalyticsResourceSnapshot Unknown(FilePathBrand dataRoot)
    {
        long total = 0;
        long free = 0;
        try
        {
            // Ask about the data directory itself: on a container the data mount is a different
            // filesystem from the root the path happens to sit under, and measuring "/" would
            // report the image layer's space instead of the volume the database actually fills.
            // Windows resolves a volume from its root; Unix resolves a mount from a path on it.
            var fullPath = Path.GetFullPath(dataRoot.Primitive.Value);
            var path = OperatingSystem.IsWindows()
                ? Path.GetPathRoot(fullPath) ?? fullPath
                : NearestExistingDirectory(dataRoot);
            var drive = new DriveInfo(path);
            if (drive.IsReady)
            {
                total = Math.Max(0L, drive.TotalSize);
                free = Math.Max(0L, drive.AvailableFreeSpace);
            }
        }
        catch (IOException) { }
        catch (ArgumentException) { }
        catch (UnauthorizedAccessException) { }

        var heap = GC.GetGCMemoryInfo();
        var memoryLimit = Math.Max(0L, heap.TotalAvailableMemoryBytes);
        // The GC ceiling is a managed-heap budget, so it must be compared with managed heap occupancy.
        // Comparing the whole process working set to it reads as permanent saturation in a container
        // where the heap is capped well below the container limit (DOTNET_GCHeapHardLimit), and that
        // latch switched ingestion and exports off forever.
        var current = Math.Max(0L, Math.Min(GC.GetTotalMemory(false), memoryLimit));
        var memoryRatio = memoryLimit > 0 ? Math.Clamp((double)current / memoryLimit, 0.0, 1.0) : 0.0;
        var diskRatio = total > 0 ? Math.Clamp((double)free / total, 0.0, 1.0) : 1.0;
        return new(
            ByteSize.From(PlainLong.From(current)),
            ByteSize.From(PlainLong.From(memoryLimit)),
            UnitIntervalDouble.From(PlainDouble.From(memoryRatio)),
            ByteSize.From(PlainLong.From(free)),
            ByteSize.From(PlainLong.From(total)),
            UnitIntervalDouble.From(PlainDouble.From(diskRatio)),
            PlainBool.From(memoryRatio >= 0.88),
            PlainBool.From(diskRatio <= 0.10),
            PlainBool.From(memoryRatio >= 0.75));
    }

    private static string NearestExistingDirectory(FilePathBrand dataRoot)
    {
        var fullPath = Path.GetFullPath(dataRoot.Primitive.Value);
        var directory = new DirectoryInfo(fullPath);
        while (directory is not null && !directory.Exists)
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? Path.GetPathRoot(fullPath) ?? fullPath;
    }
}

public sealed class AnalyticsResourceProbe(FilePathBrand dataRoot) : IMemoryGovernor, IHostResourceProbePlugin
{
    private static readonly NonEmptyString ProbeId =
        NonEmptyString.From(PlainString.From("admin.analytics_resource_probe"));

    private readonly MemoryGovernor _governor = new();
    private readonly CgroupMemoryReader _memoryReader = new();

    public NonEmptyString PluginId => ProbeId;

    public HostResourcePressureSnapshot ReadSnapshot(UtcInstant nowUtc)
    {
        var snapshot = Snapshot();
        var level = snapshot.HardMemoryPressure.Value || snapshot.CriticalDiskPressure.Value
            ? ResourcePressureLevel.Hard
            : snapshot.SoftMemoryPressure.Value
                ? ResourcePressureLevel.Soft
                : ResourcePressureLevel.Normal;
        return new HostResourcePressureSnapshot(
            nowUtc,
            level,
            snapshot.MemoryUsageRatio,
            snapshot.DiskFreeRatio,
            PlainBool.False,
            PlainBool.False,
            PlainBool.False);
    }

    public AnalyticsResourceSnapshot Snapshot()
    {
        var snapshot = ReadSnapshot(dataRoot);
        var pressure = _governor.Evaluate(snapshot.MemoryCurrentBytes.Primitive, snapshot.MemoryLimitBytes.Primitive);
        return snapshot with
        {
            MemoryCurrentBytes = ByteSize.From(pressure.CurrentBytes),
            MemoryLimitBytes = ByteSize.From(pressure.LimitBytes),
            MemoryUsageRatio = pressure.UsageRatio,
            SoftMemoryPressure = pressure.SoftPressure,
            HardMemoryPressure = pressure.HardPressure,
        };
    }

    MemoryPressureSnapshot IMemoryGovernor.Snapshot()
    {
        var snapshot = Snapshot();
        return new MemoryPressureSnapshot(
            snapshot.MemoryCurrentBytes.Primitive,
            snapshot.MemoryLimitBytes.Primitive,
            snapshot.MemoryUsageRatio,
            snapshot.SoftMemoryPressure,
            snapshot.HardMemoryPressure);
    }

    private AnalyticsResourceSnapshot ReadSnapshot(FilePathBrand dataRoot)
    {
        try
        {
            var memory = _memoryReader.Read();
            var snapshot = AnalyticsResourceSnapshot.Unknown(dataRoot);
            var ratio = memory.LimitBytes.Value > 0
                ? Math.Clamp((double)memory.UsageBytes.Value / memory.LimitBytes.Value, 0.0, 1.0)
                : 0.0;
            return snapshot with
            {
                MemoryCurrentBytes = ByteSize.From(PlainLong.From(Math.Max(0L, memory.UsageBytes.Value))),
                MemoryLimitBytes = ByteSize.From(PlainLong.From(Math.Max(0L, memory.LimitBytes.Value))),
                MemoryUsageRatio = UnitIntervalDouble.From(PlainDouble.From(ratio)),
                HardMemoryPressure = PlainBool.False,
                SoftMemoryPressure = PlainBool.False,
            };
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return AnalyticsResourceSnapshot.Unknown(dataRoot);
    }
}

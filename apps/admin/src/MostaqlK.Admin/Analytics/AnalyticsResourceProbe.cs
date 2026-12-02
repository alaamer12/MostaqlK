using MostaqlK.Admin.Infrastructure.Memory;

namespace MostaqlK.Admin.Analytics;

public sealed record AnalyticsResourceSnapshot(
    long MemoryCurrentBytes,
    long MemoryLimitBytes,
    double MemoryUsageRatio,
    long DiskFreeBytes,
    long DiskTotalBytes,
    double DiskFreeRatio,
    bool HardMemoryPressure,
    bool CriticalDiskPressure,
    bool SoftMemoryPressure)
{
    public static AnalyticsResourceSnapshot Unknown(string dataRoot)
    {
        long total = 0;
        long free = 0;
        try
        {
            // Ask about the data directory itself: on a container the data mount is a different
            // filesystem from the root the path happens to sit under, and measuring "/" would
            // report the image layer's space instead of the volume the database actually fills.
            // Windows resolves a volume from its root; Unix resolves a mount from a path on it.
            var path = OperatingSystem.IsWindows()
                ? Path.GetPathRoot(Path.GetFullPath(dataRoot)) ?? Path.GetFullPath(dataRoot)
                : NearestExistingDirectory(dataRoot);
            var drive = new DriveInfo(path);
            if (drive.IsReady)
            {
                total = drive.TotalSize;
                free = drive.AvailableFreeSpace;
            }
        }
        catch (IOException) { }
        catch (ArgumentException) { }
        catch (UnauthorizedAccessException) { }

        var heap = GC.GetGCMemoryInfo();
        var memoryLimit = heap.TotalAvailableMemoryBytes;
        // The GC ceiling is a managed-heap budget, so it must be compared with managed heap occupancy.
        // Comparing the whole process working set to it reads as permanent saturation in a container
        // where the heap is capped well below the container limit (DOTNET_GCHeapHardLimit), and that
        // latch switched ingestion and exports off forever.
        var current = Math.Min(GC.GetTotalMemory(false), memoryLimit);
        var memoryRatio = memoryLimit > 0 ? (double)current / memoryLimit : 0;
        var diskRatio = total > 0 ? (double)free / total : 1;
        return new(current, memoryLimit, memoryRatio, free, total, diskRatio,
            memoryRatio >= 0.88, diskRatio <= 0.10, memoryRatio >= 0.75);
    }

    private static string NearestExistingDirectory(string dataRoot)
    {
        var directory = new DirectoryInfo(Path.GetFullPath(dataRoot));
        while (directory is not null && !directory.Exists)
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? Path.GetPathRoot(Path.GetFullPath(dataRoot)) ?? Path.GetFullPath(dataRoot);
    }
}

public sealed class AnalyticsResourceProbe(string dataRoot) : IMemoryGovernor
{
    private readonly MemoryGovernor _governor = new();
    private readonly CgroupMemoryReader _memoryReader = new();

    public AnalyticsResourceSnapshot Snapshot()
    {
        var snapshot = ReadSnapshot(dataRoot);
        var pressure = _governor.Evaluate(snapshot.MemoryCurrentBytes, snapshot.MemoryLimitBytes);
        return snapshot with
        {
            MemoryCurrentBytes = pressure.CurrentBytes,
            MemoryLimitBytes = pressure.LimitBytes,
            MemoryUsageRatio = pressure.UsageRatio,
            SoftMemoryPressure = pressure.SoftPressure,
            HardMemoryPressure = pressure.HardPressure,
        };
    }

    MemoryPressureSnapshot IMemoryGovernor.Snapshot()
    {
        var snapshot = Snapshot();
        return new MemoryPressureSnapshot(
            snapshot.MemoryCurrentBytes,
            snapshot.MemoryLimitBytes,
            snapshot.MemoryUsageRatio,
            snapshot.SoftMemoryPressure,
            snapshot.HardMemoryPressure);
    }

    private AnalyticsResourceSnapshot ReadSnapshot(string dataRoot)
    {
        try
        {
            var memory = _memoryReader.Read();
            var snapshot = AnalyticsResourceSnapshot.Unknown(dataRoot);
            var ratio = memory.LimitBytes > 0
                ? Math.Clamp((double)memory.UsageBytes / memory.LimitBytes, 0, 1)
                : 0;
            return snapshot with
            {
                MemoryCurrentBytes = memory.UsageBytes,
                MemoryLimitBytes = memory.LimitBytes,
                MemoryUsageRatio = ratio,
                HardMemoryPressure = false,
                SoftMemoryPressure = false,
            };
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return AnalyticsResourceSnapshot.Unknown(dataRoot);
    }
}

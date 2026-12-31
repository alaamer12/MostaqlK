using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Infrastructure.Memory;

public sealed record MemorySnapshot(NonNegativeLong LimitBytes, NonNegativeLong UsageBytes, NonNegativeLong AvailableBytes, PlainBool IsContainerized)
{
    public NonNegativeLong RecommendedDuckDbBytes => NonNegativeLong.From(PlainLong.From(Math.Clamp(LimitBytes.Value / 4, 64L * 1024 * 1024, 256L * 1024 * 1024)));
}

public sealed class CgroupMemoryReader(PlainLong? limitOverrideBytes = null)
{
    // cgroup v1 reports "no limit" as a huge page-aligned number rather than a sentinel string,
    // and treating it as a real ceiling makes memory pressure unreachable.
    private const long UnlimitedSentinelFloor = long.MaxValue - 4096L * 1024 * 1024;

    public MemorySnapshot Read()
    {
        var overrideValue = limitOverrideBytes?.Value
            ?? (long.TryParse(MostaqlK.Core.Environment.ProcessEnvironment.Get(MostaqlK.Core.Environment.EnvironmentVariableNames.SharedMemoryLimitBytes), System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : null);

        if (TryReadCgroupV2(out var limit, out var usage) || TryReadCgroupV1(out limit, out usage))
        {
            // An explicit limit wins over the cgroup ceiling: the operator knows the container size,
            // and the cgroup file may describe a host-wide slice instead of this service's budget.
            var effectiveLimit = overrideValue is > 0 ? overrideValue.Value : limit;
            return new MemorySnapshot(Bytes(effectiveLimit), Bytes(usage), Bytes(Math.Max(0, effectiveLimit - usage)), PlainBool.True);
        }

        if (overrideValue is > 0)
        {
            var managedUsage = Math.Max(0L, Math.Min(GC.GetTotalMemory(false), overrideValue.Value));
            return new MemorySnapshot(Bytes(overrideValue.Value), Bytes(managedUsage),
                Bytes(Math.Max(0, overrideValue.Value - managedUsage)), PlainBool.True);
        }

        var gcInfo = GC.GetGCMemoryInfo();
        var fallback = Math.Max(256L * 1024 * 1024, gcInfo.TotalAvailableMemoryBytes);
        var currentManaged = Math.Max(0L, Math.Min(GC.GetTotalMemory(false), fallback));
        return new MemorySnapshot(Bytes(fallback), Bytes(currentManaged), Bytes(Math.Max(0, fallback - currentManaged)),
            PlainBool.From(string.Equals(MostaqlK.Core.Environment.ProcessEnvironment.Get(MostaqlK.Core.Environment.EnvironmentVariableNames.DotNetRunningInContainer), "true", StringComparison.Ordinal)));
    }

    private static NonNegativeLong Bytes(long value) => NonNegativeLong.From(PlainLong.From(value));

    private static bool TryReadCgroupV2(out long limit, out long usage)
    {
        limit = 0;
        usage = 0;
        var maxPath = "/sys/fs/cgroup/memory.max";
        var currentPath = "/sys/fs/cgroup/memory.current";
        if (!File.Exists(maxPath) || !File.Exists(currentPath))
        {
            return false;
        }

        var maxText = File.ReadAllText(maxPath).Trim();
        if (string.Equals(maxText, "max", StringComparison.Ordinal) || !long.TryParse(maxText, System.Globalization.CultureInfo.InvariantCulture, out limit) || limit <= 0)
        {
            return false;
        }

        if (!long.TryParse(File.ReadAllText(currentPath).Trim(), System.Globalization.CultureInfo.InvariantCulture, out var current))
        {
            return false;
        }

        // memory.current counts the page cache the kernel will reclaim under pressure, so comparing it
        // to the limit reads as saturation on any container that has merely read a few files.
        usage = Math.Max(0, current - ReadCgroupV2Stat(currentPath, "inactive_file"));
        return true;
    }

    private static bool TryReadCgroupV1(out long limit, out long usage)
    {
        limit = 0;
        usage = 0;
        var limitPath = "/sys/fs/cgroup/memory/memory.limit_in_bytes";
        var usagePath = "/sys/fs/cgroup/memory/memory.usage_in_bytes";
        if (!File.Exists(limitPath) || !File.Exists(usagePath))
        {
            return false;
        }

        if (!long.TryParse(File.ReadAllText(limitPath).Trim(), System.Globalization.CultureInfo.InvariantCulture, out limit)
            || limit <= 0
            || limit >= UnlimitedSentinelFloor)
        {
            limit = 0;
            return false;
        }

        if (!long.TryParse(File.ReadAllText(usagePath).Trim(), System.Globalization.CultureInfo.InvariantCulture, out var current))
        {
            return false;
        }

        usage = Math.Max(0, current - ReadCgroupV1Stat(usagePath, "total_inactive_file"));
        return true;
    }

    private static long ReadCgroupV2Stat(string cgroupFilePath, string key)
        => ReadStatValue(Path.Combine(Path.GetDirectoryName(cgroupFilePath) ?? "/sys/fs/cgroup", "memory.stat"), key);

    private static long ReadCgroupV1Stat(string cgroupFilePath, string key)
        => ReadStatValue(Path.Combine(Path.GetDirectoryName(cgroupFilePath) ?? "/sys/fs/cgroup/memory", "memory.stat"), key);

    private static long ReadStatValue(string statPath, string key)
    {
        try
        {
            foreach (var line in File.ReadLines(statPath))
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 && string.Equals(parts[0], key, StringComparison.Ordinal) && long.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out var value))
                {
                    return value;
                }
            }
        }
        catch (IOException)
        {
            // No stat file: the raw current value is still a conservative upper bound.
        }
        catch (UnauthorizedAccessException)
        {
        }

        return 0;
    }
}

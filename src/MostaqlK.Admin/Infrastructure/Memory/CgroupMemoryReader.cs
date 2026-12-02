namespace MostaqlK.Admin.Infrastructure.Memory;

public sealed record MemorySnapshot(long LimitBytes, long UsageBytes, long AvailableBytes, bool IsContainerized)
{
    public long RecommendedDuckDbBytes => Math.Clamp(LimitBytes / 4, 64L * 1024 * 1024, 256L * 1024 * 1024);
}

public sealed class CgroupMemoryReader(long? limitOverrideBytes = null)
{
    // cgroup v1 reports "no limit" as a huge page-aligned number rather than a sentinel string,
    // and treating it as a real ceiling makes memory pressure unreachable.
    private const long UnlimitedSentinelFloor = long.MaxValue - 4096L * 1024 * 1024;

    public MemorySnapshot Read()
    {
        var overrideValue = limitOverrideBytes
            ?? (long.TryParse(Environment.GetEnvironmentVariable("MOSTAQLK_MEMORY_LIMIT_BYTES"), out var parsed) ? parsed : null);

        if (TryReadCgroupV2(out var limit, out var usage) || TryReadCgroupV1(out limit, out usage))
        {
            // An explicit limit wins over the cgroup ceiling: the operator knows the container size,
            // and the cgroup file may describe a host-wide slice instead of this service's budget.
            var effectiveLimit = overrideValue is > 0 ? overrideValue.Value : limit;
            return new MemorySnapshot(effectiveLimit, usage, Math.Max(0, effectiveLimit - usage), true);
        }

        if (overrideValue is > 0)
        {
            var workingSet = Environment.WorkingSet;
            return new MemorySnapshot(overrideValue.Value, workingSet,
                Math.Max(0, overrideValue.Value - workingSet), true);
        }

        var fallback = Math.Max(256L * 1024 * 1024, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
        var hostWorkingSet = Environment.WorkingSet;
        return new MemorySnapshot(fallback, hostWorkingSet, Math.Max(0, fallback - hostWorkingSet),
            Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER") == "true");
    }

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
        if (maxText == "max" || !long.TryParse(maxText, out limit) || limit <= 0)
        {
            return false;
        }

        if (!long.TryParse(File.ReadAllText(currentPath).Trim(), out var current))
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

        if (!long.TryParse(File.ReadAllText(limitPath).Trim(), out limit)
            || limit <= 0
            || limit >= UnlimitedSentinelFloor)
        {
            limit = 0;
            return false;
        }

        if (!long.TryParse(File.ReadAllText(usagePath).Trim(), out var current))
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
                if (parts.Length >= 2 && parts[0] == key && long.TryParse(parts[1], out var value))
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

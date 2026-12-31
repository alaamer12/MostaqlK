using MostaqlK.Core.FlowControl;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.FlowControl;

/// <summary>
/// Default cross-platform <see cref="IHostResourceProbePlugin"/> backed by
/// <see cref="GC.GetGCMemoryInfo()"/> using Loop B hysteresis thresholds:
/// <c>Soft</c> at <c>75%</c> (recovers below <c>70%</c>) and <c>Hard</c> at <c>88%</c>
/// (recovers below <c>80%</c>).
/// </summary>
public sealed class GcHostResourcePressureProvider : IHostResourceProbePlugin
{
    /// <summary>Memory utilization ratio entering <see cref="ResourcePressureLevel.Soft"/>.</summary>
    public const double SoftEnterThreshold = 0.75;

    /// <summary>Memory utilization ratio exiting <see cref="ResourcePressureLevel.Soft"/> back to <see cref="ResourcePressureLevel.Normal"/>.</summary>
    public const double SoftExitThreshold = 0.70;

    /// <summary>Memory utilization ratio entering <see cref="ResourcePressureLevel.Hard"/>.</summary>
    public const double HardEnterThreshold = 0.88;

    /// <summary>Memory utilization ratio exiting <see cref="ResourcePressureLevel.Hard"/> back to <see cref="ResourcePressureLevel.Soft"/>.</summary>
    public const double HardExitThreshold = 0.80;

    private readonly Lock _gate = new();
    private ResourcePressureLevel _currentLevel = ResourcePressureLevel.Normal;

    /// <inheritdoc />
    public NonEmptyString PluginId { get; } = NonEmptyString.From(PlainString.From("gc_host_resource_probe"));

    /// <inheritdoc />
    public HostResourcePressureSnapshot ReadSnapshot(UtcInstant nowUtc)
    {
        var info = GC.GetGCMemoryInfo();
        double utilization = 0.0;
        if (info.TotalAvailableMemoryBytes > 0)
        {
            utilization = Math.Clamp(
                (double)info.MemoryLoadBytes / info.TotalAvailableMemoryBytes,
                0.0,
                1.0);
        }

        ResourcePressureLevel level;
        lock (_gate)
        {
            level = EvaluateWithHysteresis(_currentLevel, UnitIntervalDouble.From(PlainDouble.From(utilization)));
            _currentLevel = level;
        }

        return new HostResourcePressureSnapshot(
            nowUtc,
            level,
            UnitIntervalDouble.From(PlainDouble.From(utilization)),
            DiskFreeFraction: null,
            IsLowPowerMode: PlainBool.False,
            IsThermalThrottled: PlainBool.False,
            IsMeteredNetwork: PlainBool.False);
    }

    /// <summary>Pure hysteresis transition helper for deterministic unit testing.</summary>
    public static ResourcePressureLevel EvaluateWithHysteresis(ResourcePressureLevel current, UnitIntervalDouble utilization)
    {
        var clamped = utilization.Value;
        return current switch
        {
            ResourcePressureLevel.Hard when clamped >= HardExitThreshold => ResourcePressureLevel.Hard,
            ResourcePressureLevel.Hard when clamped >= SoftEnterThreshold => ResourcePressureLevel.Soft,
            ResourcePressureLevel.Hard when clamped >= SoftExitThreshold => ResourcePressureLevel.Soft,
            ResourcePressureLevel.Hard => ResourcePressureLevel.Normal,
            ResourcePressureLevel.Soft when clamped >= HardEnterThreshold => ResourcePressureLevel.Hard,
            ResourcePressureLevel.Soft when clamped < SoftExitThreshold => ResourcePressureLevel.Normal,
            ResourcePressureLevel.Soft => ResourcePressureLevel.Soft,
            _ when clamped >= HardEnterThreshold => ResourcePressureLevel.Hard,
            _ when clamped >= SoftEnterThreshold => ResourcePressureLevel.Soft,
            _ => ResourcePressureLevel.Normal,
        };
    }
}

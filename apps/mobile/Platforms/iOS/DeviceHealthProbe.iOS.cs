using Foundation;
using MostaqlK.Core.FlowControl;
using MostaqlK.Services.FlowControl;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Platforms.iOS;

/// <summary>
/// iOS Loop B <see cref="IHostResourceProbePlugin"/> reading GC memory load,
/// <see cref="NSProcessInfo.LowPowerModeEnabled"/>, <see cref="NSProcessInfo.ThermalState"/>,
/// and <c>DidReceiveMemoryWarning</c> pressure signals.
/// </summary>
public sealed class DeviceHealthProbe : IHostResourceProbePlugin
{
    private readonly Lock _gate = new();
    private ResourcePressureLevel _currentLevel = ResourcePressureLevel.Normal;
    private long _memoryWarningTimestampTicks;

    /// <inheritdoc />
    public NonEmptyString PluginId { get; } = NonEmptyString.From(PlainString.From("mobile_ios_device_health_probe"));

    /// <summary>Records an iOS <c>DidReceiveMemoryWarning</c> pressure signal.</summary>
    public void RecordMemoryWarning(UtcInstant nowUtc) =>
        Interlocked.Exchange(ref _memoryWarningTimestampTicks, nowUtc.Value.UtcTicks);

    /// <inheritdoc />
    public HostResourcePressureSnapshot ReadSnapshot(UtcInstant nowUtc)
    {
        var info = GC.GetGCMemoryInfo();
        var utilization = info.TotalAvailableMemoryBytes > 0
            ? Math.Clamp((double)info.MemoryLoadBytes / info.TotalAvailableMemoryBytes, 0.0, 1.0)
            : 0.0;

        var process = NSProcessInfo.ProcessInfo;
        var isLowPower = process.LowPowerModeEnabled;
        var thermal = process.ThermalState;
        var isThermalHard = thermal == NSProcessInfoThermalState.Critical;
        var isThermalSoft = thermal is NSProcessInfoThermalState.Serious or NSProcessInfoThermalState.Fair;

        var warningTicks = Interlocked.Read(ref _memoryWarningTimestampTicks);
        var recentMemoryWarning = warningTicks > 0
            && (nowUtc.Value.UtcTicks - warningTicks) <= TimeSpan.FromSeconds(30).Ticks;

        ResourcePressureLevel level;
        lock (_gate)
        {
            var memLevel = GcHostResourcePressureProvider.EvaluateWithHysteresis(_currentLevel, UnitIntervalDouble.From(PlainDouble.From(utilization)));
            if (isThermalHard || recentMemoryWarning || memLevel == ResourcePressureLevel.Hard)
            {
                level = ResourcePressureLevel.Hard;
            }
            else if (isLowPower || isThermalSoft || memLevel == ResourcePressureLevel.Soft)
            {
                level = ResourcePressureLevel.Soft;
            }
            else
            {
                level = ResourcePressureLevel.Normal;
            }

            _currentLevel = level;
        }

        return new HostResourcePressureSnapshot(
            nowUtc,
            level,
            UnitIntervalDouble.From(PlainDouble.From(utilization)),
            DiskFreeFraction: null,
            IsLowPowerMode: PlainBool.From(isLowPower),
            IsThermalThrottled: PlainBool.From(isThermalSoft || isThermalHard),
            IsMeteredNetwork: PlainBool.False);
    }
}

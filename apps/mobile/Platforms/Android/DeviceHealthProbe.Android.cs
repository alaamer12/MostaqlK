using Android.Content;
using Android.Net;
using Android.OS;
using MostaqlK.Core.FlowControl;
using MostaqlK.Services.FlowControl;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Platforms.Android;

/// <summary>
/// Android Loop B <see cref="IHostResourceProbePlugin"/> reading GC memory load,
/// <see cref="PowerManager.IsPowerSaveMode"/>, <see cref="PowerManager.CurrentThermalStatus"/> (API 29+),
/// <see cref="ConnectivityManager.IsActiveNetworkMetered"/>, and <c>onTrimMemory</c> trim signals.
/// </summary>
public sealed class DeviceHealthProbe : IHostResourceProbePlugin
{
    private readonly Lock _gate = new();
    private ResourcePressureLevel _currentLevel = ResourcePressureLevel.Normal;
    private int _lastTrimLevel;

    /// <inheritdoc />
    public NonEmptyString PluginId { get; } = NonEmptyString.From(PlainString.From("mobile_android_device_health_probe"));

    /// <summary>Records an OS <c>ComponentCallbacks2.OnTrimMemory(int)</c> pressure signal.</summary>
    public void RecordTrimMemory(int trimLevel) => Volatile.Write(ref _lastTrimLevel, trimLevel);

    /// <inheritdoc />
    public HostResourcePressureSnapshot ReadSnapshot(UtcInstant nowUtc)
    {
        var info = GC.GetGCMemoryInfo();
        var utilization = info.TotalAvailableMemoryBytes > 0
            ? Math.Clamp((double)info.MemoryLoadBytes / info.TotalAvailableMemoryBytes, 0.0, 1.0)
            : 0.0;

        var isLowPower = false;
        var isThermalSoft = false;
        var isThermalHard = false;
        var isMetered = false;

        if (global::Microsoft.Maui.ApplicationModel.Platform.AppContext is { } context)
        {
            if (context.GetSystemService(Context.PowerService) is PowerManager power)
            {
                isLowPower = power.IsPowerSaveMode;
                if (OperatingSystem.IsAndroidVersionAtLeast(29))
                {
                    var thermal = power.CurrentThermalStatus;
                    isThermalHard = thermal is ThermalStatus.Severe
                        or ThermalStatus.Critical
                        or ThermalStatus.Emergency
                        or ThermalStatus.Shutdown;
                    isThermalSoft = thermal == ThermalStatus.Moderate;
                }
            }

            if (context.GetSystemService(Context.ConnectivityService) is ConnectivityManager connectivity)
            {
                isMetered = connectivity.IsActiveNetworkMetered;
            }
        }

        var trim = Volatile.Read(ref _lastTrimLevel);
        // TrimMemory.RunningCritical = 15, TrimMemory.RunningLow = 10.
        var trimHard = trim >= 15;
        var trimSoft = trim >= 10 && !trimHard;

        ResourcePressureLevel level;
        lock (_gate)
        {
            var memLevel = GcHostResourcePressureProvider.EvaluateWithHysteresis(_currentLevel, UnitIntervalDouble.From(PlainDouble.From(utilization)));
            if (isThermalHard || trimHard)
            {
                level = ResourcePressureLevel.Hard;
            }
            else if (memLevel == ResourcePressureLevel.Hard)
            {
                level = ResourcePressureLevel.Hard;
            }
            else if (isLowPower || isThermalSoft || isMetered || trimSoft || memLevel == ResourcePressureLevel.Soft)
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
            IsMeteredNetwork: PlainBool.From(isMetered));
    }
}

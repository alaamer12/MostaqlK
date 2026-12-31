using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FlowControl;

/// <summary>
/// Loop B local host / device resource pressure tier (Crawlee <c>SystemStatus</c> semantics).
/// </summary>
public enum ResourcePressureLevel
{
    /// <summary>RAM, disk, battery, and thermal headroom are healthy; 100% floating credits eligible.</summary>
    Normal = 0,

    /// <summary>Soft pressure (e.g. RAM 75–88%, low-power mode, moderate thermal, metered network); 50% floating credits, Cold lane frozen.</summary>
    Soft = 1,

    /// <summary>Hard pressure (e.g. RAM &gt;= 88%, disk &lt;= 10%, severe thermal, trim critical); 0 new dispatches until timed recovery probe.</summary>
    Hard = 2,
}

/// <summary>
/// Immutable host/device health snapshot supplied by an <see cref="IHostResourceProbePlugin"/>.
/// </summary>
public sealed record HostResourcePressureSnapshot(
    UtcInstant CapturedAtUtc,
    ResourcePressureLevel Level,
    UnitIntervalDouble MemoryUtilization,
    UnitIntervalDouble? DiskFreeFraction,
    PlainBool IsLowPowerMode,
    PlainBool IsThermalThrottled,
    PlainBool IsMeteredNetwork)
{
    /// <summary>Default healthy snapshot when no resource constraint is active.</summary>
    public static HostResourcePressureSnapshot Healthy(UtcInstant nowUtc) =>
        new(
            nowUtc,
            ResourcePressureLevel.Normal,
            UnitIntervalDouble.From(PlainDouble.From(0.0)),
            null,
            PlainBool.False,
            PlainBool.False,
            PlainBool.False);
}

/// <summary>
/// OCP plugin port measuring local server container or mobile device health for Loop B backpressure.
/// Implementations live in host composition roots (<c>CgroupMemoryResourceProbe</c>,
/// <c>DesktopGcResourceProbe</c>, <c>MobileDeviceHealthProbe</c>, <c>GcResourceProbe</c>).
/// </summary>
public interface IHostResourceProbePlugin
{
    /// <summary>Stable plugin identifier.</summary>
    public NonEmptyString PluginId { get; }

    /// <summary>Reads the current host/device pressure snapshot using caller-supplied <paramref name="nowUtc"/>.</summary>
    public HostResourcePressureSnapshot ReadSnapshot(UtcInstant nowUtc);
}

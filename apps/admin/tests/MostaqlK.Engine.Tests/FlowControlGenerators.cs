using MostaqlK.Core.FlowControl;
using MostaqlK.Core.Sources;
using MostaqlK.Sources.Elharefa;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Sources.Upwork;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// No-String Rule test-data generators for ADR-0024 v2.1 deterministic simulation tests.
/// Test bodies name intent; generators supply valid branded domain instances.
/// </summary>
internal static class FlowControlGenerators
{
    public static UtcInstant FixedOriginUtc { get; } =
        UtcInstant.From(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));

    public static ISourceDescriptor MostaqlLike() => MostaqlSource.Instance;
    public static ISourceDescriptor NafezlyLike() => NafezlySource.Instance;
    public static ISourceDescriptor UpworkLike() => UpworkSource.Instance;
    public static ISourceDescriptor ElharefaLike() => ElharefaSource.Instance;

    public static IReadOnlyList<ISourceDescriptor> AllFourSources() =>
    [
        MostaqlLike(),
        NafezlyLike(),
        UpworkLike(),
        ElharefaLike(),
    ];

    public static HostResourcePressureSnapshot NormalPressure(UtcInstant nowUtc) =>
        new(
            nowUtc,
            ResourcePressureLevel.Normal,
            UnitIntervalDouble.From(PlainDouble.From(0.42)),
            UnitIntervalDouble.From(PlainDouble.From(0.50)),
            PlainBool.False,
            PlainBool.False,
            PlainBool.False);

    public static HostResourcePressureSnapshot SoftRamPressure(UtcInstant nowUtc) =>
        new(
            nowUtc,
            ResourcePressureLevel.Soft,
            UnitIntervalDouble.From(PlainDouble.From(0.80)),
            UnitIntervalDouble.From(PlainDouble.From(0.40)),
            PlainBool.False,
            PlainBool.False,
            PlainBool.False);

    public static HostResourcePressureSnapshot HardRamPressure(UtcInstant nowUtc) =>
        new(
            nowUtc,
            ResourcePressureLevel.Hard,
            UnitIntervalDouble.From(PlainDouble.From(0.92)),
            UnitIntervalDouble.From(PlainDouble.From(0.08)),
            PlainBool.False,
            PlainBool.False,
            PlainBool.False);

    public static HostResourcePressureSnapshot MobileLowPowerThermal(UtcInstant nowUtc) =>
        new(
            nowUtc,
            ResourcePressureLevel.Hard,
            UnitIntervalDouble.From(PlainDouble.From(0.60)),
            UnitIntervalDouble.From(PlainDouble.From(0.35)),
            PlainBool.True,
            PlainBool.True,
            PlainBool.True);

    public static PushEventId NextPushEventId(int sequence) =>
        PushEventId.From(PlainString.From($"evt-{sequence:D6}"));

    public static DevicePushToken SyntheticPushToken(int sequence) =>
        DevicePushToken.From(PlainString.From($"synthetic-device-token-{sequence:D8}-abcdef"));
}

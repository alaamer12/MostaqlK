using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Capabilities;

/// <summary>
/// Consumer surface kinds that consume capability verdicts. Each kind owns one declarative
/// <see cref="CapabilityDegradationProfile"/> row (Bugfree Rule #7 profile table) — no surface
/// hardcodes degrade behavior inline.
/// </summary>
public enum CapabilitySurfaceKind
{
    /// <summary>MAUI project card in feed/list.</summary>
    MauiCard,

    /// <summary>MAUI project detail page.</summary>
    MauiDetail,

    /// <summary>Admin KPI tile / chart.</summary>
    AdminKpi,

    /// <summary>Admin data table / grid column.</summary>
    AdminTable,

    /// <summary>Platform API v1 DTO member.</summary>
    PlatformApiDto,

    /// <summary>Telegram bot card / message section.</summary>
    TelegramCard,
}

/// <summary>
/// How a consumer surface renders each availability verdict. Ordered weakest→strongest is NOT
/// implied; each column is independent per the profile table.
/// </summary>
public enum CapabilityDegradeMode
{
    /// <summary>Render the capability normally.</summary>
    Full,

    /// <summary>Render a degraded subset (hide gated fields, show partial notice).</summary>
    Partial,

    /// <summary>Hide the capability entirely.</summary>
    Hidden,
}

/// <summary>
/// Declarative degrade row for one <see cref="CapabilitySurfaceKind"/>: the mode applied for each
/// effective availability outcome. Pure data; zero I/O.
/// </summary>
public sealed record CapabilityDegradationProfile(
    CapabilitySurfaceKind Surface,
    CapabilityDegradeMode OnSupported,
    CapabilityDegradeMode OnPartial,
    CapabilityDegradeMode OnUnsupported,
    CapabilityDegradeMode OnFlagDisabled)
{
    /// <summary>
    /// Maps an effective coverage verdict to the consumer degrade mode.
    /// <paramref name="isFlagDisabled"/> distinguishes flag-off from source-unsupported when both
    /// surface as <see cref="CapabilityCoverageMode.Unavailable"/>.
    /// </summary>
    public CapabilityDegradeMode DegradeFor(
        CapabilityCoverageMode coverage,
        PlainBool isFlagDisabled)
    {
        if (isFlagDisabled.Value)
        {
            return OnFlagDisabled;
        }

        return coverage switch
        {
            CapabilityCoverageMode.Full => OnSupported,
            CapabilityCoverageMode.Partial => OnPartial,
            CapabilityCoverageMode.Unavailable => OnUnsupported,
            _ => throw new ArgumentOutOfRangeException(nameof(coverage), coverage, "Unknown coverage mode."),
        };
    }
}

/// <summary>
/// Bugfree Rule #7 profile table: one declarative degradation row per consumer surface kind.
/// Adding a surface = adding an enum member + a row here; consumers never branch on source ids.
/// </summary>
public static class CapabilityDegradationProfiles
{
    private static readonly IReadOnlyDictionary<CapabilitySurfaceKind, CapabilityDegradationProfile> Table =
        new Dictionary<CapabilitySurfaceKind, CapabilityDegradationProfile>
        {
            // Cards degrade softly: partial data renders, unsupported hides the section.
            [CapabilitySurfaceKind.MauiCard] = new(
                CapabilitySurfaceKind.MauiCard,
                OnSupported: CapabilityDegradeMode.Full,
                OnPartial: CapabilityDegradeMode.Partial,
                OnUnsupported: CapabilityDegradeMode.Hidden,
                OnFlagDisabled: CapabilityDegradeMode.Hidden),
            [CapabilitySurfaceKind.MauiDetail] = new(
                CapabilitySurfaceKind.MauiDetail,
                OnSupported: CapabilityDegradeMode.Full,
                OnPartial: CapabilityDegradeMode.Partial,
                OnUnsupported: CapabilityDegradeMode.Hidden,
                OnFlagDisabled: CapabilityDegradeMode.Hidden),
            // Admin KPI/tables keep skeleton honesty: gaps render as em-dash, never fake zeros.
            [CapabilitySurfaceKind.AdminKpi] = new(
                CapabilitySurfaceKind.AdminKpi,
                OnSupported: CapabilityDegradeMode.Full,
                OnPartial: CapabilityDegradeMode.Partial,
                OnUnsupported: CapabilityDegradeMode.Hidden,
                OnFlagDisabled: CapabilityDegradeMode.Hidden),
            [CapabilitySurfaceKind.AdminTable] = new(
                CapabilitySurfaceKind.AdminTable,
                OnSupported: CapabilityDegradeMode.Full,
                OnPartial: CapabilityDegradeMode.Partial,
                OnUnsupported: CapabilityDegradeMode.Hidden,
                OnFlagDisabled: CapabilityDegradeMode.Hidden),
            // API DTOs omit gated members entirely (zero-delivery-leak contract).
            [CapabilitySurfaceKind.PlatformApiDto] = new(
                CapabilitySurfaceKind.PlatformApiDto,
                OnSupported: CapabilityDegradeMode.Full,
                OnPartial: CapabilityDegradeMode.Partial,
                OnUnsupported: CapabilityDegradeMode.Hidden,
                OnFlagDisabled: CapabilityDegradeMode.Hidden),
            // Telegram cards drop the section silently when gated (no empty placeholders).
            [CapabilitySurfaceKind.TelegramCard] = new(
                CapabilitySurfaceKind.TelegramCard,
                OnSupported: CapabilityDegradeMode.Full,
                OnPartial: CapabilityDegradeMode.Partial,
                OnUnsupported: CapabilityDegradeMode.Hidden,
                OnFlagDisabled: CapabilityDegradeMode.Hidden),
        };

    /// <summary>Returns the profile for <paramref name="surface"/>, or <see langword="null"/> when unregistered (FC-006).</summary>
    public static CapabilityDegradationProfile? Find(CapabilitySurfaceKind surface) =>
        Table.GetValueOrDefault(surface);

    /// <summary>Returns the profile for <paramref name="surface"/>; throws FC-006-shaped error path when missing.</summary>
    public static CapabilityDegradationProfile Require(CapabilitySurfaceKind surface)
    {
        if (!Enum.IsDefined(surface))
        {
            throw new ArgumentOutOfRangeException(nameof(surface), surface, "Unknown capability surface kind.");
        }

        return Table[surface];
    }
}

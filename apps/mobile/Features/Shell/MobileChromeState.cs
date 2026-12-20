using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using MostaqlK.Core.Sources;
using MostaqlK.Services;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.DesignSystem.Tokens;

namespace MostaqlK.Features.Chrome;

/// <summary>
/// App-level observable state the shared mobile chrome (app bar + bottom nav) binds to:
/// active source identity, polling liveness, unread badges, and the profile avatar variant.
/// Registered as a singleton; pages publish the values only they can see (e.g. the feed's
/// unread-project count) through <see cref="SetUnreadProjects"/>.
/// </summary>
public sealed partial class MobileChromeState : ObservableObject
{
    private readonly GlobalAppStatusService _globalStatus;
    private readonly ISettingsRepository _settings;
    private readonly SourceRegistry _registry;
    private readonly IBrandTokenProvider _provider;

    public MobileChromeState(
        GlobalAppStatusService globalStatus,
        ISettingsRepository settings,
        SourceRegistry registry,
        IBrandTokenProvider provider)
    {
        _globalStatus = globalStatus;
        _settings = settings;
        _registry = registry;
        _provider = provider;

        _globalStatus.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is null or "" or nameof(GlobalAppStatusService.ActiveSource)
                or nameof(GlobalAppStatusService.UnreadNotificationCount))
            {
                RefreshSource();
            }
        };
        BrandPalette.PaletteChanged += RefreshSource;

        RefreshSource();
        RefreshPolling();
        RefreshAvatar();
    }

    /// <summary>Active source's Arabic name for the platform pill.</summary>
    [ObservableProperty]
    public partial string SourceName { get; set; } = string.Empty;

    /// <summary>Single-letter tile glyph ("م", "ن", ...).</summary>
    [ObservableProperty]
    public partial string SourceTile { get; set; } = string.Empty;

    /// <summary>Tile background — the source's brand color.</summary>
    [ObservableProperty]
    public partial Color SourceTileBackground { get; set; } = Colors.Transparent;

    /// <summary>Tile foreground — the source's brand-on color.</summary>
    [ObservableProperty]
    public partial Color SourceTileForeground { get; set; } = Colors.White;

    /// <summary>Polling is running (live dot green); paused/stopped shows the danger dot.</summary>
    [ObservableProperty]
    public partial bool PollingActive { get; set; } = true;

    /// <summary>Unread inbox notifications — drives the header bell dot.</summary>
    [ObservableProperty]
    public partial int UnreadNotifications { get; set; }

    /// <summary>Unread projects in the feed — drives the projects tab badge.</summary>
    [ObservableProperty]
    public partial int UnreadProjects { get; set; }

    /// <summary>Avatar variant: photo | initials | none (mockup's me= axis).</summary>
    [ObservableProperty]
    public partial string AvatarVariant { get; set; } = "photo";

    /// <summary>Initials shown when <see cref="AvatarVariant"/> is "initials".</summary>
    [ObservableProperty]
    public partial string AvatarInitials { get; set; } = "أع";

    /// <summary>True while the app renders dark — swaps the header theme glyph.</summary>
    [ObservableProperty]
    public partial bool IsDark { get; set; }

    public void SetUnreadProjects(int count) => UnreadProjects = count;

    public void RefreshPolling()
    {
        PollingActive = _settings.GetGlobal(SettingsKeys.IsPollingActive, true);
    }

    public void RefreshAvatar()
    {
        var variant = _settings.GetGlobal(
            SettingKey.From(PlainString.From("mostaqlk-me-variant")), "photo");
        AvatarVariant = variant is "initials" or "none" ? variant : "photo";
        AvatarInitials = "أع";
    }

    public void RefreshTheme() => IsDark = Application.Current?.RequestedTheme == AppTheme.Dark;

    private void RefreshSource()
    {
        UnreadNotifications = _globalStatus.UnreadNotificationCount.Value;

        if (_provider.CurrentSource is { } active
            && _registry.TryGet(active, out var descriptor).Value)
        {
            SourceName = descriptor.DisplayNameAr.Value;
            SourceTile = descriptor.RailGlyph.Value;
            // Brand ramp for the pill tile: same keys the source switcher tiles use.
            SourceTileBackground = BrandPalette.Brand;
            SourceTileForeground = BrandPalette.OnBrand;
        }
        else
        {
            SourceName = string.Empty;
            SourceTile = string.Empty;
        }
    }
}

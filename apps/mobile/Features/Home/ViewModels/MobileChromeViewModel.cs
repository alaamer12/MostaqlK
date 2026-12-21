using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Services;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.PlatformComponents.SourceRail;

namespace MostaqlK.Features.Home.ViewModels;

/// <summary>Closed avatar display modes for the mobile app bar (replaces raw string literals).</summary>
public enum MobileAvatarVariant
{
    Photo,
    Initials,
    None,
}

/// <summary>
/// App-level observable state bound by the mobile shell chrome (app bar and bottom navigation):
/// active source identity, polling liveness, unread badges, theme state, and avatar variant.
/// Placed under <c>Features/Home/ViewModels</c> to satisfy both <c>VendorImportWallGate</c>
/// and <c>TypingTiersGate</c>.
/// </summary>
public sealed partial class MobileChromeViewModel : ObservableObject
{
    private readonly GlobalAppStatusService _globalStatus;
    private readonly ISettingsRepository _settings;
    private readonly SourceRegistry _registry;
    private readonly IBrandTokenProvider _provider;

    public MobileChromeViewModel(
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
            if (e.PropertyName is null or ""
                or nameof(GlobalAppStatusService.ActiveSource)
                or nameof(GlobalAppStatusService.UnreadNotificationCount))
            {
                RefreshSource();
            }
        };
        BrandPalette.PaletteChanged += RefreshSource;

        RefreshSource();
        RefreshPolling();
        RefreshAvatar();
        RefreshTheme();
    }

    /// <summary>Identifier of the currently active source projection.</summary>
    [ObservableProperty]
    public partial SourceId? ActiveSource { get; set; }

    /// <summary>Active source's localized Arabic display name for the platform pill.</summary>
    [ObservableProperty]
    public partial string SourceName { get; set; } = string.Empty;

    /// <summary>Single-letter tile glyph rendered inside the platform pill (fallback when no logo art).</summary>
    [ObservableProperty]
    public partial string SourceTile { get; set; } = string.Empty;

    /// <summary>Baked source logo for the platform pill tile; <c>null</c> falls back to <see cref="SourceTile"/>.</summary>
    [ObservableProperty]
    public partial ImageSource? SourceTileIcon { get; set; }

    /// <summary>Tile background — projected from <see cref="BrandPalette.Brand"/>.</summary>
    [ObservableProperty]
    public partial Color SourceTileBackground { get; set; } = Colors.Transparent;

    /// <summary>Tile foreground — projected from <see cref="BrandPalette.OnBrand"/>.</summary>
    [ObservableProperty]
    public partial Color SourceTileForeground { get; set; } = Colors.White;

    /// <summary>Whether polling is currently active (drives the header live indicator dot).</summary>
    [ObservableProperty]
    public partial bool PollingActive { get; set; } = true;

    /// <summary>Unread inbox notification count (drives the header bell dot).</summary>
    [ObservableProperty]
    public partial int UnreadNotificationsCount { get; set; }

    /// <summary>Unread project count in the active feed (drives the projects tab badge).</summary>
    [ObservableProperty]
    public partial int UnreadProjectsCount { get; set; }

    /// <summary>Profile avatar display mode (closed enum; replaces raw strings).</summary>
    [ObservableProperty]
    public partial MobileAvatarVariant AvatarVariant { get; set; } = MobileAvatarVariant.Photo;

    /// <summary>Initials shown when <see cref="AvatarVariant"/> is <see cref="MobileAvatarVariant.Initials"/>.</summary>
    [ObservableProperty]
    public partial string AvatarInitials { get; set; } = "أع";

    /// <summary>True when the active application theme resolves to dark mode.</summary>
    [ObservableProperty]
    public partial bool IsDarkTheme { get; set; }

    /// <summary>Active shell tab route (Tier-2 <see cref="AppRoutePath"/>).</summary>
    [ObservableProperty]
    public partial AppRoutePath ActiveTab { get; set; } = AppRoutePath.From(PlainString.From("//MainWindowPage"));

    public void SetUnreadProjects(int count) => UnreadProjectsCount = Math.Max(0, count);

    public void SetUnreadNotifications(int count) => UnreadNotificationsCount = Math.Max(0, count);

    public void RefreshPolling() =>
        PollingActive = _settings.GetGlobal(SettingsKeys.IsPollingActive, true);

    public void RefreshAvatar()
    {
        var raw = _settings.GetGlobal(
            SettingKey.From(PlainString.From("mostaqlk-me-variant")), nameof(MobileAvatarVariant.Photo));
        AvatarVariant = CanonicalEnum.TryParseOrDefault(
            PlainString.From(raw), MobileAvatarVariant.Photo, ignoreCase: PlainBool.True);
        AvatarInitials = "أع";
    }

    public void RefreshTheme() =>
        IsDarkTheme = Application.Current?.RequestedTheme == AppTheme.Dark;

    private void RefreshSource()
    {
        UnreadNotificationsCount = _globalStatus.UnreadNotificationCount.Value;
        ActiveSource = _provider.CurrentSource;

        if (_provider.CurrentSource is { } active
            && _registry.TryGet(active, out var descriptor).Value)
        {
            SourceName = descriptor.DisplayNameAr.Value;
            SourceTile = descriptor.RailGlyph.Value;
            SourceTileIcon = SourceGlyphImage.TryLoad(descriptor);
            SourceTileBackground = BrandPalette.Brand;
            SourceTileForeground = BrandPalette.OnBrand;
        }
        else
        {
            SourceName = string.Empty;
            SourceTile = string.Empty;
            SourceTileIcon = null;
        }
    }
}

using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using MostaqlK.Core.Authority;
using MostaqlK.Core.Formatting;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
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
public sealed partial class MobileChromeViewModel : ObservableObject, IDisposable
{
    private readonly GlobalAppStatusService _globalStatus;
    private readonly ISettingsRepository _settings;
    private readonly SourceRegistry _registry;
    private readonly IBrandTokenProvider _provider;
    private readonly IProfileAvatarStore _avatarStore;
    private readonly IUserProfileRepository _userProfiles;
    private readonly SourceFeedStore _feedStore;
    private readonly SourcePipelineOrchestrator _orchestrator;
    private readonly INotificationDispatcher _notifications;
    private readonly IAuthorityBus? _authorityBus;
    private readonly List<IDisposable> _authoritySubscriptions = [];
    private readonly System.ComponentModel.PropertyChangedEventHandler _statusChangedHandler;

    public MobileChromeViewModel(
        GlobalAppStatusService globalStatus,
        ISettingsRepository settings,
        SourceRegistry registry,
        IBrandTokenProvider provider,
        IProfileAvatarStore avatarStore,
        IUserProfileRepository userProfiles,
        SourceFeedStore feedStore,
        SourcePipelineOrchestrator orchestrator,
        INotificationDispatcher notifications,
        IAuthorityBus? authorityBus = null)
    {
        _globalStatus = globalStatus;
        _settings = settings;
        _registry = registry;
        _provider = provider;
        _avatarStore = avatarStore;
        _userProfiles = userProfiles;
        _feedStore = feedStore;
        _orchestrator = orchestrator;
        _notifications = notifications;
        _authorityBus = authorityBus;

        _statusChangedHandler = (_, e) =>
        {
            if (e.PropertyName is null or ""
                or nameof(GlobalAppStatusService.ActiveSource)
                or nameof(GlobalAppStatusService.UnreadNotificationCount))
            {
                RefreshSource();
            }
        };
        _globalStatus.PropertyChanged += _statusChangedHandler;
        BrandPalette.PaletteChanged += RefreshSource;
        _feedStore.SnapshotUpdated += OnFeedSnapshotUpdated;
        _notifications.HistoryChanged += RefreshNotificationBadge;

        // Authority signals repaint chrome live: enablement flips republish the whole source
        // projection, polling flips drive the live dot, and a finished profile crawl swaps the avatar.
        if (_authorityBus is not null)
        {
            _authoritySubscriptions.Add(_authorityBus.Subscribe<SourceEnablementChanged>(envelope =>
            {
                if (envelope.Signal.Source == _globalStatus.ActiveSource)
                {
                    SetOnUi(RefreshSource);
                }
            }));
            _authoritySubscriptions.Add(_authorityBus.Subscribe<PollingStateChanged>(envelope =>
                SetOnUi(() => SetPollingActive(envelope.Signal.IsActive.Value))));
            _authoritySubscriptions.Add(_authorityBus.Subscribe<ProfileSnapshotRecorded>(envelope =>
            {
                if (envelope.Signal.Succeeded.Value && envelope.Signal.Source == _globalStatus.ActiveSource)
                {
                    SetOnUi(RefreshAvatar);
                }
            }));
        }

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
    public partial bool PollingActive { get; set; }

    /// <summary>Unread inbox notification count for the ACTIVE source (drives the header bell dot).</summary>
    [ObservableProperty]
    public partial int UnreadNotificationsCount { get; set; }

    /// <summary>Unread project count in the active feed (drives the projects tab badge).</summary>
    [ObservableProperty]
    public partial int UnreadProjectsCount { get; set; }

    /// <summary>Profile avatar display mode (closed enum; replaces raw strings).</summary>
    [ObservableProperty]
    public partial MobileAvatarVariant AvatarVariant { get; set; } = MobileAvatarVariant.None;

    /// <summary>Initials shown when <see cref="AvatarVariant"/> is <see cref="MobileAvatarVariant.Initials"/>.</summary>
    [ObservableProperty]
    public partial string AvatarInitials { get; set; } = string.Empty;

    /// <summary>Filesystem path of the active source's avatar photo; <c>null</c> when unset.</summary>
    [ObservableProperty]
    public partial string? AvatarPhotoPath { get; set; }

    /// <summary>True when the active application theme resolves to dark mode.</summary>
    [ObservableProperty]
    public partial bool IsDarkTheme { get; set; }

    /// <summary>Active shell tab route (Tier-2 <see cref="AppRoutePath"/>).</summary>
    [ObservableProperty]
    public partial AppRoutePath ActiveTab { get; set; } = AppRoutePath.From(PlainString.From("//MainWindowPage"));

    public void SetUnreadProjects(int count) => UnreadProjectsCount = Math.Max(0, count);

    public void SetUnreadNotifications(int count) => UnreadNotificationsCount = Math.Max(0, count);

    /// <summary>Direct chrome sync called by <see cref="MobilePollingController"/> — no deferred-write race.</summary>
    public void SetPollingActive(bool isActive) => PollingActive = isActive;

    /// <summary>Called by profile surfaces after photo pick/clear or display-name edit.</summary>
    public void NotifyAvatarChanged() => RefreshAvatar();

    /// <summary>
    /// Derives liveness from the ACTIVE pipeline's real pause/enablement flags; falls back to
    /// the persisted global flag only when the source has no pipeline yet.
    /// </summary>
    public void RefreshPolling()
    {
        var active = _globalStatus.ActiveSource;
        var pipeline = _orchestrator.All.FirstOrDefault(p => p.Source == active);
        PollingActive = pipeline is not null
            ? !pipeline.Poll.IsPaused.Value && pipeline.Poll.PlatformEnabled.Value
            : _settings.GetGlobal(SettingsKeys.IsPollingActive, false);
    }

    /// <summary>
    /// Resolves the avatar triple (photo path → initials → none) for the active source.
    /// Initials load asynchronously from the profile repository; the photo wins when both exist.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MobileChromeViewModel.RefreshAvatar")]
    public void RefreshAvatar()
    {
        var source = _globalStatus.ActiveSource;
        var photoPath = _avatarStore.TryGetPhotoPath(source)?.Primitive.Value;
        SetOnUi(() => AvatarPhotoPath = string.IsNullOrWhiteSpace(photoPath) ? null : photoPath);

        if (!string.IsNullOrWhiteSpace(photoPath))
        {
            SetOnUi(() =>
            {
                AvatarVariant = MobileAvatarVariant.Photo;
                AvatarInitials = string.Empty;
            });
            return;
        }

        _ = LoadInitialsAsync(source);
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MobileChromeViewModel.LoadInitialsAsync")]
    private async Task LoadInitialsAsync(SourceId? source)
    {
        string initials = string.Empty;
        if (source is { } s)
        {
            try
            {
                var profile = await _userProfiles.GetAsync(s, CancellationToken.None).ConfigureAwait(false);
                if (profile.IsOk.Value && profile.Value is { } p)
                {
                    var name = p.DisplayName ?? p.Username;
                    initials = name is { } n ? ArabicNameFormatter.GetInitials(PlainString.From(n.Value)).Value : string.Empty;
                }
            }
            catch (Exception ex)
            {
                InteractionLogger.Fault(PlainString.From("MobileChromeViewModel.LoadInitials"), ex);
            }
        }

        SetOnUi(() =>
        {
            if (source is { } expected && _globalStatus.ActiveSource != expected)
            {
                return;
            }

            // A photo may have arrived while the query was in flight — photo still wins.
            if (!string.IsNullOrWhiteSpace(AvatarPhotoPath))
            {
                return;
            }

            AvatarInitials = initials;
            AvatarVariant = initials.Length > 0 ? MobileAvatarVariant.Initials : MobileAvatarVariant.None;
        });
    }

    public void RefreshTheme() =>
        IsDarkTheme = Application.Current?.RequestedTheme == AppTheme.Dark;

    /// <summary>Active-source-scoped notification badge — the single authority for the bell dot.</summary>
    private void RefreshNotificationBadge()
    {
        var active = ActiveSource;
        var count = active is { } s
            ? _notifications.RecentHistory.Count(p => p.Source == s && p.IsUnread.Value)
            : 0;
        SetOnUi(() => UnreadNotificationsCount = count);
    }

    private void OnFeedSnapshotUpdated(FeedSnapshot snapshot)
    {
        // Search-slot snapshots belong to ProjectsPage; chrome badges track the recent list only.
        if (snapshot.Query is not null)
        {
            return;
        }

        var active = ActiveSource;
        if (active is not { } snapshotSource || snapshot.Source != snapshotSource)
        {
            return;
        }

        var unread = snapshot.Counts.Unread.Value;
        SetOnUi(() => UnreadProjectsCount = unread);
    }

    private void RefreshSource()
    {
        ActiveSource = _globalStatus.ActiveSource;
        RefreshAvatar();
        RefreshPolling();
        RefreshNotificationBadge();

        // Warm-paint badges straight from the store's in-memory snapshot; a source never
        // requested yet resets to 0 and kicks off its first refresh instead of showing stale counts.
        if (_feedStore.Peek(_globalStatus.ActiveSource) is { } snapshot)
        {
            UnreadProjectsCount = snapshot.Counts.Unread.Value;
        }
        else
        {
            UnreadProjectsCount = 0;
            _ = _feedStore.RefreshAsync(_globalStatus.ActiveSource);
        }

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

    private static void SetOnUi(Action action)
    {
        if (MainThread.IsMainThread)
        {
            action();
        }
        else
        {
            MainThread.BeginInvokeOnMainThread(action);
        }
    }

    public void Dispose()
    {
        _globalStatus.PropertyChanged -= _statusChangedHandler;
        BrandPalette.PaletteChanged -= RefreshSource;
        _feedStore.SnapshotUpdated -= OnFeedSnapshotUpdated;
        _notifications.HistoryChanged -= RefreshNotificationBadge;
        foreach (var subscription in _authoritySubscriptions)
        {
            subscription.Dispose();
        }
        _authoritySubscriptions.Clear();
    }
}

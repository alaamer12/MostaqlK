using System.ComponentModel;
using System.Globalization;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Core.Authority;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Controls;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.PlatformComponents.SourceRail;

namespace MostaqlK.UI.Sheets;

/// <summary>
/// Builds the source-switcher sheet body from registered <see cref="ISourceDescriptor"/> entries
/// in <see cref="SourceRegistry"/> with live unread counts from <see cref="SourceFeedStore"/>
/// (falling back to <see cref="IProjectRepository.CountTrackedAsync"/> when no snapshot exists),
/// enablement badges from <see cref="PlatformEnablement"/>, and scan-failure dots from
/// <see cref="GlobalAppStatusService"/>. Zero hardcoded platform names or inline hex literals.
/// Returns the detach action — the caller MUST invoke it from the sheet's Closed handler so
/// badges and row states stop updating once the sheet is gone.
/// </summary>
internal static class SourceSwitcherSheet
{
    /// <summary>
    /// One live-updating row: the source plus every element whose state can change while the
    /// sheet is open — unread badge, enablement chip/card opacity, and the scan-failure dot.
    /// </summary>
    private sealed class LiveRow(
        SourceId source,
        Border card,
        Border disabledChip,
        CircleDot warnDot,
        Border? badge,
        Label? countLabel)
    {
        public SourceId Source { get; } = source;

        public Border Card { get; } = card;

        public Border DisabledChip { get; } = disabledChip;

        public CircleDot WarnDot { get; } = warnDot;

        public Border? Badge { get; } = badge;

        public Label? CountLabel { get; } = countLabel;
    }

    public static Action? Populate(
        MobileSheetHost host,
        SourceRegistry registry,
        SourceFeedStore? feedStore,
        IHapticService? haptics,
        SourceId? activeSource,
        Func<SourceId, Task> onSelected,
        Func<Task> dismissAsync,
        PlatformEnablement? enablement = null,
        GlobalAppStatusService? globalStatus = null,
        IProjectRepository? projectRepository = null,
        IAuthorityBus? authorityBus = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(registry);

        var fallbackCts = new CancellationTokenSource();
        var liveRows = new List<LiveRow>();
        var totalUnread = 0;
        foreach (var descriptor in registry.All)
        {
            var unread = ResolveUnreadCount(feedStore, descriptor.Id);
            totalUnread += unread;
            var row = BuildRow(
                descriptor,
                activeSource == descriptor.Id,
                unread,
                haptics,
                onSelected,
                dismissAsync,
                enablement,
                globalStatus,
                projectRepository,
                feedStore,
                fallbackCts.Token);
            liveRows.Add(row);
            host.BodyStack.Children.Add(row.Card);
        }

        var totalChipLabel = new Label
        {
            Text = $"{totalUnread.ToString(CultureInfo.InvariantCulture)} غير مقروء",
            FontFamily = "TajawalBold",
            FontSize = 11.5,
            VerticalOptions = LayoutOptions.Center,
        };
        totalChipLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        var totalChip = new Border
        {
            Padding = new Thickness(9, 4),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            Content = totalChipLabel,
            IsVisible = totalUnread > 0,
        };
        totalChip.SetDynamicResource(VisualElement.BackgroundColorProperty, "BrandSoft");
        totalChip.SetDynamicResource(Border.StrokeProperty, "BrandBrush");
        host.SetHeaderAccessory(totalChip);

        var detachers = new List<Action>
        {
            () =>
            {
                fallbackCts.Cancel();
                fallbackCts.Dispose();
            },
        };

        // Live sync: every feed snapshot apply re-reads Peek() counts and repaints badges +
        // the header total — the sheet never needs a manual refresh while it is open.
        void RefreshBadges()
        {
            var total = 0;
            foreach (var live in liveRows)
            {
                var unread = ResolveUnreadCount(feedStore, live.Source);
                total += unread;
                if (live.Badge is not null && live.CountLabel is not null)
                {
                    live.CountLabel.Text = unread > 99 ? "99+" : unread.ToString(CultureInfo.InvariantCulture);
                    live.Badge.IsVisible = unread > 0;
                }
            }

            totalChipLabel.Text = $"{total.ToString(CultureInfo.InvariantCulture)} غير مقروء";
            totalChip.IsVisible = total > 0;
        }

        // Row chrome follows live state too: enablement flips (authority signal) repaint the
        // "متوقفة" chip + card opacity, and each source's own pipeline status repaints the
        // scan-failure dot — no surface change needed while the sheet is open.
        void RefreshRowStates()
        {
            foreach (var row in liveRows)
            {
                var enabled = enablement?.IsEnabled(row.Source).Value ?? true;
                row.DisabledChip.IsVisible = !enabled;
                row.Card.Opacity = enabled ? 1.0 : 0.55;
                row.WarnDot.IsVisible = FindStatus(globalStatus, row.Source)?.LastScanFailed.Value == true;
            }
        }

        void OnSnapshotUpdated(FeedSnapshot snapshot) =>
            MainThread.BeginInvokeOnMainThread(RefreshBadges);

        if (feedStore is not null)
        {
            feedStore.SnapshotUpdated += OnSnapshotUpdated;
            detachers.Add(() => feedStore.SnapshotUpdated -= OnSnapshotUpdated);
        }

        if (authorityBus is not null)
        {
            var enablementSubscription = authorityBus.Subscribe<SourceEnablementChanged>(
                _ => MainThread.BeginInvokeOnMainThread(RefreshRowStates));
            detachers.Add(() => enablementSubscription.Dispose());
        }

        foreach (var row in liveRows)
        {
            var status = FindStatus(globalStatus, row.Source);
            if (status is null)
            {
                continue;
            }

            void OnStatusPropertyChanged(object? sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName is nameof(SourcePipelineStatus.LastScanFailed)
                    or nameof(SourcePipelineStatus.LastScanCompletedAt))
                {
                    MainThread.BeginInvokeOnMainThread(RefreshRowStates);
                }
            }

            status.PropertyChanged += OnStatusPropertyChanged;
            detachers.Add(() => status.PropertyChanged -= OnStatusPropertyChanged);
        }

        return () =>
        {
            foreach (var detach in detachers)
            {
                detach();
            }
        };
    }

    /// <summary>Snapshot-free badge read; null when the store has not produced a snapshot yet.</summary>
    private static int ResolveUnreadCount(SourceFeedStore? feedStore, SourceId id)
    {
        var snapshot = feedStore?.Peek(id);
        return snapshot is null ? 0 : Math.Max(0, snapshot.Counts.Unread.Value);
    }

    /// <summary>
    /// Per-source pipeline status without throwing: <see cref="GlobalAppStatusService.StatusFor"/>
    /// raises <see cref="KeyNotFoundException"/> for sources the orchestrator has not attached yet,
    /// which must degrade to "no live status" rather than fault the sheet.
    /// </summary>
    private static SourcePipelineStatus? FindStatus(GlobalAppStatusService? globalStatus, SourceId source) =>
        globalStatus?.All.FirstOrDefault(s => s.Source == source);

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SourceSwitcherSheet_BuildRow")]
    private static LiveRow BuildRow(
        ISourceDescriptor descriptor,
        bool isActive,
        int unreadCount,
        IHapticService? haptics,
        Func<SourceId, Task> onSelected,
        Func<Task> dismissAsync,
        PlatformEnablement? enablement,
        GlobalAppStatusService? globalStatus,
        IProjectRepository? projectRepository,
        SourceFeedStore? feedStore,
        CancellationToken fallbackToken)
    {
        var tile = BuildSourceTile(descriptor);
        var isEnabled = enablement?.IsEnabled(descriptor.Id).Value ?? true;
        var scanFailed = FindStatus(globalStatus, descriptor.Id)?.LastScanFailed.Value == true;

        var nameLabel = new Label
        {
            Text = descriptor.DisplayNameAr.Value,
            FontFamily = "TajawalBold",
            FontSize = 15,
            VerticalOptions = LayoutOptions.Center,
        };
        nameLabel.SetDynamicResource(Label.TextColorProperty, isActive ? "BrandInk" : "TextPrimary");

        var domainLabel = new Label
        {
            Text = descriptor.Domain.ToString(),
            FontFamily = "Tajawal",
            FontSize = 12,
            FlowDirection = FlowDirection.LeftToRight,
            HorizontalOptions = LayoutOptions.Start,
        };
        domainLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var nameStack = new HorizontalStackLayout
        {
            Spacing = 8,
            VerticalOptions = LayoutOptions.Center,
            Children = { nameLabel },
        };
        // Always created, visibility-driven: SourceEnablementChanged flips IsVisible live while
        // the sheet is open, so the chip cannot be conditional on the build-time state.
        var disabledChip = new Border
        {
            Padding = new Thickness(7, 1),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 999 },
            VerticalOptions = LayoutOptions.Center,
            IsVisible = !isEnabled,
            Content = new Label
            {
                Text = "متوقفة",
                FontFamily = "TajawalBold",
                FontSize = 10,
            },
        };
        disabledChip.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceSunken");
        var chipText = (Label)disabledChip.Content;
        chipText.SetDynamicResource(Label.TextColorProperty, "TextMuted");
        nameStack.Children.Add(disabledChip);

        var warnDot = CircleDot.Create(8, "Danger");
        warnDot.VerticalOptions = LayoutOptions.Center;
        warnDot.IsVisible = scanFailed;
        SemanticProperties.SetDescription(warnDot, "فشل آخر فحص");
        nameStack.Children.Add(warnDot);

        var textStack = new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children = { nameStack, domainLabel },
        };

        var trailing = new HorizontalStackLayout
        {
            Spacing = 8,
            VerticalOptions = LayoutOptions.Center,
        };

        Border? badge = null;
        Label? countLabel = null;
        if (unreadCount > 0 || projectRepository is not null || feedStore is not null)
        {
            countLabel = new Label
            {
                Text = unreadCount > 99 ? "99+" : unreadCount.ToString(CultureInfo.InvariantCulture),
                FontFamily = "TajawalExtraBold",
                FontSize = 11,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
            };
            countLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");

            badge = new Border
            {
                MinimumWidthRequest = 24,
                HeightRequest = 24,
                Padding = new Thickness(7, 0),
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 12 },
                Content = countLabel,
                IsVisible = unreadCount > 0,
            };
            badge.SetDynamicResource(VisualElement.BackgroundColorProperty, "BrandSoft");
            trailing.Children.Add(badge);
        }

        // No snapshot yet → the badge would sit at 0 forever. Load the real unread count once.
        if (unreadCount == 0 && badge is not null && countLabel is not null
            && feedStore?.Peek(descriptor.Id) is null && projectRepository is not null)
        {
            var capturedBadge = badge;
            var capturedLabel = countLabel;
            var capturedSource = descriptor.Id;
            _ = Task.Run(async () =>
            {
                try
                {
                    var result = await projectRepository.CountTrackedAsync(capturedSource, fallbackToken);
                    if (!fallbackToken.IsCancellationRequested && result.IsOk.Value)
                    {
                        var unread = result.Value.Unread.Value;
                        MainThread.BeginInvokeOnMainThread(() =>
                        {
                            if (fallbackToken.IsCancellationRequested)
                            {
                                return;
                            }

                            capturedLabel.Text = unread > 99 ? "99+" : unread.ToString(CultureInfo.InvariantCulture);
                            capturedBadge.IsVisible = unread > 0;
                        });
                    }
                }
                catch (OperationCanceledException)
                {
                    // Sheet closed before fallback count completed.
                }
                catch (Exception ex)
                {
                    InteractionLogger.Fault(PlainString.From("SourceSwitcherSheet.UnreadFallback"), ex);
                }
            }, fallbackToken);
        }

        if (isActive)
        {
            var check = new FaIcon
            {
                Icon = FaGlyph.CircleCheck,
                FontSize = 18,
                VerticalOptions = LayoutOptions.Center,
            };
            check.SetDynamicResource(Label.TextColorProperty, "BrandInk");
            trailing.Children.Add(check);
        }

        var rowGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            ColumnSpacing = 12,
            Padding = new Thickness(12, 10),
            MinimumHeightRequest = 56,
        };
        Grid.SetColumn(tile, 0);
        Grid.SetColumn(textStack, 1);
        Grid.SetColumn(trailing, 2);
        rowGrid.Children.Add(tile);
        rowGrid.Children.Add(textStack);
        rowGrid.Children.Add(trailing);

        var card = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            Content = rowGrid,
        };
        card.SetDynamicResource(VisualElement.BackgroundColorProperty, isActive ? "BrandSoft" : "SurfaceElevated");
        card.SetDynamicResource(Border.StrokeProperty, isActive ? "BrandBrush" : "HairlineBrush");
        card.Behaviors.Add(new PressableEffect());
        card.Opacity = isEnabled ? 1.0 : 0.55;

        var isSelecting = false;
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) =>
        {
            if (isSelecting)
            {
                return;
            }

            isSelecting = true;
            try
            {
                haptics?.Selection();
                await dismissAsync();
                await onSelected(descriptor.Id);
            }
            catch (Exception ex)
            {
                InteractionLogger.Fault(PlainString.From("SourceSwitcherSheet.Select"), ex);
            }
            finally
            {
                isSelecting = false;
            }
        };
        card.GestureRecognizers.Add(tap);
        SemanticProperties.SetDescription(
            card,
            isActive
                ? $"{descriptor.DisplayNameAr.Value} (المصدر النشط)"
                : $"الانتقال إلى {descriptor.DisplayNameAr.Value}");

        return new LiveRow(descriptor.Id, card, disabledChip, warnDot, badge, countLabel);
    }

    private static Border BuildSourceTile(ISourceDescriptor descriptor) =>
        SourceChromeKit.BuildGlyphSquare(
            descriptor,
            glyphFontFamily: NonEmptyString.From(PlainString.From("TajawalExtraBold")));
}

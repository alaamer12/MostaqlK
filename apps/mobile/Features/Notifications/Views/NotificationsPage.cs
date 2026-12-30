using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Core.Navigation;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Home.ViewModels;
using MostaqlK.Features.Notifications.ViewModels;
using MostaqlK.Features.Projects.Views;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Chrome;
using MostaqlK.UI.Controls;
using MostaqlK.UI.Design;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.Feedback;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.Notifications.Views;

/// <summary>
/// Notifications center screen wired to the shared <see cref="NotificationCenterViewModel"/>.
/// Renders a virtualized <see cref="CollectionView"/> inside a <see cref="RefreshView"/>,
/// dynamic theme/brand tokens, <see cref="CircleDot"/> unread indicators, and single-flight
/// relative navigation to <c>ProjectDetailsPage</c>.
/// </summary>
public sealed class NotificationsPage : ContentPage
{
    private readonly NotificationCenterViewModel _viewModel;
    private readonly MobileChromeViewModel? _chrome;
    private readonly IHapticService? _haptics;
    private readonly IToastService? _toast;
    private readonly SourceRegistry? _registry;
    private readonly INotificationDispatcher? _notificationDispatcher;
    private readonly IProjectRepository? _projectRepository;
    private readonly SourceFeedStore? _feedStore;

    private readonly Border _readAllButton;
    private readonly Label _readAllLabel;
    private readonly RefreshView _refreshView;
    private readonly CollectionView _collectionView;
    private readonly View _emptyView;
    private readonly View _skeletonView;
    private readonly View _errorView;

    private bool _hasLoadedOnce;
    private bool _hasError;
    private bool _isSubscribed;
    private bool _isNavigating;
    private int _summarySyncQueued;
    private FeedSnapshot? _pendingSnapshot;

    public NotificationsPage()
    {
        var services = IPlatformApplication.Current!.Services;
        _viewModel = services.GetRequiredService<NotificationCenterViewModel>();
        _chrome = services.GetService<MobileChromeViewModel>();
        _haptics = services.GetService<IHapticService>();
        _toast = services.GetService<IToastService>();
        _registry = services.GetService<SourceRegistry>();
        _notificationDispatcher = services.GetService<INotificationDispatcher>();
        _projectRepository = services.GetService<IProjectRepository>();
        _feedStore = services.GetService<SourceFeedStore>();

        Title = string.Empty;
        FlowDirection = FlowDirection.RightToLeft;
        Shell.SetNavBarIsVisible(this, false);
        SetDynamicResource(BackgroundColorProperty, "SurfacePage");

        _readAllLabel = new Label
        {
            Text = "تحديد الكل كمقروء",
            FontFamily = "TajawalExtraBold",
            FontSize = 12,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center,
        };
        _readAllLabel.SetDynamicResource(Label.TextColorProperty, "BrandInk");

        _readAllButton = new Border
        {
            MinimumHeightRequest = 44,
            MinimumWidthRequest = 44,
            Padding = new Thickness(10, 6),
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = Colors.Transparent,
            VerticalOptions = LayoutOptions.Center,
            Content = _readAllLabel,
        };
        _readAllButton.Behaviors.Add(new PressableEffect());
        var readAllTap = new TapGestureRecognizer();
        readAllTap.Tapped += async (_, _) => await MarkAllReadAsync();
        _readAllButton.GestureRecognizers.Add(readAllTap);
        SemanticProperties.SetDescription(_readAllButton, "تحديد الكل كمقروء");

        var bar = new MobileBackBar
        {
            Title = "الإشعارات",
            Trailing = _readAllButton,
        };

        _emptyView = ScreenStates.Empty(
            "لا توجد إشعارات",
            "ستظهر هنا الإشعارات فورًا عند اكتشاف مشاريع جديدة.");

        _skeletonView = BuildSkeletonOverlay();
        _skeletonView.IsVisible = false;

        _errorView = ScreenStates.Error(
            "تعذر تحميل الإشعارات",
            "حدث خطأ غير متوقع أثناء تحديث قائمة الإشعارات.",
            "إعادة المحاولة",
            () => LoadInbox(showSkeleton: true));
        _errorView.IsVisible = false;

        _collectionView = new CollectionView
        {
            ItemsSource = _viewModel.RecentNotifications,
            SelectionMode = SelectionMode.None,
            ItemSizingStrategy = ItemSizingStrategy.MeasureAllItems,
            ItemsLayout = new LinearItemsLayout(ItemsLayoutOrientation.Vertical) { ItemSpacing = 8 },
            Header = new BoxView { HeightRequest = 12, Color = Colors.Transparent },
            Footer = new BoxView { HeightRequest = 20, Color = Colors.Transparent },
            Margin = new Thickness(14, 0),
            EmptyView = _emptyView,
            ItemTemplate = new DataTemplate(BuildNotificationRow),
        };

        _refreshView = new RefreshView
        {
            Content = _collectionView,
        };
        _refreshView.SetDynamicResource(RefreshView.RefreshColorProperty, "Brand");
        _refreshView.Command = new Command(() =>
        {
            try
            {
                _haptics?.ImpactMedium();
                // Pull-to-refresh re-checks SQLite for unread rows (force hydration) instead of
                // only re-copying the in-memory list.
                if (_notificationDispatcher is not null && _chrome?.ActiveSource is { } active)
                {
                    _ = _notificationDispatcher.HydrateForSourceAsync(active, force: PlainBool.True, CancellationToken.None);
                }

                LoadInbox(showSkeleton: false);
            }
            finally
            {
                _refreshView.IsRefreshing = false;
            }
        });

        var body = new Grid
        {
            Children = { _refreshView, _skeletonView, _errorView },
        };

        var root = new Grid
        {
            RowDefinitions =
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Star),
            },
            Children = { bar, body },
        };
        Grid.SetRow(body, 1);

        Content = root;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (!_isSubscribed)
        {
            _isSubscribed = true;
            // Resume() re-subscribes the singleton event handlers when the VM was disposed on the
            // previous visit — without it the badge/history would go stale after first disposal.
            _viewModel.Resume();
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            if (_feedStore is not null)
            {
                _feedStore.SnapshotUpdated -= OnFeedSnapshotUpdated;
                _feedStore.SnapshotUpdated += OnFeedSnapshotUpdated;
            }
        }

        LoadInbox(showSkeleton: !_hasLoadedOnce);
    }

    protected override void OnDisappearing()
    {
        if (_isSubscribed)
        {
            _isSubscribed = false;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            if (_feedStore is not null)
            {
                _feedStore.SnapshotUpdated -= OnFeedSnapshotUpdated;
            }
            _viewModel.SetInboxOpen(PlainBool.False);
            // The VM is transient but subscribes to SINGLETON events (dispatcher + status service);
            // every page visit must unsubscribe or each visit leaks one live handler set forever.
            _viewModel.Dispose();
        }

        base.OnDisappearing();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or "" or nameof(NotificationCenterViewModel.UnreadBadgeCount))
        {
            MainThread.BeginInvokeOnMainThread(SyncBadgeAndAction);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "NotificationsPage_LoadInbox")]
    private void LoadInbox(bool showSkeleton)
    {
        if (showSkeleton)
        {
            _skeletonView.IsVisible = true;
            _errorView.IsVisible = false;
            _refreshView.IsVisible = false;
        }

        try
        {
            _hasError = false;
            _viewModel.SetInboxOpen(PlainBool.True);
            _hasLoadedOnce = true;
            SyncBadgeAndAction();
        }
        catch (Exception ex)
        {
            _hasError = true;
            InteractionLogger.Fault(PlainString.From("NotificationsPage.LoadInbox"), ex);
        }
        finally
        {
            _skeletonView.IsVisible = false;
            _errorView.IsVisible = _hasError;
            _refreshView.IsVisible = !_hasError;
        }
    }

    /// <summary>
    /// Live enrichment/read-state sync (reactive plan R4.2): every confirmed feed row carries the
    /// freshest <see cref="MostaqlK.Models.ProjectSummary"/> projection, so each applied snapshot pushes matching
    /// inbox rows forward — enriched budgets, skills, and read flips repaint without a pull.
    /// Flushes are coalesced to one pass per UI frame.
    /// </summary>
    private void OnFeedSnapshotUpdated(FeedSnapshot snapshot)
    {
        if (_notificationDispatcher is null)
        {
            return;
        }

        // Keep only the newest pending snapshot — each one is a cumulative full state, so
        // flushing the latest covers every row an older queued batch would have carried.
        _pendingSnapshot = snapshot;
        if (Interlocked.Exchange(ref _summarySyncQueued, 1) != 0)
        {
            return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            _summarySyncQueued = 0;
            var pending = Interlocked.Exchange(ref _pendingSnapshot, null);
            if (_notificationDispatcher is null || pending is null)
            {
                return;
            }

            if (_notificationDispatcher is NotificationDispatcher concrete)
            {
                var summaries = pending.Items
                    .Where(static item => item.Summary is not null)
                    .Select(static item => item.Summary!)
                    .ToList();
                concrete.UpdateProjectSummaries(summaries);
            }
            else
            {
                foreach (var item in pending.Items)
                {
                    if (item.Summary is { } summary)
                    {
                        _notificationDispatcher.UpdateProjectSummary(summary);
                    }
                }
            }
        });
    }

    private void SyncBadgeAndAction()
    {
        var unreadCount = _viewModel.UnreadBadgeCount;
        _chrome?.SetUnreadNotifications(unreadCount);
        var hasUnread = unreadCount > 0;
        _readAllButton.IsEnabled = hasUnread;
        _readAllButton.Opacity = hasUnread ? 1.0 : 0.45;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "NotificationsPage_MarkAllReadAsync")]
    private async Task MarkAllReadAsync()
    {
        if (_viewModel.UnreadBadgeCount <= 0)
        {
            return;
        }

        try
        {
            // Source-scoped mark-all: dispatcher history + SQLite + feed store for the ACTIVE
            // source only — the other platform's unread rows and badge stay untouched.
            await _viewModel.MarkAllAsSeenAsync();
            _chrome?.SetUnreadNotifications(_viewModel.UnreadBadgeCount);
            SyncBadgeAndAction();
            _haptics?.NotifySuccess();
            if (_toast is not null)
            {
                await _toast.ShowAsync("تم تحديد جميع الإشعارات كمقروءة");
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("NotificationsPage.MarkAllRead"), ex);
        }
    }

    private View BuildNotificationRow()
    {
        var iconGlyph = new FaIcon
        {
            Icon = FaGlyph.Bell,
            FontSize = 15,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };

        var iconTile = new Border
        {
            WidthRequest = 40,
            HeightRequest = 40,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 11 },
            VerticalOptions = LayoutOptions.Start,
            Content = iconGlyph,
        };

        var titleLabel = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 13.5,
            LineHeight = 1.25,
            MaxLines = 2,
            LineBreakMode = LineBreakMode.TailTruncation,
        };
        titleLabel.SetBinding(Label.TextProperty, new Binding(nameof(NotificationItemViewModel.Title)));

        var metaLabel = new Label
        {
            FontFamily = "TajawalMedium",
            FontSize = 11.5,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation,
        };
        metaLabel.SetDynamicResource(Label.TextColorProperty, "TextMuted");

        var textStack = new VerticalStackLayout
        {
            Spacing = 4,
            VerticalOptions = LayoutOptions.Center,
            Children = { titleLabel, metaLabel },
        };

        // Always use CircleDot (never BoxView) and toggle visibility via IsVisible (never Opacity = 0).
        var unreadDot = CircleDot.Create(8, "Brand");
        unreadDot.VerticalOptions = LayoutOptions.Center;
        unreadDot.HorizontalOptions = LayoutOptions.End;
        unreadDot.SetBinding(IsVisibleProperty, new Binding(nameof(NotificationItemViewModel.IsUnread)));

        var rowGrid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            ColumnSpacing = 12,
            Children = { iconTile, textStack, unreadDot },
        };
        Grid.SetColumn(textStack, 1);
        Grid.SetColumn(unreadDot, 2);

        var row = new PressableRow
        {
            IsCard = true,
            MinimumHeightRequest = 56,
            Padding = new Thickness(13, 12),
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            Content = rowGrid,
        };

        NotificationItemViewModel? boundItem = null;
        PropertyChangedEventHandler? itemHandler = null;
        row.BindingContextChanged += (_, _) =>
        {
            if (boundItem is not null && itemHandler is not null)
            {
                boundItem.PropertyChanged -= itemHandler;
                boundItem = null;
                itemHandler = null;
            }

            if (row.BindingContext is not NotificationItemViewModel item)
            {
                return;
            }

            void SyncRow()
            {
                ApplyRowState(row, iconTile, iconGlyph, titleLabel, item.IsUnread);
                var sourceLabel = _registry is not null && _registry.TryGet(item.Source, out var descriptor).Value
                    ? descriptor.DisplayNameAr.Value
                    : string.Empty;
                metaLabel.Text = string.IsNullOrWhiteSpace(sourceLabel)
                    ? item.PostedRelative
                    : $"{sourceLabel} · {item.PostedRelative}";
                SemanticProperties.SetDescription(row, item.Title);
            }

            boundItem = item;
            itemHandler = (_, e) =>
            {
                if (e.PropertyName is null or ""
                    or nameof(NotificationItemViewModel.IsUnread)
                    or nameof(NotificationItemViewModel.Title)
                    or nameof(NotificationItemViewModel.PostedRelative)
                    or nameof(NotificationItemViewModel.Project))
                {
                    MainThread.BeginInvokeOnMainThread(SyncRow);
                }
            };
            item.PropertyChanged += itemHandler;
            SyncRow();
        };

        row.Tapped += async (_, _) =>
        {
            if (row.BindingContext is NotificationItemViewModel item)
            {
                await OpenNotificationAsync(item);
            }
        };

        return row;
    }

    private static void ApplyRowState(
        PressableRow row,
        Border iconTile,
        FaIcon iconGlyph,
        Label titleLabel,
        bool isUnread)
    {
        row.SetDynamicResource(BackgroundColorProperty, isUnread ? "UnreadCardBg" : "SurfaceCard");
        row.SetDynamicResource(Border.StrokeProperty, isUnread ? "BrandBrush" : "HairlineBrush");
        iconTile.SetDynamicResource(BackgroundColorProperty, isUnread ? "BrandSoft" : "SurfaceElevated");
        iconGlyph.SetDynamicResource(Label.TextColorProperty, isUnread ? "BrandInk" : "TextMuted");
        titleLabel.SetDynamicResource(Label.TextColorProperty, isUnread ? "TextPrimary" : "TextSecondaryStrong");
        titleLabel.FontFamily = isUnread ? "TajawalExtraBold" : "TajawalBold";
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "NotificationsPage_OpenNotificationAsync")]
    private async Task OpenNotificationAsync(NotificationItemViewModel item)
    {
        if (_isNavigating)
        {
            return;
        }

        _isNavigating = true;
        try
        {
            _haptics?.Selection();
            if (item.IsUnread)
            {
                var identity = new SourceProjectId(item.Source, item.Project.ProjectId);
                _notificationDispatcher?.MarkItemAsRead(identity);
                _feedStore?.ApplyOptimisticRead(item.Source, item.Project.ProjectId);
                if (_projectRepository is not null)
                {
                    _ = _projectRepository.MarkAsReadAsync(identity, CancellationToken.None);
                }

                // Flip the row's unread state WITHOUT the SetInboxOpen(True) rebuild that used to
                // run synchronously mid-navigation (CollectionView clear+repopulate thrash).
                // Re-assigning Project re-raises the NotifyPropertyChangedFor(IsUnread) chain.
                item.Project.IsUnread = PlainBool.False;
                item.NotifyReadStateChanged();
                _chrome?.SetUnreadNotifications(_viewModel.UnreadBadgeCount);
                SyncBadgeAndAction();
            }

            await AppRoutes.NavigateAsync(AppRoutes.ProjectDetails(item.Source, item.Project.ProjectId));
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("NotificationsPage.OpenNotification"), ex);
        }
        finally
        {
            _isNavigating = false;
        }
    }

    private static View BuildSkeletonOverlay()
    {
        var stack = new VerticalStackLayout
        {
            Padding = new Thickness(14, 12, 14, 20),
            Spacing = 10,
        };
        stack.SetDynamicResource(BackgroundColorProperty, "SurfacePage");

        for (var i = 0; i < 5; i++)
        {
            var card = new Border
            {
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 14 },
                Padding = new Thickness(13, 12),
                Content = new VerticalStackLayout
                {
                    Spacing = 8,
                    Children =
                    {
                        ScreenStates.Skel(14, 0.78),
                        ScreenStates.Skel(11, 0.45),
                    },
                },
            };
            card.SetDynamicResource(BackgroundColorProperty, "SurfaceCard");
            card.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
            stack.Children.Add(card);
        }

        return stack;
    }
}

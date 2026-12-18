using MostaqlK.Core.Sources;
using MostaqlK.Features.Notifications.ViewModels;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Features.Projects.Views.Layouts;

public partial class MainWindowMobileLayout : ContentView
{
    private readonly NotificationCenterViewModel _notificationCenterViewModel;

    public MainWindowMobileLayout(NotificationCenterViewModel notificationCenterViewModel)
    {
        InitializeComponent();
        _notificationCenterViewModel = notificationCenterViewModel;
        NotificationsFlyout.BindingContext = _notificationCenterViewModel;
        NotificationsFlyout.CloseRequested += OnNotificationsFlyoutCloseRequested;

        // B3 FilterModal: the unit renders + collects; persistence goes through the feed
        // view-model's single settings-mutation path (mirrors the desktop layout).
        FiltersModal.ApplyRequested += OnFiltersApplyRequested;
        FiltersModal.CloseRequested += (_, _) => FiltersModal.IsVisible = false;
    }

    /// <summary>Opens the typed-facet dialog, pre-filled through the active descriptor's own parser.</summary>
    private void OnOpenFiltersTapped(object? sender, TappedEventArgs e)
    {
        if (BindingContext is not ProjectFeedViewModel feed
            || feed.FilterDescriptor is not { } descriptor
            || descriptor.FilterFacets.Count == 0)
        {
            // Presence-by-data: no vocabulary → no dialog (the affordance is hidden too, this is
            // the belt-and-braces guard for a morph racing the tap).
            return;
        }

        FiltersModal.Open(descriptor, QueryString.From(PlainString.From(feed.FilterStoredQuery)));
        FiltersModal.IsVisible = true;
    }

    private void OnFiltersApplyRequested(object? sender, IReadOnlyDictionary<string, IReadOnlyList<string>> selection)
    {
        if (BindingContext is ProjectFeedViewModel feed)
        {
            // boundary: the FilterModal event still carries raw wire strings (Entry.Text / facet
            // option wire values); the typed facet brands are minted here at the UI edge.
            feed.ApplyFilterSelection(selection.ToDictionary(
                kvp => FilterFacetKey.From(PlainString.From(kvp.Key)),
                kvp => (IReadOnlyList<FilterFacetValue>)kvp.Value
                    .Select(v => FilterFacetValue.From(PlainString.From(v)))
                    .ToList()));
        }

        FiltersModal.IsVisible = false;
    }

    /// <summary>Shows the recent-notifications flyout overlay.</summary>
    public void OpenNotificationsFlyout()
    {
        SetNotificationsFlyoutVisible(true);
    }

    private void SetNotificationsFlyoutVisible(bool visible)
    {
        NotificationsFlyout.IsVisible = visible;
        NotificationsBackdrop.IsVisible = visible;
        _notificationCenterViewModel.SetInboxOpen(PlainBool.From(visible));
        if (visible)
        {
            _notificationCenterViewModel.MarkAllAsSeen();
        }
    }

    private void OnNotificationsFlyoutCloseRequested(object? sender, EventArgs e) =>
        SetNotificationsFlyoutVisible(false);

    private void OnNotificationsBackdropTapped(object? sender, TappedEventArgs e) =>
        SetNotificationsFlyoutVisible(false);

    private void OnNotificationsButtonTapped(object? sender, TappedEventArgs e) =>
        SetNotificationsFlyoutVisible(!NotificationsFlyout.IsVisible);
}

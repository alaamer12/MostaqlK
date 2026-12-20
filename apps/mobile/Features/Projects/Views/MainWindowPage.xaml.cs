using MostaqlK.Features.Notifications.ViewModels;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Features.Projects.Views.Layouts;
using MostaqlK.Features.Chrome;
using MostaqlK.Features.Sources;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.Projects.Views;

/// <summary>
/// Mobile projects feed page hosting <see cref="MainWindowMobileLayout"/> directly.
/// </summary>
public partial class MainWindowPage : ContentPage
{
    private readonly ProjectFeedViewModel _viewModel;
    private readonly NotificationCenterViewModel _notificationCenterViewModel;
    private readonly AppLifecycleService _appLifecycleService;
    private readonly MainWindowMobileLayout _mobileLayout;

    private static int _pageSeq;
    private readonly int _pageId = Interlocked.Increment(ref _pageSeq);

    private void Diag(string checkpoint, string variant)
    {
        var stack = Shell.Current?.Navigation.NavigationStack;
        FeedTrace.Diag(PlainString.From(checkpoint), PlainString.From(variant), new
        {
            page = _pageId,
            vm = _viewModel.DiagVmId,
            rows = _viewModel.Projects.Count,
            source = _viewModel.CurrentSourceId.ToString(),
            navStack = stack?.Count ?? -1,
            isTop = stack is not null && stack.Count > 0 && ReferenceEquals(stack[stack.Count - 1], this),
            modals = Shell.Current?.Navigation.ModalStack.Count ?? -1,
        });
    }

    public MainWindowPage(
        ProjectFeedViewModel viewModel,
        NotificationCenterViewModel notificationCenterViewModel,
        AppLifecycleService appLifecycleService)
    {
        InteractionLogger.Mark(PlainString.From("MainWindowPage.Ctor"), PlainString.From("A"));
        InitializeComponent();
        _viewModel = viewModel;
        _notificationCenterViewModel = notificationCenterViewModel;
        _appLifecycleService = appLifecycleService;
        BindingContext = _viewModel;

        _mobileLayout = new MainWindowMobileLayout(_notificationCenterViewModel);
        MobileChrome.AttachUnreadBadge(_mobileLayout, _notificationCenterViewModel);
        // v4 parity chrome: the shared app bar + bottom nav wrap the feed body.
        Content = new TabScaffold { Body = _mobileLayout };
        Diag("FeedDiag.PageCtor", "A");
    }

    /// <summary>Shows the recent-notifications flyout overlay.</summary>
    public void OpenNotificationsFlyout() => _mobileLayout.OpenNotificationsFlyout();

#pragma warning disable S3168, VSTHRD100 // ContentPage.OnAppearing override requires async void when awaiting LoadAsync.
    protected override async void OnAppearing()
#pragma warning restore S3168, VSTHRD100
    {
        base.OnAppearing();
        Diag("FeedDiag.PageAppearing", "enter");

        _viewModel.RebuildItemsContainer();

        await _viewModel.LoadAsync();
        Diag("FeedDiag.PageAppearing", "after-load");
        _appLifecycleService.IsReadyToNotify = PlainBool.True;

        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(900), () => Diag("FeedDiag.PageSettled", "A"));

        if (Application.Current is App app)
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(300);
                app.EnsurePipelineStarted();
            });
        }
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        Diag("FeedDiag.PageDisappearing", "A");
    }
}

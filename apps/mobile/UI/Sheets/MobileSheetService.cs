using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Devices;
using MostaqlK.Core.Authority;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Pipeline.ViewModels;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Services;
using MostaqlK.Services.Background;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Onboarding;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Controls;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.Tokens;
using MostaqlK.UI.Feedback;
using MostaqlK.UI.PlatformComponents;
using BottomSheetSizeMode = Plugin.BottomSheet.BottomSheetSizeMode;
using PluginBottomSheet = Plugin.Maui.BottomSheet.BottomSheet;
using PluginBottomSheetContent = Plugin.Maui.BottomSheet.BottomSheetContent;

namespace MostaqlK.UI.Sheets;

/// <summary>
/// Sealed implementation of <see cref="IMobileSheetService"/> backed by
/// <see cref="PluginBottomSheet"/> (<c>BottomSheetDialog</c> on Android,
/// <c>UISheetPresentationController</c> on iOS). Attaches a transient modal sheet host to the
/// active page's root layout on demand and tears it down cleanly on close so pages never embed
/// hidden sheet elements.
/// </summary>
public sealed class MobileSheetService : IMobileSheetService
{
    private readonly IServiceProvider _services;
    private readonly IHapticService? _haptics;
    private ActiveSheetSession? _active;

    public MobileSheetService(IServiceProvider services, IHapticService? haptics = null)
    {
        _services = services;
        _haptics = haptics;
    }

    public Task ShowSourceSwitcherAsync(
        SourceId? activeSource,
        Func<SourceId, Task> onSelected,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(onSelected);

        return PresentAsync(
            title: "تبديل المصدر",
            titleIcon: FaGlyph.LayerGroup,
            maxHeightFraction: 0.72,
            build: (host, dismiss) =>
            {
                var registry = _services.GetRequiredService<SourceRegistry>();
                var feedStore = _services.GetService<SourceFeedStore>();
                // Returned detach runs from the sheet's Closed handler (CleanupSession → OnClosed).
                return SourceSwitcherSheet.Populate(
                    host,
                    registry,
                    feedStore,
                    _haptics,
                    activeSource,
                    onSelected,
                    dismiss,
                    _services.GetService<PlatformEnablement>(),
                    _services.GetService<GlobalAppStatusService>(),
                    _services.GetService<IProjectRepository>(),
                    _services.GetService<IAuthorityBus>());
            },
            ct: ct);
    }

    public Task ShowPipelineRadarAsync(CancellationToken ct = default) =>
        PresentAsync(
            title: "رادار خط المعالجة",
            titleIcon: FaGlyph.GaugeHigh,
            maxHeightFraction: 0.82,
            build: (host, _) =>
            {
                var vm = _services.GetRequiredService<PipelineDashboardViewModel>();
                var activePipeline = _services.GetService<ActivePipeline>();
                return PipelineRadarSheet.Populate(
                    host,
                    vm,
                    onCheckNow: () => activePipeline?.Poll.RequestCheckNow(),
                    haptics: _haptics);
            },
            ct: ct);

    public Task ShowProjectFiltersAsync(
        ProjectFilterResult current,
        Func<ProjectFilterResult, Task> onApplied,
        ISourceDescriptor? descriptor = null,
        string storedQuery = "",
        Action<IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>>>? onFacetsApplied = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(onApplied);

        return PresentAsync(
            title: "تصفية المشاريع",
            titleIcon: FaGlyph.Sliders,
            maxHeightFraction: 0.80,
            build: (host, dismiss) =>
            {
                // The caller owns the active feed VM and passes its descriptor vocabulary + facet
                // apply callback directly — never resolve a transient ProjectFeedViewModel here
                // (it subscribes to singleton events and would leak forever).
                ProjectFiltersSheet.Populate(
                    host,
                    current,
                    descriptor,
                    storedQuery,
                    _haptics,
                    async (result, facetSelection) =>
                    {
                        if (onFacetsApplied is not null)
                        {
                            // boundary: the sheet still carries raw wire strings; the typed
                            // facet brands are minted here at the UI edge (desktop parity).
                            onFacetsApplied(facetSelection.ToDictionary(
                                kvp => FilterFacetKey.From(PlainString.From(kvp.Key)),
                                kvp => (IReadOnlyList<FilterFacetValue>)kvp.Value
                                    .Select(v => FilterFacetValue.From(PlainString.From(v)))
                                    .ToList()));
                        }

                        await onApplied(result);
                    },
                    dismiss);
                return null;
            },
            ct: ct);
    }

    public async Task<bool> ShowConfirmAsync(
        string title,
        string message,
        string confirmLabel,
        string cancelLabel = "إلغاء",
        bool isDestructive = false,
        CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var confirmed = false;

        await PresentAsync(
            title: title,
            titleIcon: isDestructive ? FaGlyph.TriangleExclamation : FaGlyph.CircleInfo,
            maxHeightFraction: 0.55,
            build: (host, dismiss) =>
            {
                var messageLabel = new Label
                {
                    Text = message,
                    FontFamily = "Tajawal",
                    FontSize = 14,
                    LineHeight = 1.45,
                };
                messageLabel.SetDynamicResource(Label.TextColorProperty, "TextSecondary");
                host.BodyStack.Children.Add(messageLabel);

                var cancelButton = BuildConfirmButton(cancelLabel, isPrimary: false, isDestructive: false, () =>
                {
                    _haptics?.Selection();
                    _ = dismiss();
                });

                var confirmButton = BuildConfirmButton(confirmLabel, isPrimary: true, isDestructive, () =>
                {
                    confirmed = true;
                    if (isDestructive)
                    {
                        _haptics?.NotifyWarning();
                    }
                    else
                    {
                        _haptics?.ImpactLight();
                    }

                    _ = dismiss();
                });

                var footer = new Grid
                {
                    ColumnDefinitions =
                    {
                        new ColumnDefinition { Width = GridLength.Star },
                        new ColumnDefinition { Width = GridLength.Star },
                    },
                    ColumnSpacing = 10,
                };
                Grid.SetColumn(cancelButton, 0);
                Grid.SetColumn(confirmButton, 1);
                footer.Children.Add(cancelButton);
                footer.Children.Add(confirmButton);
                host.SetFooter(footer);

                return () => tcs.TrySetResult(confirmed);
            },
            ct: ct);

        if (ct.CanBeCanceled)
        {
            using var reg = ct.Register(() => tcs.TrySetResult(false));
            return await tcs.Task;
        }

        return await tcs.Task;
    }

    public Task ShowPlatformsManagerAsync(Action onChanged, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(onChanged);

        return PresentAsync(
            title: "المنصات",
            titleIcon: FaGlyph.LayerGroup,
            maxHeightFraction: 0.72,
            build: (host, dismiss) =>
            {
                var registry = _services.GetRequiredService<SourceRegistry>();
                var enablement = _services.GetRequiredService<PlatformEnablement>();
                var toasts = _services.GetService<IToastService>();
                PlatformsManagerSheet.Populate(host, registry, enablement, _haptics, toasts, onChanged, dismiss,
                    _services.GetService<IMobileBackgroundPollController>());
                return null;
            },
            ct: ct);
    }

    public Task ShowSessionCookieAsync(SourceId source, CancellationToken ct = default) =>
        PresentAsync(
            title: "جلسة المنصة",
            titleIcon: FaGlyph.Key,
            maxHeightFraction: 0.78,
            build: (host, dismiss) =>
            {
                var registry = _services.GetRequiredService<SourceRegistry>();
                var cookieStores = _services.GetRequiredService<ICookieStoreProvider>();
                var descriptor = registry.Get(source);
                SessionCookieSheet.Populate(host, cookieStores.For(source), descriptor, _haptics, _services.GetService<IToastService>(), dismiss);
                return null;
            },
            ct: ct);

    public Task DismissAsync(CancellationToken ct = default)
    {
        _ = ct;
        return MainThread.InvokeOnMainThreadAsync(() =>
        {
            if (_active is { } session)
            {
                session.Sheet.IsOpen = false;
            }
        });
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MobileSheetService_PresentAsync")]
    private Task PresentAsync(
        string title,
        FaGlyph? titleIcon,
        double maxHeightFraction,
        Func<MobileSheetHost, Func<Task>, Action?> build,
        CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            return Task.CompletedTask;
        }

        return MainThread.InvokeOnMainThreadAsync(() =>
        {
            try
            {
                if (_active is { } existing)
                {
                    CleanupSession(existing);
                }

                var layout = ResolveHostLayout();
                if (layout is null)
                {
                    InteractionLogger.Mark(
                        PlainString.From("MobileSheetService.PresentAsync"),
                        PlainString.From("NO_HOST_LAYOUT"));
                    return;
                }

                PluginBottomSheet? sheet = null;
                var closedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Func<Task> dismiss = async () =>
                {
                    if (sheet is null)
                    {
                        return;
                    }

                    await MainThread.InvokeOnMainThreadAsync(() => sheet.IsOpen = false);
                    try
                    {
                        await closedTcs.Task.WaitAsync(TimeSpan.FromMilliseconds(300), CancellationToken.None);
                    }
                    catch (TimeoutException)
                    {
                        // Sheet did not confirm close within 300ms — proceed with dismissal anyway.
                    }
                };

                var host = new MobileSheetHost(
                    title,
                    () =>
                    {
                        if (sheet is not null)
                        {
                            sheet.IsOpen = false;
                        }
                    },
                    titleIcon);

                var onClosed = build(host, dismiss);

                sheet = new PluginBottomSheet
                {
                    ShowHeader = false,
                    HasHandle = true,
                    IsModal = true,
                    IsCancelable = true,
                    IsDraggable = true,
                    SizeMode = BottomSheetSizeMode.FitToContent,
                    CornerRadius = 20,
                    Padding = 0,
                    InputTransparent = true,
                    BackgroundColor = ThemeTokens.SurfaceCard,
                    WindowBackgroundColor = ThemeTokens.Scrim,
                    Content = new PluginBottomSheetContent { Content = host },
                };
                sheet.SetDynamicResource(VisualElement.BackgroundColorProperty, ThemeTokenKeys.SurfaceCard);

                SheetInsets.ApplyMaxHeight(sheet, maxHeightFraction);

                // FitToContent + native MaxHeight leaves the body's Auto grid row unconstrained:
                // the ScrollView measures at full content height and the sheet clips the overflow,
                // leaving zero scroll range. Cap the scroll viewport to the sheet's max height
                // minus header/footer chrome so overflowing content actually scrolls.
                var display = DeviceDisplay.Current.MainDisplayInfo;
                var maxSheetHeight = maxHeightFraction * display.Height / display.Density;
                host.BodyScroll.MaximumHeightRequest = Math.Max(200, maxSheetHeight - 185);
                host.AttachInsets(target => SheetInsets.ApplyBottomInsetPadding(sheet, target));

                Action onTokensChanged = () => sheet.Dispatcher.Dispatch(() =>
                {
                    sheet.BackgroundColor = ThemeTokens.SurfaceCard;
                    sheet.WindowBackgroundColor = ThemeTokens.Scrim;
                });
                ThemeTokens.TokensChanged += onTokensChanged;

                var session = new ActiveSheetSession(sheet, layout, onClosed, onTokensChanged);
                sheet.Closed += (_, _) =>
                {
                    closedTcs.TrySetResult();
                    CleanupSession(session);
                };

                _active = session;
                if (layout is Grid grid)
                {
                    Grid.SetRowSpan(sheet, Math.Max(1, grid.RowDefinitions.Count));
                    Grid.SetColumnSpan(sheet, Math.Max(1, grid.ColumnDefinitions.Count));
                }

                layout.Children.Add(sheet);
                sheet.Dispatcher.Dispatch(() =>
                {
                    if (ReferenceEquals(_active, session))
                    {
                        session.Sheet.IsOpen = true;
                    }
                });
            }
            catch (Exception ex)
            {
                InteractionLogger.Fault(PlainString.From("MobileSheetService.PresentAsync"), ex);
            }
        });
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MobileSheetService_CleanupSession")]
    private void CleanupSession(ActiveSheetSession session)
    {
        if (session.CleanedUp)
        {
            return;
        }

        session.CleanedUp = true;
        ThemeTokens.TokensChanged -= session.OnTokensChanged;
        if (ReferenceEquals(_active, session))
        {
            _active = null;
        }

        try
        {
            session.OnClosed?.Invoke();
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MobileSheetService.OnClosed"), ex);
        }

        try
        {
            session.ParentLayout.Children.Remove(session.Sheet);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MobileSheetService.RemoveHost"), ex);
        }
    }

    private static Layout? ResolveHostLayout()
    {
        Page? page = Shell.Current?.CurrentPage
            ?? Application.Current?.Windows.FirstOrDefault()?.Page;

        if (page is NavigationPage navPage)
        {
            page = navPage.CurrentPage;
        }

        if (page is ContentPage contentPage)
        {
            return UnwrapLayout(contentPage.Content);
        }

        return null;
    }

    private static Layout? UnwrapLayout(View? view) => view switch
    {
        Layout layout => layout,
        ContentView contentView => UnwrapLayout(contentView.Content),
        ScrollView scrollView => UnwrapLayout(scrollView.Content),
        _ => null,
    };

    private static AppActionButton BuildConfirmButton(string label, bool isPrimary, bool isDestructive, Action onTap)
    {
        var variant = !isPrimary
            ? AppButtonVariant.Secondary
            : isDestructive
                ? AppButtonVariant.Danger
                : AppButtonVariant.Primary;

        var button = new AppActionButton
        {
            Text = label,
            Variant = variant,
            HeightRequest = 48,
        };
        button.Clicked += (_, _) => onTap();
        SemanticProperties.SetDescription(button, label);
        return button;
    }

    private sealed class ActiveSheetSession(
        PluginBottomSheet sheet,
        Layout parentLayout,
        Action? onClosed,
        Action onTokensChanged)
    {
        public PluginBottomSheet Sheet { get; } = sheet;

        public Layout ParentLayout { get; } = parentLayout;

        public Action? OnClosed { get; } = onClosed;

        public Action OnTokensChanged { get; } = onTokensChanged;

        public bool CleanedUp { get; set; }
    }
}

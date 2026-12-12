using System.IO;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.ApplicationModel;
using MostaqlK.Features.Onboarding.Views;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Services;
using MostaqlK.Services.Onboarding;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK;

public partial class App : Application
{
    // Window-chrome sizing constants (WinUI caption height/frame inset) used to live here as
    // Windows-only literals - moved to Platforms/Windows/AppWindowMetrics.cs since Android/iOS
    // windows are always fullscreen and have no equivalent concept (see
    // cross-platform-ui-conventions.md, Mechanism 1). CreateWindow/CreateMainWindow below add
    // AppWindowMetrics.ChromeHeight only under #if WINDOWS.

    public static bool IsSilentStart { get; set; }

#pragma warning disable S2930 // App-lifetime CTS: disposing while draining pipeline tasks risk ObjectDisposedException on late token registrations; process exit reclaims it.
    private readonly CancellationTokenSource _pipelineCts = new();
#pragma warning restore S2930
    private readonly IServiceProvider _services;
    private readonly PlainBool _explicitlySeededThisLaunch;
    private int _pipelineStartedFlag;
    private Window? _onboardingWindow;
    private PlainBool _mainWindowOpened;

    public App(IServiceProvider services)
    {
        _services = services;
        InitializeComponent();

        // v3 parity harness (tools/v3_parity.py): --skip-onboarding latches the completion
        // preference before CreateWindow decides which window to open, and --parity-state
        // pre-seeds the pipeline panel's persisted collapse state. Both are no-ops when absent.
        var startupArgs = Environment.GetCommandLineArgs();
        var startupArgsPlain = startupArgs.Select(static arg => PlainString.From(arg)).ToArray();
        if (MostaqlK.Services.ParityLaunchFlags.HasSkipOnboarding(startupArgsPlain).Value)
        {
            Microsoft.Maui.Storage.Preferences.Set(
                MostaqlK.Services.Onboarding.OnboardingStateService.CompletionPreferenceKey.ToString(), true);
        }

        MostaqlK.Services.ParityLaunchFlags.ApplyPipelinePanelState(startupArgsPlain);

        services.GetRequiredService<OnboardingStateService>().Completed += OnboardingCompleted;
        services.GetRequiredService<OnboardingStateService>().ApplySavedQuery();

        // Windows-specific style overrides (BasedOn AppButtonBase, etc.) are merged only on the
        // Windows target framework, per Mechanism 1 in cross-platform-ui-conventions.md. Built in
        // code (not via a dynamically-loaded XAML file) because `ResourceDictionary.Source` runtime
        // resolution is not supported under this project's SourceGen XAML inflator and was causing
        // an unhandled native crash on startup before any window could appear.
#if WINDOWS
		MostaqlK.Platforms.Windows.AppWindowMetrics.ApplyButtonStyleOverrides(Resources);
#endif

        // TODO(RTL): the Arabic-first FlowDirection switch (dir="rtl" in the mockups) hooks in here,
        // e.g. `MainPage.FlowDirection = FlowDirection.RightToLeft;` once the window/root view exists.

        // Apply the persisted dark-mode preference eagerly at startup. SettingsViewModel is
        // registered Transient and only constructed when the Settings page is opened, so without
        // this, UserAppTheme stays Unspecified and the app follows the OS theme.
        // A `--theme=light|dark` startup argument overrides the stored preference so each page can be
        // captured deterministically in both themes during design-parity verification.
        // If no preference has been explicitly set, it defaults to matching system (AppTheme.Unspecified).
        var settings = services.GetRequiredService<MostaqlK.Core.Sources.ISettingsRepository>();
        PlainBool? storedIsDarkMode = settings.ContainsGlobal(MostaqlK.Core.Sources.SettingsKeys.IsDarkMode).Value
            ? PlainBool.From(settings.GetGlobal(MostaqlK.Core.Sources.SettingsKeys.IsDarkMode, false))
            : null;
        UserAppTheme = StartupNavigation.ResolveTheme(Environment.GetCommandLineArgs(), storedIsDarkMode);

        // v3 morph persistence: restore the source the UI projects, honoring the
        // "تذكر آخر منصة مفتوحة" setting (SettingsKeys.RememberLastSource, shipped in dev24; the
        // deferred parent follow-up is wired here in dev30). Absent ⇒ default ON, so behavior is
        // identical to every previous build unless the user switched the toggle off — then the
        // stored ActiveSource is ignored and the default source is projected. A v3 parity launch
        // can still pin the identity for THIS run with an explicit `--source-id=` (the same
        // argument the details route already uses); the flag outranks both preference states.
        var storedActiveSource = settings.GetGlobal(MostaqlK.Core.Sources.SettingsKeys.RememberLastSource, true)
            ? settings.GetGlobal(MostaqlK.Core.Sources.SettingsKeys.ActiveSource, (string?)null)
            : null;
        var explicitStartupSource = startupArgs
            .FirstOrDefault(arg => arg.StartsWith("--source-id=", StringComparison.OrdinalIgnoreCase))?["--source-id=".Length..];
        var requestedSource = !string.IsNullOrWhiteSpace(explicitStartupSource) ? explicitStartupSource : storedActiveSource;
        if (MostaqlK.Types.Brands.SourceId.TryFrom(PlainString.From(requestedSource), out var activeSource)
            && activeSource != MostaqlK.Types.Brands.SourceId.LegacyDefaultSource)
        {
            // Same order as the rail's SwitchTo: status facade first, then the brand palette.
            services.GetRequiredService<MostaqlK.Services.GlobalAppStatusService>()
                .SetActiveProjection(activeSource);
            services.GetRequiredService<MostaqlK.UI.DesignSystem.BrandTokens.IBrandTokenProvider>()
                .SwapTo(activeSource);
        }

        // System/Platform split: the values that moved out of a platform's container into the system's
        // are copied across exactly once, HERE — before the pipeline starts, before the notification
        // grouper is seeded, and before any settings page reads them. A global read has no fall-through
        // into a container, so without this an upgraded install would answer every moved row with its
        // default and leave what the user actually set sitting unread in a platform container.
        if (MostaqlK.Features.Settings.SettingsScopeHarvest.ShouldRun(settings).Value)
        {
            var harvestActive = MostaqlK.Types.Brands.SourceId.TryFrom(PlainString.From(requestedSource), out var harvestSource)
                ? harvestSource
                : MostaqlK.Types.Brands.SourceId.LegacyDefaultSource;
            var moved = MostaqlK.Features.Settings.SettingsScopeHarvest.Run(
                settings,
                harvestActive,
                services.GetRequiredService<MostaqlK.Core.Sources.SourceRegistry>()
                    .All.Select(descriptor => descriptor.Id).ToList());

            if (moved.Count > 0)
            {
                MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("App.Startup.SettingsScopeHarvest"), PlainString.From("A"), new { moved = string.Join(",", moved) });
            }
        }

        // B1b brand palette: seed the app-level DynamicResource keys (Brand/BrandInk/BrandSoft/
        // OnBrand/BrandLink) from the provider projection of the theme + source restored just
        // above, and keep them mutated in place on every later TokensSwapped / theme flip. This
        // runs before any window exists, so pages never paint against an empty palette.
        MostaqlK.UI.DesignSystem.BrandTokens.BrandPalette.Initialize(this, services);

        // Theme-only neutral tokens: writes the full SemanticToken table (colors + SolidColorBrush
        // twins) into the root dictionary and rewrites it on every RequestedThemeChanged. Same
        // startup contract as the brand palette - before any window exists, so no control ever
        // applies a style against a missing key.
        MostaqlK.UI.DesignSystem.Tokens.ThemeTokens.Initialize(this);

#if WINDOWS
		// FIX ("not a single notification, ever since day one"): AUMID + Start Menu shortcut +
		// AppNotificationManager COM registration used to happen lazily, only the first time a
		// toast was actually sent (WindowsToastSender.EnsureRegistered, called from a background
		// worker thread possibly minutes after launch, per NotificationGrouper's default
		// EndOfMinute buffering). Registering here instead - as early as possible in the app's
		// own startup, well before any polling/enrichment work begins - matches Microsoft's
		// documented app-notifications flow (register before the app can process its own
		// activation args) and removes the "first toast of the whole app's life" race entirely.
		MostaqlK.Infrastructure.Notifications.WindowsToastSender.EnsureRegisteredEagerly();
#endif

        // `--seed-design-data` replaces the local store with the dataset the MVP mockups are drawn
        // against and latches `design_parity_mode` on; `--seed-design-data=off` clears the latch and
        // restores live polling. Seeding is awaited inline (a couple of local SQLite writes) so the
        // feed's first `LoadAsync` cannot observe a half-seeded store.
        var designDataMode = ApplyDesignDataArgument(services, Environment.GetCommandLineArgs());

        // FIX (design_parity_mode persistence trap): the pipeline must NEVER be permanently
        // disabled just because a *previous* launch happened to pass --seed-design-data. Only the
        // CURRENT launch's explicit request (this run's argv) is allowed to keep the pipeline
        // offline; a stale persisted preference from a prior run is informational only (surfaced to
        // the UI/log) and must not silently strand the shipped app on frozen seed data forever.
        _explicitlySeededThisLaunch = PlainBool.From(DesignDataSeeder.ParseArguments(
            Environment.GetCommandLineArgs().Select(static arg => PlainString.From(arg)).ToArray())?.Value == true);

        MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("App.Startup.DesignParityMode"), PlainString.From(_explicitlySeededThisLaunch.Value ? "A" : "B"), new { designDataMode = designDataMode.Value, _explicitlySeededThisLaunch = _explicitlySeededThisLaunch.Value });

        // DEFERRED STARTUP PIPELINE:
        // Background polling and enrichment loops are no longer triggered immediately in the
        // App constructor during window creation and XAML inflation. Starting immediate HTTP
        // scraping and worker threads concurrently with WinUI window layout can saturate the
        // thread pool and cause noticeable splash screen hanging.
        // Instead, pipeline start is deferred until MainWindowPage.OnAppearing finishes its initial
        // render (or onboarding completes), with a fail-safe background timer fallback.
        var onboardingStateService = services.GetRequiredService<OnboardingStateService>();
        onboardingStateService.Completed += (_, _) =>
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(300, _pipelineCts.Token);
                EnsurePipelineStarted();
            }, _pipelineCts.Token);
        };

        // Fail-safe fallback: ensure pipeline eventually starts after 4 seconds even if
        // window OnAppearing was not invoked (e.g. headless/test execution mode).
        _ = Task.Run(async () =>
        {
            await Task.Delay(4000, _pipelineCts.Token);
            EnsurePipelineStarted();
        }, _pipelineCts.Token);

        HandleDebugJsonArgument(services, Environment.GetCommandLineArgs());
    }

    /// <summary>
    /// Thread-safe, idempotent entry point to kick off background pipeline processing.
    /// Can be called as soon as the main window has loaded its initial view.
    /// </summary>
    public void EnsurePipelineStarted()
    {
        if (Interlocked.Exchange(ref _pipelineStartedFlag, 1) == 1)
        {
            return;
        }

        var onboardingStateService = _services.GetRequiredService<OnboardingStateService>();
        if (!onboardingStateService.IsCompleted.Value)
        {
            // Reset flag so it will start when onboarding completes
            Interlocked.Exchange(ref _pipelineStartedFlag, 0);
            return;
        }

        StartPipeline(_services, _explicitlySeededThisLaunch);
    }

    /// <summary>
    /// Starts every source pipeline's Poll Service + Worker Pool background loops. Only THIS
    /// launch's explicit --seed-design-data argument keeps the pipeline offline — a persisted
    /// preference from a previous run can no longer do so (see fix note above
    /// <c>explicitlySeededThisLaunch</c>). The persisted interval/pause state and the thread-pool
    /// start-up rule (the whole-window-freeze FIX) now live in
    /// <c>SourcePipelineOrchestrator.StartAll</c>.
    /// </summary>
    private void StartPipeline(IServiceProvider services, PlainBool explicitlySeededThisLaunch)
    {
        if (!explicitlySeededThisLaunch.Value)
        {
            services.GetRequiredService<SourcePipelineOrchestrator>().StartAll(_pipelineCts.Token);
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("App.Startup.PipelineStarted"), PlainString.From("A"));
        }
        else
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("App.Startup.PipelineSkipped"), PlainString.From("B"));
        }
    }

    private void HandleDebugJsonArgument(IServiceProvider services, string[] args)
    {
#if DEBUG
        if (!args.Contains("--debug-via-json")) return;

        _ = Task.Run(async () =>
        {
            // Wait for 30 seconds to allow polling and enrichment to happen.
            await Task.Delay(30000, _pipelineCts.Token);

            var projectRepo = services.GetRequiredService<IProjectRepository>();
            var ownerRepo = services.GetRequiredService<IOwnerRepository>();

            var projectsResult = await projectRepo.GetAllDetailsAsync(_pipelineCts.Token);
            var ownersResult = await ownerRepo.GetAllAsync(_pipelineCts.Token);

            if (projectsResult.IsOk.Value && ownersResult.IsOk.Value)
            {
                var exportData = new
                {
                    ExportedAt = DateTimeOffset.UtcNow,
                    Projects = projectsResult.Value,
                    Owners = ownersResult.Value
                };

                var json = System.Text.Json.JsonSerializer.Serialize(exportData, new System.Text.Json.JsonSerializerOptions
                {
                    WriteIndented = true
                });

                var scratchPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "scratch");
                if (!Directory.Exists(scratchPath)) Directory.CreateDirectory(scratchPath);

                var filePath = FilePathBrand.From(PlainString.From(Path.Combine(scratchPath, "exported_data.json")));
                await File.WriteAllTextAsync(filePath.Primitive.Value, json, _pipelineCts.Token);

                MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("App.Debug.JsonExported"), PlainString.From("A"), new { filePath = filePath.Primitive.Value });
            }

            // Shutdown the app after export.
            MainThread.BeginInvokeOnMainThread(() =>
            {
                Application.Current?.Quit();
            });
        }, _pipelineCts.Token);
#endif
    }

    /// <summary>
    /// Handles the <c>--seed-design-data[=off]</c> startup argument and returns whether the app is
    /// currently running against seeded design-parity data (this launch's request if provided,
    /// otherwise the persisted preference — for display/logging purposes only; see the
    /// <c>explicitlySeededThisLaunch</c> check in the constructor for the actual pipeline gate).
    /// <c>--seed-design-data=off</c> now also purges any leftover seed-shaped rows through
    /// <see cref="DesignDataSeeder.PurgeSeededRowsAsync"/>, so turning the flag off on a store that
    /// was previously mixed with seed data actually leaves it clean instead of merely flipping the
    /// preference back off.
    /// </summary>
    private static PlainBool ApplyDesignDataArgument(IServiceProvider services, string[] args)
    {
        var argsPlain = args.Select(static arg => PlainString.From(arg)).ToArray();
        var requested = DesignDataSeeder.ParseArguments(argsPlain);
        if (requested is null)
        {
            return PlainBool.From(Microsoft.Maui.Storage.Preferences.Get(DesignDataSeeder.PreferenceKey, false));
        }

        var seeder = services.GetRequiredService<DesignDataSeeder>();
        if (requested.Value.Value)
        {
            var mode = DesignDataSeeder.ParseSeedMode(argsPlain) ?? DesignDataSeeder.SeedMode.Mvp;
#pragma warning disable VSTHRD002 // Design-data seeding must finish synchronously before the main window opens.
            var seedResult = seeder.SeedAsync(mode, CancellationToken.None).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("App.Startup.DesignDataSeed"), PlainString.From(seedResult.IsOk.Value ? "A" : "B"), seedResult.IsOk.Value ? null : new { error = seedResult.Error.Code });
        }
        else
        {
#pragma warning disable VSTHRD002 // Design-data purge must finish synchronously before the main window opens.
            var purgeResult = seeder.PurgeSeededRowsAsync(CancellationToken.None).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("App.Startup.DesignDataPurge"), PlainString.From(purgeResult.IsOk.Value ? "A" : "B"), purgeResult.IsOk.Value ? new { purgedProjectRows = purgeResult.Value } : null);
        }

        Microsoft.Maui.Storage.Preferences.Set(DesignDataSeeder.PreferenceKey, requested.Value.Value);
        return requested.Value;
    }

    /// <summary>
    /// Stops the pipeline's background loops (Poll Service + Worker Pool) as soon as the window
    /// starts closing. Called from <see cref="MauiProgram"/>'s <c>OnClosed</c> lifecycle event.
    /// FIX (graceful shutdown, exit code -1073741189 / 0xC000027B on the X button): without this,
    /// those loops kept running on the thread pool after the native window/dispatcher was torn
    /// down, and their next attempt to marshal a property change onto the (now gone) UI dispatcher
    /// could fast-fail the whole process instead of exiting cleanly.
    /// </summary>
    internal void RequestPipelineShutdown()
    {
        if (!_pipelineCts.IsCancellationRequested)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("App.Shutdown.PipelineCancelled"), PlainString.From("A"));
            _pipelineCts.Cancel();
        }

        // One authoritative deferred-preference queue drains before the process goes away so the
        // next launch restores the truth for settings, filters, source morphs, and theme writes.
        try
        {
#pragma warning disable VSTHRD002, S8949 // Shutdown flush is deliberately bounded-synchronous; the process is already exiting.
            MostaqlK.Core.Platform.DeferredPreferences.FlushAsync().Wait(TimeSpan.FromMilliseconds(2000));
#pragma warning restore VSTHRD002, S8949
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Mark(PlainString.From("App.Shutdown.DeferredPrefsFlushFault"), PlainString.From("B"), new { error = ex.Message });
        }
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var onboarding = _services.GetRequiredService<OnboardingStateService>();
        if (!onboarding.IsCompleted.Value)
        {
            _onboardingWindow = new Window(_services.GetRequiredService<OnboardingPage>());
            var display = DeviceDisplay.MainDisplayInfo;
            var workWidth = display.Width / display.Density;
            var workHeight = display.Height / display.Density;
            var scale = Math.Clamp(Math.Min((workWidth - 48) / 920d, (workHeight - 96) / 720d), 0.65d, 1.25d);
            var onboardingWidth = Math.Round(920 * scale);
            var onboardingHeight = Math.Round(720 * scale);
#if WINDOWS
			onboardingHeight += MostaqlK.Platforms.Windows.AppWindowMetrics.ChromeHeight;
#endif
            _onboardingWindow.Width = onboardingWidth;
            _onboardingWindow.Height = onboardingHeight;
            _onboardingWindow.X = Math.Max(0, (workWidth - onboardingWidth) / 2);
            _onboardingWindow.Y = Math.Max(0, (workHeight - onboardingHeight) / 2);
            return _onboardingWindow;
        }

        return CreateMainWindow();
    }

    /// <summary>
    /// Invisible Win32 resize border per side, in device pixels (0 where there is no window frame).
    /// <c>Window.Width</c> addresses the whole frame, so a design viewport of exactly 1280 client
    /// pixels has to be requested as 1280 + 2× this inset.
    /// </summary>
#if WINDOWS
    private const int WindowFrameInsetX = MostaqlK.Platforms.Windows.AppWindowMetrics.FrameInset;
#else
    private const int WindowFrameInsetX = 0;
#endif

    private Window CreateMainWindow()
    {
        var window = new Window(new AppShell(StartupNavigation.FromArguments(Environment.GetCommandLineArgs())));

        // The mockups are authored against a fixed 1280x800 desktop viewport, so the window opens
        // sized so its *client* area is exactly that: `Window.Width`/`Height` on Windows cover the
        // whole frame, so the 32px caption band AND the 8px invisible resize border on each side
        // are added on top. (Measured: requesting 1280 produced a 1264px client, which the parity
        // harness then stretched back to 1280 — a 1.3% horizontal error that grew to 16px at the
        // right edge, i.e. exactly where the RTL text column lives.)
        // This keeps design-parity captures deterministic instead of depending on whatever size
        // the OS last remembered.
        var mainWidth = 1280 + (2 * WindowFrameInsetX);
        double mainHeight = 800;
#if WINDOWS
		mainHeight += MostaqlK.Platforms.Windows.AppWindowMetrics.ChromeHeight;
#endif
        window.Width = mainWidth;
        window.Height = mainHeight;

        var display = DeviceDisplay.MainDisplayInfo;
        var workWidth = display.Width / display.Density;
        var workHeight = display.Height / display.Density;
        window.X = Math.Max(0, (workWidth - mainWidth) / 2);
        window.Y = Math.Max(0, (workHeight - mainHeight) / 2);

        // Dev-only: --test-toast pushes one synthetic project through the real dispatcher once the app
        // has settled. It is the only way to prove the notification path resolves its own cache
        // directory and content root, which a harness that passes those paths in cannot show.
        // Inert in Release: NotificationProbe.IsRequested is the single gate.
        var probeArgs = Environment.GetCommandLineArgs().Select(static arg => PlainString.From(arg)).ToArray();
        if (NotificationProbe.IsRequested(probeArgs).Value)
        {
            var probeSource = NotificationProbe.RequestedSource(
                probeArgs,
                _services.GetRequiredService<GlobalAppStatusService>().ActiveSource);
            MostaqlK.Core.Sources.ISourceDescriptor? probeDescriptor = null;
            if (_services.GetService<MostaqlK.Core.Sources.SourceRegistry>() is { } registry)
            {
                registry.TryGet(probeSource, out probeDescriptor);
            }

            var probeDispatcher = _services.GetRequiredService<INotificationDispatcher>();
            var probeGrouper = _services.GetService<NotificationGrouper>();
            window.Dispatcher.DispatchDelayed(
                TimeSpan.FromSeconds(4),
                () => _ = NotificationProbe.RunAsync(probeDispatcher, probeGrouper, probeDescriptor, probeSource, CancellationToken.None));
        }

        return window;
    }

    internal bool IsOnboardingWindowPending => _onboardingWindow is not null && !_mainWindowOpened.Value;

    private void OnboardingCompleted(object? sender, EventArgs e)
    {
        if (_mainWindowOpened.Value)
        {
            return;
        }

        _mainWindowOpened = PlainBool.True;
        MainThread.BeginInvokeOnMainThread(() =>
        {
            // FIX (WinUI window swap crash 0xc000027b): instead of closing the onboarding window
            // and opening a new one (which triggers process shutdown in MAUI WinUI), we
            // REUSE the existing window and swap its root content.
            if (_onboardingWindow is { } window)
            {
                var shell = new AppShell(StartupNavigation.FromArguments(Environment.GetCommandLineArgs()));

                // Pre-size the window to the main shell's expected dimensions before swapping content
                var mainWidth = 1280 + (2 * WindowFrameInsetX);
                double swapHeight = 800;
#if WINDOWS
				swapHeight += MostaqlK.Platforms.Windows.AppWindowMetrics.ChromeHeight;
#endif
                window.Width = mainWidth;
                window.Height = swapHeight;

                var display = DeviceDisplay.MainDisplayInfo;
                var workWidth = display.Width / display.Density;
                var workHeight = display.Height / display.Density;
                window.X = Math.Max(0, (workWidth - mainWidth) / 2);
                window.Y = Math.Max(0, (workHeight - swapHeight) / 2);

                // Swap the content
                window.Page = shell;

#if WINDOWS
				if (window.Handler?.PlatformView is Microsoft.UI.Xaml.Window winUiWindow)
				{
					MostaqlK.Platforms.Windows.PlatformServiceRegistration.CenterOnScreen(winUiWindow);
				}
#endif
            }
            else
            {
                // Fallback if window was somehow not tracked
                var mainWindow = CreateMainWindow();
                OpenWindow(mainWindow);
            }
        });
    }
}

using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Settings;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Onboarding;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.DesignSystem.Tokens;
using MostaqlK.UI.PlatformComponents;

namespace MostaqlK;

/// <summary>
/// Mobile MAUI application host for Android and iOS. Initializes theme, active-source palette,
/// scoped settings, and the background source pipeline without any desktop windowing or tray state.
/// </summary>
public partial class App : Application
{
    // The pipeline CTS is intentionally swappable: window teardown must be able to cancel the
    // loops AND hand a fresh token to the next EnsurePipelineStarted, while an active
    // PollForegroundService keeps the SAME token alive so headless polling survives.
#pragma warning disable S2930 // App-lifetime CTS: process teardown reclaims it after RequestPipelineShutdown cancels.
    private readonly System.Threading.Lock _pipelineGate = new();
    private CancellationTokenSource _pipelineCts = new();
#pragma warning restore S2930
    private readonly IServiceProvider _services;
    private readonly AppLifecycleService _lifecycleService;
    private PlainBool _explicitlySeededThisLaunch;
    private MobileStartupNavigation? _startupNavigation;
    private int _pipelineStartedFlag;

    public App(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        InitializeComponent();

        _lifecycleService = services.GetRequiredService<AppLifecycleService>();

        // Visual-parity launch arguments: Android intent extras captured by MainActivity before
        // this constructor runs (MobileLaunchArgs); the process command line elsewhere.
        // MobileLaunchArgs.Args is always empty in Release builds.
        var startupArgs = GetStartupArguments();

        // `--skip-onboarding` latches the completion preference before CreateWindow decides
        // whether to push the welcome wizard — the parity harness's obstacle bypass. Accepts both
        // the bare flag (desktop argv) and `--skip-onboarding=<anything>` (intent-extra flattening).
        if (startupArgs.Any(static arg =>
                arg.Value.Equals(ParityLaunchFlags.SkipOnboardingArgument, StringComparison.OrdinalIgnoreCase)
                || arg.Value.StartsWith(ParityLaunchFlags.SkipOnboardingArgument + "=", StringComparison.OrdinalIgnoreCase)))
        {
            Microsoft.Maui.Storage.Preferences.Set(
                OnboardingStateService.CompletionPreferenceKey.ToString(), true);
        }

        _startupNavigation = MobileStartupNavigation.FromArguments(startupArgs);
        MobileLaunchArgs.WarmStartRequested += OnWarmStartRequested;

        // Mirror the desktop background hardening (PlatformServiceRegistration.InstallBackgroundCrashHardening):
        // backgrounding suspends ambient motion and is stamped into the process heartbeat; the OS
        // reduce-motion setting is now resolved per-platform (MotionPreferences.Android/iOS).
        MotionPreferences.IsAmbientMotionSuspended = _lifecycleService.IsInBackground.Value;
        _lifecycleService.IsInBackgroundChanged += isInBackground =>
        {
            MotionPreferences.IsAmbientMotionSuspended = isInBackground.Value;
            ProcessHeartbeat.Mark(PlainString.From(isInBackground.Value ? "to-background" : "to-foreground"));
            try
            {
                Sentry.SentrySdk.AddBreadcrumb(isInBackground.Value ? "App backgrounded" : "App foregrounded", "app.lifecycle");
            }
            catch (Exception ex)
            {
                InteractionLogger.Fault(PlainString.From("MobileApp.Lifecycle.SentryBreadcrumbFault"), ex);
            }
        };

        ProcessHeartbeat.Start(() =>
            PlainString.From(_lifecycleService.IsInBackground.Value ? "bg=1" : "bg=0"));

        CrashReporter.CheckAndReportPreviousCrashes();

        var onboardingStateService = services.GetRequiredService<OnboardingStateService>();
        onboardingStateService.Completed += OnOnboardingCompleted;
        onboardingStateService.ApplySavedQuery();

        var settings = services.GetRequiredService<ISettingsRepository>();
        PlainBool? storedIsDarkMode = settings.ContainsGlobal(SettingsKeys.IsDarkMode).Value
            ? PlainBool.From(settings.GetGlobal(SettingsKeys.IsDarkMode, false))
            : null;
        // `--theme=light|dark` overrides the stored preference so parity captures are deterministic.
        UserAppTheme = MobileStartupNavigation.ResolveTheme(startupArgs, storedIsDarkMode);

        // An explicit `--source-id=` pins the active source for THIS launch (same contract as
        // desktop); it outranks both the remembered-source preference and the stored value —
        // including the default source, which must morph BACK when a previous launch left a
        // non-default source active.
        var explicitStartupSource = startupArgs
            .Select(static arg => arg.Value)
            .FirstOrDefault(static arg => arg.StartsWith("--source-id=", StringComparison.OrdinalIgnoreCase))?["--source-id=".Length..];
        var activeSourceRaw = !string.IsNullOrWhiteSpace(explicitStartupSource)
            ? explicitStartupSource
            : settings.GetGlobal(SettingsKeys.RememberLastSource, true)
                ? settings.GetGlobal(SettingsKeys.ActiveSource, (string?)null)
                : null;
        if (SourceId.TryFrom(PlainString.From(activeSourceRaw), out var activeSource)
            && (!string.IsNullOrWhiteSpace(explicitStartupSource) || activeSource != SourceId.LegacyDefaultSource))
        {
            services.GetRequiredService<GlobalAppStatusService>().SetActiveProjection(activeSource);
            services.GetRequiredService<IBrandTokenProvider>().SwapTo(activeSource);
        }

        // SettingsScopeHarvest runs in MauiProgram.CreateMauiApp before the orchestrator and
        // its singleton consumers resolve — running it here would be too late (and is
        // idempotent anyway via its marker key).

        BrandPalette.Initialize(this, services);
        ThemeTokens.Initialize(this);

        // Debug-only Android intent seed hook (no-op in Release and non-Android builds).
        ApplyPlatformDebugSeed(ref _explicitlySeededThisLaunch);

        // Fail-safe fallback so background polling starts after initial shell inflation.
        var fallbackCts = PipelineCts;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(4000, fallbackCts.Token);
                EnsurePipelineStarted();
            }
            catch (OperationCanceledException)
            {
                // App shutting down before fallback delay elapsed.
            }
        }, fallbackCts.Token);
    }

    /// <summary>
    /// Thread-safe, idempotent entry point to start background source pipelines once onboarding is complete.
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
            Interlocked.Exchange(ref _pipelineStartedFlag, 0);
            return;
        }

        if (!_explicitlySeededThisLaunch.Value)
        {
            _services.GetRequiredService<SourcePipelineOrchestrator>().StartAll(PipelineToken);
            // Warm the read model for EVERY source so HomePage/badges paint real persisted
            // counts on frame 1 — not only after the first poll cycle lands (reactive plan R0.3).
            _services.GetRequiredService<PipelineStoreBridge>().WarmAllSources();
            // Foreground launches must be notify-eligible: without this, IsReadyToNotify stayed
            // false forever and AndroidNotificationSender dropped 100% of OS notifications.
            _lifecycleService.IsReadyToNotify = PlainBool.True;
            InteractionLogger.Mark(PlainString.From("MobileApp.Startup.PipelineStarted"), PlainString.From("A"));
            _ = MostaqlK.Services.LocalProfilePreferenceMigrator.RunAsync(_services, CancellationToken.None);
        }
        else
        {
            InteractionLogger.Mark(PlainString.From("MobileApp.Startup.PipelineSkipped"), PlainString.From("B"));
        }

        OnAfterPipelineStarted();
    }

    /// <summary>
    /// Platform hook invoked during startup to honor Debug-only design-data seeding.
    /// Implemented in <c>Platforms/Android/App.Android.cs</c> / <c>Platforms/iOS/App.iOS.cs</c>.
    /// </summary>
    partial void ApplyPlatformDebugSeed(ref PlainBool explicitlySeeded);

    /// <summary>
    /// Platform hook invoked after background source pipelines start (e.g., Android foreground keep-alive).
    /// </summary>
    partial void OnAfterPipelineStarted();

    /// <summary>
    /// Platform hook that applies parity launch arguments captured after the constructor ran
    /// (Android intent extras via <see cref="MobileLaunchArgs"/>). Implemented per-platform;
    /// always a no-op in Release builds because <see cref="MobileLaunchArgs.Args"/> is empty.
    /// </summary>
    partial void ApplyPlatformLaunchArguments(IReadOnlyList<PlainString> args);

    /// <summary>
    /// Warm-start parity launch (<c>OnNewIntent</c>): re-navigate the running shell to the
    /// requested page. No-op before the shell exists (cold start handles it in OnLoaded) and
    /// never fires in Release builds (the event is only raised by the DEBUG capture path).
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "App.xaml_OnWarmStartRequested")]
    private static void OnWarmStartRequested()
    {
        var navigation = MobileStartupNavigation.FromArguments(MobileLaunchArgs.Args);
        if (navigation.DefaultPage == MobileStartupPage.None || Shell.Current is not AppShell shell)
        {
            return;
        }

        _ = shell.NavigateToStartupPageAsync(navigation);
    }

    /// <summary>
    /// Launch arguments for this process: allowlisted parity extras flattened by
    /// <see cref="MobileLaunchArgs"/> (DEBUG builds only — empty in Release), the raw command
    /// line on every other target.
    /// </summary>
    private static IReadOnlyList<PlainString> GetStartupArguments()
    {
        var launchArgs = MobileLaunchArgs.Args;
        if (launchArgs.Count > 0)
        {
            return launchArgs;
        }

        return Environment.GetCommandLineArgs().Select(static arg => PlainString.From(arg)).ToArray();
    }

    /// <summary>Current pipeline cancellation source, captured under the gate so callers never race a swap.</summary>
    private CancellationTokenSource PipelineCts
    {
        get { lock (_pipelineGate) { return _pipelineCts; } }
    }

    private CancellationToken PipelineToken => PipelineCts.Token;

    /// <summary>
    /// True while the persistent foreground service legitimately owns the pipeline loops:
    /// window teardown must NOT cancel them in that case (the service keeps the process —
    /// and therefore the loops — alive in the background).
    /// </summary>
    private bool IsBackgroundServiceOwningLoops()
    {
        var controller = _services.GetService<MostaqlK.Services.Background.IMobileBackgroundPollController>();
        if (controller is null
            || controller.ActiveMode != MostaqlK.Services.Background.MobileBackgroundMode.SideloadPersistent
            || controller.IsUserStopped.Value)
        {
            return false;
        }

        var orchestrator = _services.GetService<SourcePipelineOrchestrator>();
        return orchestrator?.All.Any(static pipeline =>
            pipeline.Poll is { IsPaused.Value: false, PlatformEnabled.Value: true }) == true;
    }

    /// <summary>
    /// Cancels background pipeline loops and flushes deferred preferences before shutdown.
    /// When a persistent background service owns the loops the token is left alone; otherwise
    /// the CTS is canceled AND replaced so a later EnsurePipelineStarted restarts cleanly.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "App.xaml_RequestPipelineShutdown")]
    internal void RequestPipelineShutdown()
    {
        try
        {
#pragma warning disable VSTHRD002, S8949 // Bounded synchronous flush on process sleep/exit.
            DeferredPreferences.FlushAsync().Wait(TimeSpan.FromMilliseconds(2000));
#pragma warning restore VSTHRD002, S8949
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MobileApp.Shutdown.DeferredPrefsFlushFault"), ex);
        }

        if (IsBackgroundServiceOwningLoops())
        {
            InteractionLogger.Mark(PlainString.From("MobileApp.Shutdown.PipelineKeptForBackgroundService"), PlainString.From("A"));
            return;
        }

        lock (_pipelineGate)
        {
            if (!_pipelineCts.IsCancellationRequested)
            {
                InteractionLogger.Mark(PlainString.From("MobileApp.Shutdown.PipelineCancelled"), PlainString.From("A"));
                _pipelineCts.Cancel();
            }

            // Reset so a subsequent CreateWindow / EnsurePipelineStarted can restart the loops
            // on a fresh token instead of observing the permanently-canceled old one.
            _pipelineCts = new CancellationTokenSource();
            Interlocked.Exchange(ref _pipelineStartedFlag, 0);
        }
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        ApplyPlatformDebugSeed(ref _explicitlySeededThisLaunch);

        // Parity args land here as a fallback pass as well: the intent extras are only
        // visible after MainActivity.OnCreate captured them, which precedes this call.
        // No-op on iOS and in Release builds (MobileLaunchArgs.Args is empty there).
        ApplyPlatformLaunchArguments(MobileLaunchArgs.Args);

        var onboarding = _services.GetRequiredService<OnboardingStateService>();
        var showWelcome = !onboarding.IsCompleted.Value;
        var window = new Window(new AppShell(showWelcome, _startupNavigation));
        window.Destroying += (_, _) => RequestPipelineShutdown();
        return window;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "App.xaml_OnSleep")]
    protected override void OnSleep()
    {
        base.OnSleep();
        _lifecycleService.IsInBackground = PlainBool.True;
        // Backgrounding a completed install must be notify-eligible (matches Desktop's
        // MainWindowPage behavior); before onboarding finishes there is nothing to notify about.
        if (_services.GetRequiredService<OnboardingStateService>().IsCompleted.Value)
        {
            _lifecycleService.IsReadyToNotify = PlainBool.True;
        }
        try
        {
#pragma warning disable VSTHRD002, S8949 // Bounded flush when the OS backgrounds the mobile process.
            DeferredPreferences.FlushAsync().Wait(TimeSpan.FromMilliseconds(1500));
#pragma warning restore VSTHRD002, S8949
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MobileApp.OnSleep.DeferredPrefsFlushFault"), ex);
        }
    }

    protected override void OnResume()
    {
        base.OnResume();
        _lifecycleService.IsInBackground = PlainBool.False;
    }

    /// <summary>
    /// Contextual POST_NOTIFICATIONS / UNUserNotificationCenter prompt fired once onboarding
    /// completes — the earliest moment the user has context for why the app wants alerts.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "App.RequestNotificationPermissionIfNeededAsync")]
    private async Task RequestNotificationPermissionIfNeededAsync()
    {
        try
        {
            var permission = _services.GetService<MostaqlK.Services.Background.INotificationPermissionService>();
            if (permission is not null && !permission.IsGranted.Value)
            {
                _ = await permission.RequestAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MobileApp.NotificationPermission.RequestFault"), ex);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Ignored, Label = "App.xaml_OnOnboardingCompleted")]
    private void OnOnboardingCompleted(object? sender, EventArgs e)
    {
        var delayedCts = PipelineCts;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(300, delayedCts.Token);
                EnsurePipelineStarted();
                await RequestNotificationPermissionIfNeededAsync();
            }
            catch (OperationCanceledException)
            {
                // App shutting down before delayed start elapsed.
            }
        }, delayedCts.Token);
    }

}

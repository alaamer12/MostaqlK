using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Settings;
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
#pragma warning disable S2930 // App-lifetime CTS: process teardown reclaims it after RequestPipelineShutdown cancels.
    private readonly CancellationTokenSource _pipelineCts = new();
#pragma warning restore S2930
    private readonly IServiceProvider _services;
    private readonly AppLifecycleService _lifecycleService;
    private int _pipelineStartedFlag;

    public App(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        InitializeComponent();

        _lifecycleService = services.GetRequiredService<AppLifecycleService>();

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
        UserAppTheme = ResolveStoredTheme(settings);

        var activeSourceRaw = settings.GetGlobal(SettingsKeys.RememberLastSource, true)
            ? settings.GetGlobal(SettingsKeys.ActiveSource, (string?)null)
            : null;
        if (SourceId.TryFrom(PlainString.From(activeSourceRaw), out var activeSource)
            && activeSource != SourceId.LegacyDefaultSource)
        {
            services.GetRequiredService<GlobalAppStatusService>().SetActiveProjection(activeSource);
            services.GetRequiredService<IBrandTokenProvider>().SwapTo(activeSource);
        }

        if (SettingsScopeHarvest.ShouldRun(settings).Value)
        {
            var harvestActive = SourceId.TryFrom(PlainString.From(activeSourceRaw), out var harvestSource)
                ? harvestSource
                : SourceId.LegacyDefaultSource;
            var moved = SettingsScopeHarvest.Run(
                settings,
                harvestActive,
                services.GetRequiredService<SourceRegistry>().All.Select(static descriptor => descriptor.Id).ToList());

            if (moved.Count > 0)
            {
                InteractionLogger.Mark(
                    PlainString.From("MobileApp.Startup.SettingsScopeHarvest"),
                    PlainString.From("A"),
                    new { moved = string.Join(",", moved) });
            }
        }

        BrandPalette.Initialize(this, services);
        ThemeTokens.Initialize(this);

        // Fail-safe fallback so background polling starts after initial shell inflation.
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(4000, _pipelineCts.Token);
                EnsurePipelineStarted();
            }
            catch (OperationCanceledException)
            {
                // App shutting down before fallback delay elapsed.
            }
        }, _pipelineCts.Token);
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

        _services.GetRequiredService<SourcePipelineOrchestrator>().StartAll(_pipelineCts.Token);
        InteractionLogger.Mark(PlainString.From("MobileApp.Startup.PipelineStarted"), PlainString.From("A"));
        OnAfterPipelineStarted();
    }

    /// <summary>
    /// Platform hook invoked after background source pipelines start (e.g., Android foreground keep-alive).
    /// </summary>
    partial void OnAfterPipelineStarted();

    /// <summary>
    /// Cancels background pipeline loops and flushes deferred preferences before shutdown.
    /// </summary>
    internal void RequestPipelineShutdown()
    {
        if (!_pipelineCts.IsCancellationRequested)
        {
            InteractionLogger.Mark(PlainString.From("MobileApp.Shutdown.PipelineCancelled"), PlainString.From("A"));
            _pipelineCts.Cancel();
        }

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
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var onboarding = _services.GetRequiredService<OnboardingStateService>();
        var showWelcome = !onboarding.IsCompleted.Value;
        var window = new Window(new AppShell(showWelcome));
        window.Destroying += (_, _) => RequestPipelineShutdown();
        return window;
    }

    protected override void OnSleep()
    {
        base.OnSleep();
        _lifecycleService.IsInBackground = PlainBool.True;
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

    private void OnOnboardingCompleted(object? sender, EventArgs e)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(300, _pipelineCts.Token);
                EnsurePipelineStarted();
            }
            catch (OperationCanceledException)
            {
                // App shutting down before delayed start elapsed.
            }
        }, _pipelineCts.Token);
    }

    private static AppTheme ResolveStoredTheme(ISettingsRepository settings)
    {
        if (!settings.ContainsGlobal(SettingsKeys.IsDarkMode).Value)
        {
            return AppTheme.Unspecified;
        }

        return settings.GetGlobal(SettingsKeys.IsDarkMode, false) ? AppTheme.Dark : AppTheme.Light;
    }
}

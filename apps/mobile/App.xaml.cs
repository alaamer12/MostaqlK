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
#pragma warning disable S2930 // App-lifetime CTS: process teardown reclaims it after RequestPipelineShutdown cancels.
    private readonly CancellationTokenSource _pipelineCts = new();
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
        var startupArgs = GetStartupArguments();
        var startupArgsPlain = startupArgs.Select(static arg => PlainString.From(arg)).ToArray();

        // `--skip-onboarding` latches the completion preference before CreateWindow decides
        // whether to push the welcome wizard — the parity harness's obstacle bypass. Accepts both
        // the bare flag (desktop argv) and `--skip-onboarding=<anything>` (intent-extra flattening).
        if (startupArgsPlain.Any(static arg =>
                arg.Value.Equals(ParityLaunchFlags.SkipOnboardingArgument, StringComparison.OrdinalIgnoreCase)
                || arg.Value.StartsWith(ParityLaunchFlags.SkipOnboardingArgument + "=", StringComparison.OrdinalIgnoreCase)))
        {
            Microsoft.Maui.Storage.Preferences.Set(
                OnboardingStateService.CompletionPreferenceKey.ToString(), true);
        }

        _startupNavigation = MobileStartupNavigation.FromArguments(startupArgs);
#if ANDROID
        MobileLaunchArgs.WarmStartRequested += OnWarmStartRequested;
#endif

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
        // desktop); it outranks both the remembered-source preference and the stored value.
        var explicitStartupSource = startupArgs
            .FirstOrDefault(arg => arg.StartsWith("--source-id=", StringComparison.OrdinalIgnoreCase))?["--source-id=".Length..];
        var activeSourceRaw = !string.IsNullOrWhiteSpace(explicitStartupSource)
            ? explicitStartupSource
            : settings.GetGlobal(SettingsKeys.RememberLastSource, true)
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

        // `--seed-design-data[=off|=v3]` replaces the local store with the dataset the mobile
        // mockups are drawn against and latches `design_parity_mode`; `=off` purges leftover
        // seed rows and restores live polling. Awaited inline so the feed's first load cannot
        // observe a half-seeded store (same contract as the desktop App).
        ApplyDesignDataArgument(services, startupArgs);

        // Only THIS launch's explicit --seed-design-data keeps the pipeline offline; a persisted
        // preference from a previous run must never strand the app on frozen seed data.
        _explicitlySeededThisLaunch = PlainBool.From(DesignDataSeeder.ParseArguments(startupArgsPlain)?.Value == true);

        InteractionLogger.Mark(
            PlainString.From("MobileApp.Startup.DesignParityMode"),
            PlainString.From(_explicitlySeededThisLaunch.Value ? "A" : "B"),
            new { _explicitlySeededThisLaunch = _explicitlySeededThisLaunch.Value });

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

        if (!_explicitlySeededThisLaunch.Value)
        {
            _services.GetRequiredService<SourcePipelineOrchestrator>().StartAll(_pipelineCts.Token);
            InteractionLogger.Mark(PlainString.From("MobileApp.Startup.PipelineStarted"), PlainString.From("A"));
        }
        else
        {
            InteractionLogger.Mark(PlainString.From("MobileApp.Startup.PipelineSkipped"), PlainString.From("B"));
        }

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
        // Android parity args land here, not in the ctor: MainApplication.CreateMauiApp builds
        // the App object at process start — before MainActivity exists — so intent extras only
        // become visible in MainActivity.OnCreate, which precedes this call (verified via
        // MobileLaunchArgs.Capture vs MobileAppShell.Ctor timestamps in the interaction log).
#if ANDROID
        if (MobileLaunchArgs.Args.Count > 0)
        {
            ApplyAndroidLaunchArguments(MobileLaunchArgs.Args.ToArray());
        }
#endif

        var onboarding = _services.GetRequiredService<OnboardingStateService>();
        var showWelcome = !onboarding.IsCompleted.Value;
        var window = new Window(new AppShell(showWelcome, _startupNavigation));
        window.Destroying += (_, _) => RequestPipelineShutdown();
        return window;
    }

#if ANDROID
    /// <summary>
    /// Applies the flattened intent-extra arguments captured by <see cref="MobileLaunchArgs"/>:
    /// onboarding bypass, theme override, source pin, design-data seeding, and startup-page
    /// navigation. Runs inside <see cref="CreateWindow"/> so every effect lands before the shell
    /// and its first tab page are constructed.
    /// </summary>
    private void ApplyAndroidLaunchArguments(string[] args)
    {
        var argsPlain = args.Select(static arg => PlainString.From(arg)).ToArray();

        if (argsPlain.Any(static arg =>
                arg.Value.Equals(ParityLaunchFlags.SkipOnboardingArgument, StringComparison.OrdinalIgnoreCase)
                || arg.Value.StartsWith(ParityLaunchFlags.SkipOnboardingArgument + "=", StringComparison.OrdinalIgnoreCase)))
        {
            Microsoft.Maui.Storage.Preferences.Set(
                OnboardingStateService.CompletionPreferenceKey.ToString(), true);
        }

        var settings = _services.GetRequiredService<ISettingsRepository>();
        PlainBool? storedIsDarkMode = settings.ContainsGlobal(SettingsKeys.IsDarkMode).Value
            ? PlainBool.From(settings.GetGlobal(SettingsKeys.IsDarkMode, false))
            : null;
        UserAppTheme = MobileStartupNavigation.ResolveTheme(args, storedIsDarkMode);

        var explicitStartupSource = args
            .FirstOrDefault(arg => arg.StartsWith("--source-id=", StringComparison.OrdinalIgnoreCase))?["--source-id=".Length..];
        if (!string.IsNullOrWhiteSpace(explicitStartupSource)
            && SourceId.TryFrom(PlainString.From(explicitStartupSource), out var pinnedSource)
            && pinnedSource != SourceId.LegacyDefaultSource)
        {
            _services.GetRequiredService<GlobalAppStatusService>().SetActiveProjection(pinnedSource);
            _services.GetRequiredService<IBrandTokenProvider>().SwapTo(pinnedSource);
        }

        ApplyDesignDataArgument(_services, args);
        _explicitlySeededThisLaunch = PlainBool.From(
            DesignDataSeeder.ParseArguments(argsPlain)?.Value == true);
        InteractionLogger.Mark(
            PlainString.From("MobileApp.Startup.DesignParityMode"),
            PlainString.From(_explicitlySeededThisLaunch.Value ? "A" : "B"),
            new { _explicitlySeededThisLaunch = _explicitlySeededThisLaunch.Value, via = "intent" });

        _startupNavigation = MobileStartupNavigation.FromArguments(args);
    }
#endif

    /// <summary>
    /// Launch arguments for this process: Android intent extras flattened by
    /// <see cref="MobileLaunchArgs"/> (captured pre-<c>base.OnCreate</c>), the raw command line
    /// on every other target.
    /// </summary>
    private static string[] GetStartupArguments()
    {
#if ANDROID
        return MobileLaunchArgs.Args.Count > 0
            ? MobileLaunchArgs.Args.ToArray()
            : Array.Empty<string>();
#else
        return Environment.GetCommandLineArgs();
#endif
    }

    /// <summary>
    /// Handles the <c>--seed-design-data[=off|=v3]</c> startup argument. Mirrors the desktop
    /// contract: seeding is awaited inline before the window opens; <c>=off</c> purges leftover
    /// seed-shaped rows; the persisted <see cref="DesignDataSeeder.PreferenceKey"/> is informational
    /// only — the pipeline gate keys off this launch's explicit argument.
    /// </summary>
    private void ApplyDesignDataArgument(IServiceProvider services, IReadOnlyList<string> args)
    {
        var argsPlain = args.Select(static arg => PlainString.From(arg)).ToArray();
        var requested = DesignDataSeeder.ParseArguments(argsPlain);
        if (requested is null)
        {
            return;
        }

        var seeder = services.GetRequiredService<DesignDataSeeder>();
        var mode = DesignDataSeeder.ParseSeedMode(argsPlain) ?? DesignDataSeeder.SeedMode.Mvp;
        if (requested.Value.Value)
        {
#pragma warning disable VSTHRD002 // Design-data seeding must finish synchronously before the shell opens.
            var seedResult = seeder.SeedAsync(mode, CancellationToken.None).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
            InteractionLogger.Mark(
                PlainString.From("MobileApp.Startup.DesignDataSeed"),
                PlainString.From(seedResult.IsOk.Value ? "A" : "B"),
                seedResult.IsOk.Value ? null : new { error = seedResult.Error.Code });
        }
        else
        {
#pragma warning disable VSTHRD002 // Design-data purge must finish synchronously before the shell opens.
            var purgeResult = seeder.PurgeSeededRowsAsync(CancellationToken.None).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
            InteractionLogger.Mark(
                PlainString.From("MobileApp.Startup.DesignDataPurge"),
                PlainString.From(purgeResult.IsOk.Value ? "A" : "B"),
                purgeResult.IsOk.Value ? new { purgedProjectRows = purgeResult.Value } : null);
        }

        // Persist the seeded mode name ("mvp"/"v3"/"v4") or "off" so surfaces can tell which
        // fixture era the store holds; previously only the enable bool was stored.
        Microsoft.Maui.Storage.Preferences.Set(
            DesignDataSeeder.PreferenceKey,
            requested.Value.Value ? mode.ToString().ToLowerInvariant() : "off");
    }

#if ANDROID
    /// <summary>
    /// Warm-start parity launch (<c>OnNewIntent</c>): re-navigate the running shell to the
    /// requested page. No-op before the shell exists (cold start handles it in OnLoaded).
    /// </summary>
    private void OnWarmStartRequested(IReadOnlyList<string> args)
    {
        var navigation = MobileStartupNavigation.FromArguments(args);
        if (navigation.DefaultPage == MobileStartupPage.None || Shell.Current is not AppShell shell)
        {
            return;
        }

        _ = shell.NavigateToStartupPageAsync(navigation);
    }
#endif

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

}

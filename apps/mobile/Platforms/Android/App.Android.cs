using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Platforms.Android;
using MostaqlK.Services;
using MostaqlK.Services.Background;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Onboarding;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;

namespace MostaqlK;

/// <summary>
/// Android-specific <see cref="App"/> lifecycle hooks.
/// </summary>
public partial class App
{
#if DEBUG
    private bool _debugSeedApplied;
#endif

    /// <summary>
    /// Applies the flattened parity intent-extra arguments captured by
    /// <see cref="MobileLaunchArgs"/>: onboarding bypass, theme override, source pin, and
    /// startup-page navigation. Runs inside <see cref="CreateWindow"/> so every effect lands
    /// before the shell and its first tab page are constructed. Compiled out in Release —
    /// <see cref="MobileLaunchArgs.Args"/> is always empty there.
    /// </summary>
    partial void ApplyPlatformLaunchArguments(IReadOnlyList<PlainString> args)
    {
#if DEBUG
        if (args.Count == 0)
        {
            return;
        }

        if (args.Any(static arg =>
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
            .Select(static arg => arg.Value)
            .FirstOrDefault(static arg => arg.StartsWith("--source-id=", StringComparison.OrdinalIgnoreCase))?["--source-id=".Length..];
        if (!string.IsNullOrWhiteSpace(explicitStartupSource)
            && SourceId.TryFrom(PlainString.From(explicitStartupSource), out var pinnedSource))
        {
            // An explicit pin applies to the default source too: --source-id=mostaql must morph
            // BACK when a previous launch left a non-default source active.
            _services.GetRequiredService<GlobalAppStatusService>().SetActiveProjection(pinnedSource);
            _services.GetRequiredService<IBrandTokenProvider>().SwapTo(pinnedSource);
        }

        _startupNavigation = MobileStartupNavigation.FromArguments(args);
#endif
    }

    partial void ApplyPlatformDebugSeed(ref PlainBool explicitlySeeded)
    {
#if DEBUG
        if (_debugSeedApplied || !DebugSeedHook.IsSeedRequested)
        {
            return;
        }

        _debugSeedApplied = true;
        var seedArg = string.IsNullOrWhiteSpace(DebugSeedHook.SeedValue)
            ? "--seed-design-data"
            : $"--seed-design-data={DebugSeedHook.SeedValue}";
        var argsPlain = new[] { PlainString.From(seedArg) };
        var requested = DesignDataSeeder.ParseArguments(argsPlain);
        if (requested is null)
        {
            return;
        }

        var seeder = _services.GetRequiredService<DesignDataSeeder>();
        if (requested.Value.Value)
        {
            var mode = DesignDataSeeder.ParseSeedMode(argsPlain) ?? DesignDataSeeder.SeedMode.Mvp;
#pragma warning disable VSTHRD002 // Debug-only seed completes before shell inflation.
            var seedResult = seeder.SeedAsync(mode, CancellationToken.None).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
            InteractionLogger.Mark(
                PlainString.From("MobileApp.Debug.DesignDataSeed"),
                PlainString.From(seedResult.IsOk.Value ? "A" : "B"));
        }
        else
        {
            // `--seed-design-data=off`: purge every seed-shaped row (matching the desktop host)
            // and clear the parity latch so live polling resumes.
#pragma warning disable VSTHRD002 // Debug-only purge completes before shell inflation.
            var purgeResult = seeder.PurgeSeededRowsAsync(CancellationToken.None).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
            InteractionLogger.Mark(
                PlainString.From("MobileApp.Debug.DesignDataPurge"),
                PlainString.From(purgeResult.IsOk.Value ? "A" : "B"));
        }

        Microsoft.Maui.Storage.Preferences.Set(DesignDataSeeder.PreferenceKey, requested.Value.Value);
        explicitlySeeded = requested.Value;
#endif
    }

    partial void OnAfterPipelineStarted()
    {
        _services.GetService<IMobileBackgroundPollController>()?.EnsureSynced();
    }
}

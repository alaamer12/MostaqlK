using Android.Content;
using Android.OS;
using Android.Provider;
using Microsoft.Maui.ApplicationModel;
using MostaqlK.Core;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Services.Background;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using AndroidUri = Android.Net.Uri;
using MostaqlK.Features.Flags;

namespace MostaqlK.Platforms.Android.Background;

/// <summary>
/// Android implementation of <see cref="IMobileBackgroundPollController"/> supporting both:
/// <list type="bullet">
/// <item><see cref="MobileBackgroundMode.SideloadPersistent"/> (active default): <c>specialUse</c> foreground service (<see cref="MostaqlK.Background.PollForegroundService"/>).</item>
/// <item><see cref="MobileBackgroundMode.StoreCompliant"/> (Google Play baseline): periodic <c>JobScheduler</c> (<see cref="MostaqlK.Background.PollJobService"/>).</item>
/// </list>
/// </summary>
public sealed class AndroidBackgroundPollController : IMobileBackgroundPollController
{
    private readonly ISettingsRepository? _settings;
    private readonly IMobileFeatureFacade? _mobileFeatures;
    private MobileBackgroundMode _activeMode;

    /// <summary>
    /// Initializes a new <see cref="AndroidBackgroundPollController"/> restoring any persisted mode preference.
    /// </summary>
    public AndroidBackgroundPollController(
        ISettingsRepository? settings = null,
        IMobileFeatureFacade? mobileFeatures = null)
    {
        _settings = settings;
        _mobileFeatures = mobileFeatures;
        _activeMode = LoadPersistedMode(settings);
    }

    /// <inheritdoc />
    public MobileBackgroundMode ActiveMode => _activeMode;

    /// <inheritdoc />
    public MobileBackgroundCapabilities Capabilities => MobileBackgroundCapabilities.Android;

    /// <inheritdoc />
    public PlainBool IsUserStopped =>
        PlainBool.From(_settings?.GetGlobal(SettingsKeys.MobileBackgroundUserStopped, false) ?? false);

    /// <inheritdoc />
    public PlainBool IsBatteryOptimizationIgnored
    {
        get
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(23) || Platform.AppContext is not { } context)
            {
                return PlainBool.True;
            }

            var powerManager = context.GetSystemService(Context.PowerService) as PowerManager;
            return PlainBool.From(powerManager?.IsIgnoringBatteryOptimizations(context.PackageName) ?? false);
        }
    }

    /// <inheritdoc />
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Mode switch failure surfaced as Result<PlainBool>.Err")]
    public Result<PlainBool> SetMode(MobileBackgroundMode mode)
    {
        try
        {
            _activeMode = mode;
            _settings?.SetGlobal(SettingsKeys.MobileBackgroundMode, mode.ToString());
            _settings?.SetGlobal(SettingsKeys.MobileBackgroundUserStopped, false);
            return EnsureSynced();
        }
        catch (Exception ex) when (ex is not System.OperationCanceledException)
        {
            InteractionLogger.Fault(PlainString.From("AndroidBackgroundPollController.SetMode"), ex);
            return Result<PlainBool>.Err(BackgroundErrors.SyncFailed(PlainString.From("set-mode"), ex));
        }
    }

    /// <inheritdoc />
    [ErrorOutcome(ErrorOutcome.Handled, Label = "OS sync failure surfaced as Result<PlainBool>.Err")]
    public Result<PlainBool> EnsureSynced()
    {
        if (Platform.AppContext is not { } context)
        {
            return Result<PlainBool>.Err(BackgroundErrors.ServiceUnavailable(PlainString.From("EnsureSynced")));
        }

        try
        {
            var flagEnabled = _mobileFeatures is { CanUseBackgroundPolling.Value: true };
            if (!flagEnabled || IsUserStopped.Value)
            {
                MostaqlK.Background.PollForegroundService.StopService(context);
                MostaqlK.Background.PollJobService.Cancel(context);
                return Result<PlainBool>.Ok(PlainBool.False);
            }

            if (_activeMode == MobileBackgroundMode.SideloadPersistent)
            {
                MostaqlK.Background.PollJobService.Cancel(context);
                MostaqlK.Background.PollForegroundService.EnsureStarted(context);
            }
            else
            {
                MostaqlK.Background.PollForegroundService.StopService(context);
                MostaqlK.Background.PollJobService.Schedule(context);
            }

            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (Exception ex) when (ex is not System.OperationCanceledException)
        {
            InteractionLogger.Fault(PlainString.From("AndroidBackgroundPollController.EnsureSynced"), ex);
            return Result<PlainBool>.Err(BackgroundErrors.SyncFailed(PlainString.From("ensure-synced"), ex));
        }
    }

    /// <inheritdoc />
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Stop failure surfaced as Result<PlainBool>.Err")]
    public Result<PlainBool> Stop()
    {
        if (Platform.AppContext is not { } context)
        {
            return Result<PlainBool>.Err(BackgroundErrors.ServiceUnavailable(PlainString.From("Stop")));
        }

        try
        {
            _settings?.SetGlobal(SettingsKeys.MobileBackgroundUserStopped, true);
            MostaqlK.Background.PollForegroundService.StopService(context);
            MostaqlK.Background.PollJobService.Cancel(context);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (Exception ex) when (ex is not System.OperationCanceledException)
        {
            InteractionLogger.Fault(PlainString.From("AndroidBackgroundPollController.Stop"), ex);
            return Result<PlainBool>.Err(BackgroundErrors.SyncFailed(PlainString.From("stop"), ex));
        }
    }

    /// <inheritdoc />
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Battery exemption intent failure surfaced as Result<PlainBool>.Err")]
    public Task<Result<PlainBool>> RequestBatteryOptimizationExemptionAsync()
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.M)
        {
            return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
        }

        if (Platform.AppContext is not { } context)
        {
            return Task.FromResult(Result<PlainBool>.Err(BackgroundErrors.ServiceUnavailable(PlainString.From("RequestBatteryOptimizationExemption"))));
        }

        if (IsBatteryOptimizationIgnored.Value || !OperatingSystem.IsAndroidVersionAtLeast(23))
        {
            // API <23 has no battery-optimization exemption to request.
            return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
        }

        try
        {
            var intent = new Intent(Settings.ActionRequestIgnoreBatteryOptimizations);
            intent.SetData(AndroidUri.Parse($"package:{context.PackageName}"));
            intent.AddFlags(ActivityFlags.NewTask);
            context.StartActivity(intent);
            return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
        }
        catch (Exception ex) when (ex is not System.OperationCanceledException)
        {
            InteractionLogger.Fault(PlainString.From("AndroidBackgroundPollController.RequestBatteryExemption"), ex);
            return Task.FromResult(Result<PlainBool>.Err(BackgroundErrors.BatteryExemptionFailed(ex)));
        }
    }

    private static MobileBackgroundMode LoadPersistedMode(ISettingsRepository? settings)
    {
        var raw = settings?.GetGlobal(SettingsKeys.MobileBackgroundMode, string.Empty);
        return CanonicalEnum.TryParseOrDefault(
            PlainString.From(raw),
            MobileBackgroundDefaults.DefaultAndroidMode,
            ignoreCase: PlainBool.True);
    }
}

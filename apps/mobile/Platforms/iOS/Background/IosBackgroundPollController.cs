using BackgroundTasks;
using MostaqlK.Background;
using MostaqlK.Core;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Core.Sources;
using MostaqlK.Services.Background;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using MostaqlK.Features.Flags;

namespace MostaqlK.Platforms.iOS.Background;

/// <summary>
/// iOS implementation of <see cref="IMobileBackgroundPollController"/>.
/// iOS prohibits persistent sideloaded foreground services at the OS level, so iOS always operates
/// in <see cref="MobileBackgroundMode.StoreCompliant"/> via <see cref="BgAppRefresh"/>.
/// </summary>
public sealed class IosBackgroundPollController : IMobileBackgroundPollController
{
    private readonly ISettingsRepository? _settings;
    private readonly IMobileFeatureFacade? _mobileFeatures;

    /// <summary>
    /// Initializes a new <see cref="IosBackgroundPollController"/>.
    /// </summary>
    public IosBackgroundPollController(
        ISettingsRepository? settings = null,
        IMobileFeatureFacade? mobileFeatures = null)
    {
        _settings = settings;
        _mobileFeatures = mobileFeatures;
    }

    /// <inheritdoc />
    public MobileBackgroundMode ActiveMode => MobileBackgroundMode.StoreCompliant;

    /// <inheritdoc />
    public MobileBackgroundCapabilities Capabilities => MobileBackgroundCapabilities.Ios;

    /// <inheritdoc />
    public PlainBool IsBatteryOptimizationIgnored => PlainBool.True;

    /// <inheritdoc />
    public PlainBool IsUserStopped =>
        PlainBool.From(_settings?.GetGlobal(SettingsKeys.MobileBackgroundUserStopped, false) ?? false);

    /// <inheritdoc />
    public Result<PlainBool> SetMode(MobileBackgroundMode mode)
    {
        if (mode != MobileBackgroundMode.StoreCompliant)
        {
            var reason = Capabilities.UnsupportedReasonAr
                ?? NonEmptyString.From(PlainString.From("هذا الوضع غير مدعوم على iOS."));
            return Result<PlainBool>.Err(BackgroundErrors.ModeUnsupported(reason));
        }

        _settings?.SetGlobal(SettingsKeys.MobileBackgroundUserStopped, false);
        return EnsureSynced();
    }

    /// <inheritdoc />
    [ErrorOutcome(ErrorOutcome.Handled, Label = "BGTaskScheduler sync failure surfaced as Result<PlainBool>.Err")]
    public Result<PlainBool> EnsureSynced()
    {
        try
        {
            var flagEnabled = _mobileFeatures is { CanUseBackgroundPolling.Value: true };
            if (!flagEnabled || IsUserStopped.Value)
            {
                BGTaskScheduler.Shared.Cancel(BgAppRefresh.TaskIdentifier.Value);
                return Result<PlainBool>.Ok(PlainBool.False);
            }

            BgAppRefresh.Schedule();
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            InteractionLogger.Fault(PlainString.From("IosBackgroundPollController.EnsureSynced"), ex);
            return Result<PlainBool>.Err(BackgroundErrors.SyncFailed(PlainString.From("ios-ensure-synced"), ex));
        }
    }

    /// <inheritdoc />
    [ErrorOutcome(ErrorOutcome.Handled, Label = "BGTaskScheduler cancel failure surfaced as Result<PlainBool>.Err")]
    public Result<PlainBool> Stop()
    {
        try
        {
            _settings?.SetGlobal(SettingsKeys.MobileBackgroundUserStopped, true);
            BGTaskScheduler.Shared.Cancel(BgAppRefresh.TaskIdentifier.Value);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            InteractionLogger.Fault(PlainString.From("IosBackgroundPollController.Stop"), ex);
            return Result<PlainBool>.Err(BackgroundErrors.SyncFailed(PlainString.From("ios-stop"), ex));
        }
    }

    /// <inheritdoc />
    public Task<Result<PlainBool>> RequestBatteryOptimizationExemptionAsync() =>
        Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
}

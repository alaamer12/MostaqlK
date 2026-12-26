using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Platforms.iOS;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Primitives;
using MostaqlK.Features.Flags;

namespace MostaqlK;

/// <summary>
/// iOS-specific <see cref="App"/> lifecycle hooks.
/// </summary>
public partial class App
{
    partial void ApplyPlatformDebugSeed(ref PlainBool explicitlySeeded)
    {
        // No-op: the DebugSeedHook intent channel is Android-only; iOS has no seed entry point.
    }

    partial void ApplyPlatformLaunchArguments(IReadOnlyList<PlainString> args)
    {
        // No-op on iOS: the parity intent-extra channel is Android-only.
    }

    partial void OnAfterPipelineStarted()
    {
        var orchestrator = _services.GetService<SourcePipelineOrchestrator>();
        if (orchestrator is null
            || !orchestrator.All.Any(static pipeline => pipeline.Poll is { IsPaused.Value: false, PlatformEnabled.Value: true }))
        {
            return;
        }

        if (_services.GetService<INotificationSender>() is IosNotificationSender iosSender)
        {
            _ = RequestIosNotificationAuthAsync(iosSender);
        }

        // Route through the controller so MobileFlags.OpsMobileBackgroundPolling and
        // MobileBackgroundUserStopped are honored uniformly with every other sync path.
        _services.GetService<MostaqlK.Services.Background.IMobileBackgroundPollController>()?.EnsureSynced();
    }

    private static async Task RequestIosNotificationAuthAsync(IosNotificationSender sender)
    {
        try
        {
            _ = await sender.EnsureAuthorizationAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MobileApp.iOS.NotificationAuthFault"), ex);
        }
    }
}

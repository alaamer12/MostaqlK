using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Platforms.iOS;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Primitives;

namespace MostaqlK;

/// <summary>
/// iOS-specific <see cref="App"/> lifecycle hooks.
/// </summary>
public partial class App
{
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

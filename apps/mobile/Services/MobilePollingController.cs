using MostaqlK.Core.Authority;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Features.Home.ViewModels;
using MostaqlK.Services.Background;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services;

/// <summary>
/// Single choke point for Start/Pause polling on Mobile. Every toggle path — the Home power
/// button, the foreground-service Stop action, settings — must go through here so ALL source
/// pipelines, the persisted flags, the OS background controller, and the chrome indicator can
/// never diverge again.
/// </summary>
public sealed class MobilePollingController
{
    private readonly SourcePipelineOrchestrator _orchestrator;
    private readonly ISettingsRepository _settings;
    private readonly IMobileBackgroundPollController? _background;
    private readonly INotificationPermissionService? _notifications;
    private readonly MobileChromeViewModel _chrome;
    private readonly IAuthorityBus? _authorityBus;

    public MobilePollingController(
        SourcePipelineOrchestrator orchestrator,
        ISettingsRepository settings,
        MobileChromeViewModel chrome,
        IMobileBackgroundPollController? background = null,
        INotificationPermissionService? notifications = null,
        IAuthorityBus? authorityBus = null)
    {
        _orchestrator = orchestrator;
        _settings = settings;
        _chrome = chrome;
        _background = background;
        _notifications = notifications;
        _authorityBus = authorityBus;
    }

    /// <summary>
    /// Persisted polling state. Defaults to false like every other reader (orchestrator,
    /// chrome, <see cref="BoundedBackgroundCycle"/>) — polling activates on onboarding
    /// completion, which writes the flag explicitly.
    /// </summary>
    public PlainBool IsActive => PlainBool.From(_settings.GetGlobal(SettingsKeys.IsPollingActive, false));

    /// <summary>
    /// Applies the user's Start/Pause intent to EVERY registered pipeline (not just the active
    /// projection), persists both flags, flushes them before touching the OS background track,
    /// and updates the chrome indicator directly — eliminating the deferred-write read race.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MobilePollingController.SetPollingActive")]
    public void SetPollingActive(PlainBool active)
    {
        foreach (var poll in _orchestrator.All.Select(static pipeline => pipeline.Poll))
        {
            poll.SetPaused(PlainBool.From(!active.Value));
            if (active.Value && poll.PlatformEnabled.Value)
            {
                // Immediate feedback: do not make the user wait a full poll interval for the
                // first check after resuming.
                poll.RequestCheckNow();
            }
        }

        DeferredPreferences.SetGlobal(_settings, SettingsKeys.IsPollingActive, active.Value);
        if (active.Value)
        {
            // Resuming from the FGS Stop action must clear the user-stopped latch or the
            // background controller would keep the service off forever.
            DeferredPreferences.SetGlobal(_settings, SettingsKeys.MobileBackgroundUserStopped, false);
        }

        try
        {
#pragma warning disable VSTHRD002, S8949 // Bounded synchronous flush before OS background sync.
            DeferredPreferences.FlushAsync().Wait(TimeSpan.FromMilliseconds(2000));
#pragma warning restore VSTHRD002, S8949
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MobilePollingController.FlushFault"), ex);
        }

        if (active.Value)
        {
            // Resuming polling is a contextual moment for the OS notification grant:
            // the user just asked for alerts by turning the monitor back on.
            if (_notifications is { IsGranted.Value: false })
            {
                _ = _notifications.RequestAsync(CancellationToken.None);
            }

            _background?.EnsureSynced();
        }
        else
        {
            _background?.Stop();
        }

        _chrome.SetPollingActive(active.Value);
        _authorityBus?.Publish(new PollingStateChanged(active));
    }
}

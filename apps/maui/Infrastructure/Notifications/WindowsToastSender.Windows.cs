using Microsoft.Windows.AppNotifications;
using MostaqlK.Core;
using MostaqlK.Models;
using MostaqlK.Services;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Notifications;

/// <summary>
/// Dual-variation toast handler that orchestrates between modern Windows App SDK
/// notifications and robust WinRT fallbacks.
/// Part of the "winToast-handler" logic mapping. Implements the platform-neutral
/// <see cref="INotificationSender"/> boundary used by <c>NotificationDispatcher</c>.
/// </summary>
public sealed class WindowsToastSender : INotificationSender
{
    private static readonly object InitializeLock = new();
    private static IToastVariation? _activeVariation;
    private static bool _initialized;

    private readonly AppLifecycleService _appLifecycleService;

    public WindowsToastSender(AppLifecycleService appLifecycleService)
    {
        _appLifecycleService = appLifecycleService;
    }

    /// <summary>
    /// Ensures the appropriate notification backend is selected and registered.
    /// Performs a one-time check on startup to see if Windows App SDK is supported.
    /// </summary>
    public static void EnsureRegisteredEagerly() => Initialize();

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Toast delivery failure surfaced as Result<PlainBool>.Err")]
    public Task<Result<PlainBool>> SendAsync(IReadOnlyList<ProjectSummary> projects, CancellationToken cancellationToken = default)
    {
        if (projects.Count == 0)
        {
            return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
        }

        Initialize();

        var isInBackground = _appLifecycleService.IsInBackground;
        var isReady = _appLifecycleService.IsReadyToNotify;

        if (!isReady.Value || !isInBackground.Value)
        {
            InteractionLogger.Mark(PlainString.From("WindowsToastSender.SendAsync"), PlainString.From("C"), new
            {
                Reason = "skip-not-in-background-or-not-ready",
                IsReady = isReady,
                IsInBackground = isInBackground,
                Count = projects.Count
            });
            return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
        }

        return _activeVariation!.SendAsync(projects);
    }

    private static void Initialize()
    {
        if (_initialized) return;

        lock (InitializeLock)
        {
            if (_initialized) return;

            // Attempt to use WinAppSdk first. We check IsSupported and Setting.
            // If Setting is Unsupported, it means the Singleton package is missing/broken.
            try
            {
                var sdkSetting = AppNotificationManager.Default.Setting;
                if (sdkSetting != AppNotificationSetting.Unsupported)
                {
                    InteractionLogger.Mark(PlainString.From("WindowsToastSender.Initialize"), PlainString.From("A"), new { Backend = "WinAppSdk", Setting = sdkSetting.ToString() });
                    _activeVariation = new WinAppSdkVariation();
                }
                else
                {
                    InteractionLogger.Mark(PlainString.From("WindowsToastSender.Initialize"), PlainString.From("B"), new { Backend = "WinRt", Reason = "WinAppSdkUnsupported" });
                    _activeVariation = new WinRtVariation();
                }
            }
            catch (Exception ex)
            {
                // Catching initialization failures (e.g. missing DLLs) to ensure fallback.
                InteractionLogger.Fault(PlainString.From("WindowsToastSender.Initialize"), ex, new { BackendFallback = "WinRt" });
                _activeVariation = new WinRtVariation();
            }

            // Registration is best-effort: `AppNotificationManager.Register()` throws
            // 0x80004002 ("no such interface supported") from unpackaged desktop processes on some
            // machines, and that exception escaped here as a fatal startup crash in tray mode
            // (both channels, ~4s after launch — reproduced by tools/coexistence-smoke.ps1).
            // A desktop that cannot register toasts must keep working with no toasts; the senders
            // already report per-message failure as Result.Err.
            try
            {
                _activeVariation.EnsureRegistered();
            }
            catch (Exception ex)
            {
                InteractionLogger.Fault(PlainString.From("WindowsToastSender.EnsureRegistered"), ex, new { Backend = _activeVariation.GetType().Name, Toasts = "disabled-this-session" });
            }

            _initialized = true;
        }
    }
}

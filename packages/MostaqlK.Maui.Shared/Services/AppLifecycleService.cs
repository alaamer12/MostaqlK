using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services;

/// <summary>
/// Tracks the high-level lifecycle state of the application, particularly whether it's
/// currently running in the background (minimized to tray) or visible in the foreground.
/// </summary>
public sealed class AppLifecycleService
{
    private PlainBool _isInBackground = PlainBool.False;
    private PlainBool _isReadyToNotify = PlainBool.False;

    /// <summary>
    /// Raised whenever <see cref="IsInBackground"/> changes.
    /// </summary>
    public event Action<PlainBool>? IsInBackgroundChanged;

    /// <summary>
    /// Gets whether the application window is currently hidden (minimized to tray).
    /// </summary>
    public PlainBool IsInBackground
    {
        get => _isInBackground;
        set
        {
            if (_isInBackground == value) return;
            _isInBackground = value;
            InteractionLogger.Mark(PlainString.From("AppLifecycle.IsInBackgroundChanged"), PlainString.From("A"), new { IsInBackground = value.Value });
            IsInBackgroundChanged?.Invoke(value);
        }
    }

    /// <summary>
    /// Gets whether the application has finished its startup sequence and is ready to
    /// emit user-facing notifications. This prevents "stale" or early notifications
    /// during the initial backlog poll.
    /// </summary>
    public PlainBool IsReadyToNotify
    {
        get => _isReadyToNotify;
        set
        {
            if (_isReadyToNotify == value) return;
            _isReadyToNotify = value;
            InteractionLogger.Mark(PlainString.From("AppLifecycle.IsReadyToNotifyChanged"), PlainString.From("A"), new { IsReadyToNotify = value.Value });
        }
    }
}

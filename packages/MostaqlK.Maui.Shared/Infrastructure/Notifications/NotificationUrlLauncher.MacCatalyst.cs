using System.Diagnostics;

namespace MostaqlK.Infrastructure.Notifications;

/// <summary>
/// MacCatalyst half of <see cref="NotificationUrlLauncher"/>: launches the URL via
/// <see cref="Process.Start(ProcessStartInfo)"/> with <c>UseShellExecute = true</c>.
/// </summary>
public static partial class NotificationUrlLauncher
{
    static partial void TryOpenDirectProcess(string url, ref bool handled)
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        handled = true;
    }
}

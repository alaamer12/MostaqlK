using System.Diagnostics;

namespace MostaqlK.Infrastructure.Notifications;

/// <summary>
/// Windows half of <see cref="NotificationUrlLauncher"/>: launches the URL via
/// <see cref="Process.Start(ProcessStartInfo)"/> with <c>UseShellExecute = true</c> so every
/// attempt and failure is explicitly observable.
/// </summary>
public static partial class NotificationUrlLauncher
{
    static partial void TryOpenDirectProcess(string url, ref bool handled)
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        handled = true;
    }
}

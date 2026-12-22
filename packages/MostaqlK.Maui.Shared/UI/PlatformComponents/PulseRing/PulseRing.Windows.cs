namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Windows half of <see cref="PulseRing"/>: no native pulse driver exists on WinUI yet, so the
/// ring stays inert (identical to the previous unimplemented-partial behavior). A managed
/// <see cref="Microsoft.Maui.Controls.Animation"/> fallback is pending if desktop surfaces
/// adopt the component.
/// </summary>
public partial class PulseRing
{
    partial void StartNativePulse()
    {
        // Intentional no-op: no WinUI native pulse driver; see class summary.
    }

    partial void StopNativePulse()
    {
        // Intentional no-op: paired with StartNativePulse.
    }
}

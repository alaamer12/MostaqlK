namespace MostaqlK.UI.DesignSystem;

/// <summary>
/// Platform-neutral haptic feedback vocabulary shared across mobile surfaces.
/// Honors device/OS haptic preferences and silently no-ops on platforms without tactile hardware.
/// </summary>
public interface IHapticService
{
    /// <summary>Light tick for tabs, chips, switches, and filter selections.</summary>
    public void Selection();

    /// <summary>Light impact for standard buttons and interactive card taps.</summary>
    public void ImpactLight();

    /// <summary>Medium impact for polling start/stop and pull-to-refresh thresholds.</summary>
    public void ImpactMedium();

    /// <summary>Success notification haptic after saving or completing an action.</summary>
    public void NotifySuccess();

    /// <summary>Warning notification haptic for destructive confirmations or validation errors.</summary>
    public void NotifyWarning();
}

namespace MostaqlK.UI.DesignSystem;

/// <summary>
/// MacCatalyst half of <see cref="PressableEffect"/>.
///
/// Press feedback (scale + opacity) comes from the shared <c>PointerGestureRecognizer</c>
/// behavior in <c>PressableEffect.cs</c>. Mobile haptic feedback (<c>HandleMobilePressStarted</c>)
/// is omitted on desktop MacCatalyst, and the WinUI pointer-cursor/hover hooks remain
/// documented no-ops until dedicated MacCatalyst hover/cursor parity is implemented.
/// </summary>
public partial class PressableEffect
{
    partial void OnHandlerAttachedForPlatform()
    {
        // Intentional no-op: WinUI ProtectedCursor is Windows-only; native MacCatalyst cursor pending Wave 2 parity.
    }

    partial void HandlePointerEntered()
    {
        // Intentional no-op: MacCatalyst uses shared press scale/opacity feedback in PressableEffect.cs.
    }

    partial void HandlePointerExited()
    {
        // Intentional no-op: paired with HandlePointerEntered.
    }

    partial void ApplyPlatformCursor()
    {
        // Intentional no-op: WinUI ProtectedCursor is Windows-only.
    }
}

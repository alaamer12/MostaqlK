namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Windows half of <see cref="AppButton"/>: uses the default WinUI <c>Button</c> handler and
/// shared styles directly (no extra native mapping required).
/// </summary>
public partial class AppButton
{
    partial void ApplyPlatformButtonMapping()
    {
        // Intentional no-op: WinUI Button handler + shared styles already cover corner radius,
        // hover, and focus visuals.
    }

    partial void OnVariantAppliedForPlatform(AppButtonVariant variant)
    {
        // Intentional no-op: variant visuals are handled by shared styles on Windows.
    }
}

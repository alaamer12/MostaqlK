namespace MostaqlK.UI.DesignSystem;

/// <summary>iOS + MacCatalyst half of <see cref="ConfirmationBox"/> — exports the mobile-family implementation (see <c>_ConfirmationBox.Mobile.cs</c>).</summary>
public static partial class ConfirmationBox
{
    public static partial object? TryGetActiveNativeWindow() => MobileTryGetActiveNativeWindow();
}

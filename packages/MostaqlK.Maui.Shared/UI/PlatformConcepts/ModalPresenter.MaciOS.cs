namespace MostaqlK.UI.PlatformConcepts;

/// <summary>
/// iOS + MacCatalyst half of <see cref="ModalPresenter"/> — both compile this file (see
/// <c>MostaqlK.csproj</c>'s <c>*.MaciOS.cs</c> multi-targeting rule) and both export the
/// mobile-family implementation (see <c>_ModalPresenter.Mobile.cs</c>).
/// </summary>
public static partial class ModalPresenter
{
    private static partial Task<ConfirmationResult> ShowConfirmationAsyncCore(object? window, ConfirmationOptions options)
        => MobileShowConfirmationAsync(window, options);
}

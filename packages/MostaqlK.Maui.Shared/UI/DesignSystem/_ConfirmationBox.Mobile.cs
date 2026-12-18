using Microsoft.Maui.Controls;
using MostaqlK.UI.PlatformConcepts;

namespace MostaqlK.UI.DesignSystem;

/// <summary>
/// Mobile-OS-family implementation of <see cref="ConfirmationBox.TryGetActiveNativeWindow"/> (see
/// <c>cross-platform-ui-conventions.md</c>'s <c>_X.{Family}.cs</c> pattern). Android, iOS, and
/// MacCatalyst share this file. Mobile has no separate native window object — the confirmation
/// surface IS the current <see cref="Page"/> — so this returns the app's active page as the
/// platform-neutral "window" handle. <see cref="ModalPresenter"/>'s mobile implementation accepts
/// a <see cref="Page"/> (or null, in which case it resolves the main page itself), so callers such
/// as <c>SettingsViewModel.ClearSessionCookieAsync</c> get a real confirmation prompt instead of
/// silently skipping it. Returns <c>null</c> only when no UI surface exists yet.
/// </summary>
public static partial class ConfirmationBox
{
    private static object? MobileTryGetActiveNativeWindow()
        => Application.Current?.MainPage
           ?? Application.Current?.Windows.FirstOrDefault()?.Page;
}

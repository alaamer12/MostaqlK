using Microsoft.Maui.Handlers;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Android-only tweaks for <see cref="AppEntry"/>.
/// </summary>
public partial class AppEntry
{
    /// <summary>
    /// Strips the Material underline/box background Android draws behind every
    /// <see cref="Entry"/>. Every AppEntry call site composes its own chrome (Border wrapper or
    /// inline editor), so the native control must stay chrome-less — same ownership rule as the
    /// Windows partial, which removes the WinUI TextBox border.
    /// </summary>
    static AppEntry()
    {
        EntryHandler.Mapper.AppendToMapping("AppEntryNoNativeChrome", (handler, view) =>
        {
            if (view is AppEntry && handler.PlatformView is Android.Widget.EditText editText)
            {
                editText.Background = null;
                editText.SetMinimumHeight(0);
                editText.SetMinHeight(0);
                editText.SetPadding(0, 0, 0, 0);
            }
        });
    }
}

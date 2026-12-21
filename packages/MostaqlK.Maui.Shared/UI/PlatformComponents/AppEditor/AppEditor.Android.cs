using Microsoft.Maui.Handlers;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Android-only tweaks for <see cref="AppEditor"/>.
/// </summary>
public partial class AppEditor
{
    /// <summary>
    /// Strips the Material underline/background and minimum-height floor Android applies to
    /// multiline <see cref="Editor"/> controls so the owning container owns all chrome.
    /// </summary>
    static AppEditor()
    {
        EditorHandler.Mapper.AppendToMapping("AppEditorNoNativeChrome", (handler, view) =>
        {
            if (view is AppEditor && handler.PlatformView is Android.Widget.EditText editText)
            {
                editText.Background = null;
                editText.SetMinimumHeight(0);
                editText.SetMinHeight(0);
                editText.SetPadding(0, 0, 0, 0);
            }
        });
    }
}

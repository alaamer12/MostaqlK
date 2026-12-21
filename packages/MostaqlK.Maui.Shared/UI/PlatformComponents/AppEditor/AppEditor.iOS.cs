using Microsoft.Maui.Handlers;
using UIKit;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// iOS-only tweaks for <see cref="AppEditor"/>.
/// </summary>
public partial class AppEditor
{
    /// <summary>
    /// Attaches a dismiss toolbar ("تم") above the keyboard for multiline editors on iOS, where
    /// the Return key inserts a newline instead of dismissing input.
    /// </summary>
    static AppEditor()
    {
        EditorHandler.Mapper.AppendToMapping("AppEditorDoneToolbar", (handler, view) =>
        {
            if (view is not AppEditor || handler.PlatformView is not UITextView textView)
            {
                return;
            }

            if (textView.InputAccessoryView is UIToolbar)
            {
                return;
            }

            var weakTextView = new WeakReference<UITextView>(textView);
            var toolbar = new UIToolbar(CoreGraphics.CGRect.Empty)
            {
                Items =
                [
                    new UIBarButtonItem(UIBarButtonSystemItem.FlexibleSpace),
                    new UIBarButtonItem("تم", UIBarButtonItemStyle.Done, (_, _) =>
                    {
                        if (weakTextView.TryGetTarget(out var target))
                        {
                            target.ResignFirstResponder();
                        }
                    }),
                ],
            };
            toolbar.SizeToFit();

            textView.InputAccessoryView = toolbar;
        });
    }
}

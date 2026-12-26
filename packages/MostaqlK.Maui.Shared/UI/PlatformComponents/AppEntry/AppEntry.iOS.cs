using Microsoft.Maui.Controls;
using Microsoft.Maui.Handlers;
using UIKit;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// iOS-only tweaks for <see cref="AppEntry"/>.
/// </summary>
public partial class AppEntry
{
    /// <summary>
    /// Strips the native <see cref="UITextField"/> border so every <see cref="AppEntry"/> stays
    /// chrome-less inside its owning container, and attaches a dismiss toolbar ("تم") for numeric
    /// and telephone keyboards (which lack a native Return/Done key on iOS).
    /// </summary>
    static AppEntry()
    {
        EntryHandler.Mapper.AppendToMapping("AppEntryNoNativeChrome", (handler, view) =>
        {
            if (view is not AppEntry appEntry || handler.PlatformView is not UITextField textField)
            {
                return;
            }

            textField.BorderStyle = UITextBorderStyle.None;
            UpdateDoneToolbar(appEntry, textField);
        });

        EntryHandler.Mapper.AppendToMapping(nameof(Entry.Keyboard), (handler, view) =>
        {
            if (view is not AppEntry appEntry || handler.PlatformView is not UITextField textField)
            {
                return;
            }

            UpdateDoneToolbar(appEntry, textField);
        });
    }

    private static void UpdateDoneToolbar(AppEntry appEntry, UITextField textField)
    {
        var needsDoneBar = Equals(appEntry.Keyboard, Keyboard.Numeric)
            || Equals(appEntry.Keyboard, Keyboard.Telephone);

        if (!needsDoneBar)
        {
            if (textField.InputAccessoryView is not null)
            {
                textField.InputAccessoryView = null;
                if (textField.IsFirstResponder)
                {
                    textField.ReloadInputViews();
                }
            }

            return;
        }

        if (textField.InputAccessoryView is UIToolbar)
        {
            return;
        }

        var weakField = new WeakReference<UITextField>(textField);
        var doneStyle = OperatingSystem.IsIOSVersionAtLeast(26)
            ? UIBarButtonItemStyle.Prominent
            : UIBarButtonItemStyle.Done;
        var toolbar = new UIToolbar(CoreGraphics.CGRect.Empty)
        {
            Items =
            [
                new UIBarButtonItem(UIBarButtonSystemItem.FlexibleSpace),
                new UIBarButtonItem("تم", doneStyle, (_, _) =>
                {
                    if (weakField.TryGetTarget(out var target))
                    {
                        target.ResignFirstResponder();
                    }
                }),
            ],
        };
        toolbar.SizeToFit();

        textField.InputAccessoryView = toolbar;
        if (textField.IsFirstResponder)
        {
            textField.ReloadInputViews();
        }
    }
}

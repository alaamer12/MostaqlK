using Microsoft.Maui.Handlers;
using UIKit;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// iOS-only tweaks for <see cref="SearchInputField"/>.
/// </summary>
public partial class SearchInputField
{
    static SearchInputField()
    {
        EntryHandler.Mapper.AppendToMapping("SearchInputFieldReturnSearch", (handler, view) =>
        {
            if (view is SearchInputField && handler.PlatformView is UITextField textField)
            {
                textField.ReturnKeyType = UIReturnKeyType.Search;
                textField.EnablesReturnKeyAutomatically = false;
            }
        });
    }
}

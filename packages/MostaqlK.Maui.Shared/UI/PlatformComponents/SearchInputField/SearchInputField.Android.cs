using Android.Views.InputMethods;
using Microsoft.Maui.Handlers;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Android-only tweaks for <see cref="SearchInputField"/>.
/// </summary>
public partial class SearchInputField
{
    static SearchInputField()
    {
        EntryHandler.Mapper.AppendToMapping("SearchInputFieldImeSearch", (handler, view) =>
        {
            if (view is SearchInputField && handler.PlatformView is Android.Widget.EditText editText)
            {
                editText.ImeOptions = ImeAction.Search;
            }
        });
    }
}

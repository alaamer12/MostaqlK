using System.Windows.Input;
using Microsoft.Maui.Controls;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Concrete search box used across the app (project feed search, advanced search): extends
/// <see cref="DebouncedEntry"/> with a leading search icon and a trailing clear ("x") button.
/// The clear button is only shown while there is text to clear.
/// </summary>
public partial class SearchInputField : DebouncedEntry
{
    public static readonly BindableProperty ClearCommandProperty = BindableProperty.Create(
        nameof(ClearCommand),
        typeof(ICommand),
        typeof(SearchInputField));

    /// <summary>Invoked (in addition to clearing <c>Text</c>) when the clear ("x") button is pressed.</summary>
    public ICommand? ClearCommand
    {
        get => (ICommand?)GetValue(ClearCommandProperty);
        set => SetValue(ClearCommandProperty, value);
    }

    public SearchInputField()
    {
        Placeholder = "بحث في المشاريع...";
        ReturnType = ReturnType.Search;
        // The search glyph + clear ("x") button are composed by SearchInputBox (or in Desktop XAML
        // call sites); platform partials configure the native Search IME/return key action.
    }

    /// <summary>Clears the current text and invokes <see cref="ClearCommand"/>, if any.</summary>
    public void Clear()
    {
        Text = string.Empty;
        if (ClearCommand?.CanExecute(null) == true)
        {
            ClearCommand.Execute(null);
        }
    }
}

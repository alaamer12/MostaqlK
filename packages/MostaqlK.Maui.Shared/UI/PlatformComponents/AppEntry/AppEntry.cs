using Microsoft.Maui.Controls;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Shared, platform-neutral text entry field. Same shape everywhere; only native handler
/// mapping differs per OS (see the <c>AppEntry.Windows.cs</c>, <c>AppEntry.Android.cs</c>, and
/// <c>AppEntry.iOS.cs</c> partials).
/// </summary>
public partial class AppEntry : Entry
{
    public static readonly BindableProperty NextFocusTargetProperty = BindableProperty.Create(
        nameof(NextFocusTarget),
        typeof(VisualElement),
        typeof(AppEntry));

    /// <summary>
    /// Optional target element to focus when the user submits with <see cref="ReturnType.Next"/>.
    /// Supports <see cref="AppInputField"/> (via <see cref="AppInputField.FocusInput"/>) as well as
    /// any standard focusable <see cref="VisualElement"/>.
    /// </summary>
    public VisualElement? NextFocusTarget
    {
        get => (VisualElement?)GetValue(NextFocusTargetProperty);
        set => SetValue(NextFocusTargetProperty, value);
    }

    public AppEntry()
    {
        SetDynamicResource(TextColorProperty, "TextPrimary");
        SetDynamicResource(PlaceholderColorProperty, "TextMuted");
        Completed += OnCompleted;
    }

    private void OnCompleted(object? sender, EventArgs e)
    {
        if (ReturnType != ReturnType.Next || NextFocusTarget is not { } target)
        {
            return;
        }

        if (target is AppInputField field)
        {
            field.FocusInput();
        }
        else
        {
            target.Focus();
        }
    }
}

using Microsoft.Maui.Controls;

namespace MostaqlK.Features.Chrome;

/// <summary>
/// Column scaffold for the mockup's tab screens: shared <see cref="MobileAppBar"/> on top,
/// caller content in the middle, <see cref="MobileBottomNav"/> pinned to the bottom —
/// mirroring the mockup's #v4-top / .views-wrap / #v4-bottom chrome split.
/// </summary>
public class TabScaffold : Grid
{
    public static readonly BindableProperty BodyProperty = BindableProperty.Create(
        nameof(Body), typeof(View), typeof(TabScaffold), null,
        propertyChanged: OnBodyChanged);

    private static void OnBodyChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var scaffold = (TabScaffold)bindable;
        if (oldValue is View oldView)
        {
            scaffold.Children.Remove(oldView);
        }

        if (newValue is View view)
        {
            Grid.SetRow(view, 1);
            scaffold.Children.Add(view);
        }
    }

    /// <summary>The scrollable page content between the app bar and the bottom nav.</summary>
    public View? Body
    {
        get => (View?)GetValue(BodyProperty);
        set => SetValue(BodyProperty, value);
    }

    public TabScaffold()
    {
        RowDefinitions = new RowDefinitionCollection
        {
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Star),
            new RowDefinition(GridLength.Auto),
        };

        var appBar = new MobileAppBar { FlowDirection = FlowDirection.RightToLeft };
        var bottomNav = new MobileBottomNav { FlowDirection = FlowDirection.RightToLeft };
        Grid.SetRow(appBar, 0);
        Grid.SetRow(bottomNav, 2);
        Children.Add(appBar);
        Children.Add(bottomNav);
    }
}

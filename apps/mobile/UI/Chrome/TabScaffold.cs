using Microsoft.Maui.Controls;

namespace MostaqlK.UI.Chrome;

/// <summary>
/// Primary tab scaffold composing <see cref="StatusBarSync"/>, <see cref="MobileAppBar"/>,
/// caller <see cref="Body"/>, and <see cref="MobileBottomNav"/> on the dynamic
/// <c>SurfacePage</c> background.
/// </summary>
public class TabScaffold : Grid
{
    public static readonly BindableProperty BodyProperty = BindableProperty.Create(
        nameof(Body),
        typeof(View),
        typeof(TabScaffold),
        null,
        propertyChanged: OnBodyChanged);

    /// <summary>Scrollable or virtualized content rendered between the app bar and bottom nav.</summary>
    public View? Body
    {
        get => (View?)GetValue(BodyProperty);
        set => SetValue(BodyProperty, value);
    }

    public TabScaffold()
    {
        FlowDirection = FlowDirection.RightToLeft;
        SetDynamicResource(BackgroundColorProperty, "SurfacePage");

        RowDefinitions =
        [
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Star),
            new RowDefinition(GridLength.Auto),
        ];

        var appBar = new MobileAppBar { FlowDirection = FlowDirection.RightToLeft };
        var bottomNav = new MobileBottomNav { FlowDirection = FlowDirection.RightToLeft };

        Grid.SetRow(appBar, 0);
        Grid.SetRow(bottomNav, 2);
        Children.Add(appBar);
        Children.Add(bottomNav);

        StatusBarSync.AttachToHost(this, "SurfaceCard");
    }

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
}

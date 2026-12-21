using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using MostaqlK.Features.Design;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.Tokens;
using Shell = Microsoft.Maui.Controls.Shell;

namespace MostaqlK.Features.Chrome;

/// <summary>
/// The pushed-screen header the mockups draw (.ntf-bar / .pd-back): a «رجوع» back link
/// (arrow-right in RTL), a centered bold title, and an optional trailing action slot.
/// </summary>
public class MobileBackBar : Grid
{
    public static readonly BindableProperty TitleProperty = BindableProperty.Create(
        nameof(Title), typeof(string), typeof(MobileBackBar), string.Empty);

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>Optional view pinned to the inline-end side (e.g. «تحديد الكل كمقروء»).</summary>
    public View? Trailing
    {
        get => (View?)GetValue(TrailingProperty);
        set => SetValue(TrailingProperty, value);
    }

    public static readonly BindableProperty TrailingProperty = BindableProperty.Create(
        nameof(Trailing), typeof(View), typeof(MobileBackBar), null, propertyChanged: OnTrailingChanged);

    private static void OnTrailingChanged(BindableObject bindable, object oldValue, object newValue)
    {
        var bar = (MobileBackBar)bindable;
        if (oldValue is View oldView)
        {
            bar._inner.Children.Remove(oldView);
        }

        if (newValue is View view)
        {
            Grid.SetColumn(view, 2);
            bar._inner.Children.Add(view);
        }
    }

    private readonly Grid _inner;
    private readonly Label _title;

    public MobileBackBar()
    {
        RowDefinitions = new RowDefinitionCollection
        {
            new RowDefinition(GridLength.Auto),
            new RowDefinition(new GridLength(1)),
        };
        _inner = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            },
            Padding = new Thickness(14, 12, 14, 12),
            BackgroundColor = ThemeTokens.Surface,
        };

        // .sv-back / .ntf-back — bordered surface-2 pill: arrow + «رجوع».
        var backContent = new HorizontalStackLayout
        {
            Spacing = 6,
            VerticalOptions = LayoutOptions.Center,
        };
        backContent.Children.Add(new FaIcon
        {
            Icon = FaGlyph.ArrowRight,
            FontSize = 13,
            TextColor = ThemeTokens.TextPrimary,
            VerticalOptions = LayoutOptions.Center,
        });
        backContent.Children.Add(new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 12.5,
            Text = "رجوع",
            TextColor = ThemeTokens.TextPrimary,
            VerticalOptions = LayoutOptions.Center,
        });
        var back = new Border
        {
            BackgroundColor = V4.Surface2,
            Stroke = ThemeTokens.Border,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Padding = new Thickness(12, 7),
            Content = backContent,
            VerticalOptions = LayoutOptions.Center,
        };
        var backTap = new TapGestureRecognizer();
        backTap.Tapped += async (_, _) => await GoBackAsync();
        back.GestureRecognizers.Add(backTap);

        _title = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 14.5,
            TextColor = V4.Ink1,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.Center,
        };
        _title.SetBinding(Label.TextProperty, new Binding(nameof(Title), source: this));

        _inner.Children.Add(back);
        _inner.Children.Add(_title);
        Grid.SetColumn(_title, 1);

        // .sv-bar/.ntf-bar border-bottom — flush with the bar's bottom edge, outside padding.
        var hairline = new BoxView
        {
            HeightRequest = 1,
            Color = ThemeTokens.Border,
        };
        Children.Add(_inner);
        Children.Add(hairline);
        Grid.SetRow(_inner, 0);
        Grid.SetRow(hairline, 1);
    }

    private static async Task GoBackAsync()
    {
        try
        {
            if (Shell.Current is { } shell && shell.Navigation.NavigationStack.Count > 1)
            {
                await shell.GoToAsync("..");
            }
            else if (Shell.Current is { } s)
            {
                await s.GoToAsync("//MainWindowPage");
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MobileBackBar.GoBack"), ex);
        }
    }
}

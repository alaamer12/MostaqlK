using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using MostaqlK.Features.Chrome;

namespace MostaqlK.Features.Design;

/// <summary>
/// The mockup's bottom sheet (.sheet-overlay + .sheet-panel): dimmed scrim, rounded-top panel
/// with drag handle, header (title + close), scrollable body and optional footer. Slides up
/// over the page content; scrim tap dismisses. Used for the sources picker, pipeline radar,
/// filters, and platform manager sheets.
/// </summary>
public sealed class V4Sheet : Grid
{
    private readonly Border _panel;
    private readonly ScrollView _bodyScroll;
    private readonly VerticalStackLayout _bodyStack;
    private readonly VerticalStackLayout _panelStack;
    private bool _open;

    public V4Sheet()
    {
        IsVisible = false;
        InputTransparent = true;
        BackgroundColor = Colors.Transparent;
        Opacity = 0;

        // Scrim — tap anywhere outside the panel dismisses. CSS: rgba(2,6,23,0.48).
        var scrim = new Border
        {
            BackgroundColor = Color.FromRgba(2 / 255.0, 6 / 255.0, 23 / 255.0, 0.48),
            StrokeThickness = 0,
        };
        var scrimTap = new TapGestureRecognizer();
        scrimTap.Tapped += (_, _) => Close();
        scrim.GestureRecognizers.Add(scrimTap);

        // Handle.
        var handle = new BoxView
        {
            WidthRequest = 36,
            HeightRequest = 4,
            CornerRadius = 999,
            Color = V4.Line,
            HorizontalOptions = LayoutOptions.Center,
            Margin = new Thickness(0, 9, 0, 3),
        };

        var headerRow = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            Padding = new Thickness(16, 8, 16, 12),
        };
        var titleLabel = new Label
        {
            FontFamily = V4.FontExtraBold,
            FontSize = 15,
            TextColor = V4.Ink1,
            VerticalOptions = LayoutOptions.Center,
        };
        titleLabel.SetBinding(Label.TextProperty, new Binding(nameof(Title), source: this));
        var close = V4Kit.IconButton(FaGlyph.Xmark, Close, size: 13);
        close.WidthRequest = 30;
        close.HeightRequest = 30;
        headerRow.Children.Add(titleLabel);
        Grid.SetColumn(close, 1);
        headerRow.Children.Add(close);

        // .sheet-header carries a 1px bottom border (.line).
        var headerLine = new BoxView { HeightRequest = 1, Color = V4.Line };
        _bodyStack = new VerticalStackLayout { Padding = new Thickness(14, 12), Spacing = 14 };
        _bodyScroll = new ScrollView { Content = _bodyStack };

        _panelStack = new VerticalStackLayout { Spacing = 0, Children = { handle, headerRow, headerLine, _bodyScroll } };

        _panel = new Border
        {
            BackgroundColor = V4.Surface,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(20, 20, 0, 0) },
            VerticalOptions = LayoutOptions.End,
            Content = _panelStack,
        };

        var panelHost = new Grid { VerticalOptions = LayoutOptions.End, Children = { _panel } };
        Children.Add(scrim);
        Children.Add(panelHost);
    }

    public static readonly BindableProperty TitleProperty = BindableProperty.Create(
        nameof(Title), typeof(string), typeof(V4Sheet), string.Empty);
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    /// <summary>The vertical stack inside the scrollable sheet body — add rows here.</summary>
    public VerticalStackLayout BodyStack => _bodyStack;

    /// <summary>Pins a footer strip (border-top, e.g. action buttons) below the scroll body.</summary>
    public void SetFooter(View footer)
    {
        if (_panelStack.Children.Contains(footer))
        {
            return;
        }
        _panelStack.Children.Add(footer);
    }

    public void Open()
    {
        if (_open)
        {
            return;
        }
        _open = true;
        IsVisible = true;
        InputTransparent = false;
        Opacity = 0;
        _panel.TranslationY = 400;
        _panel.TranslateTo(0, 0, 240, Easing.CubicOut);
        this.FadeTo(1, 200);
    }

    public void Close()
    {
        if (!_open)
        {
            return;
        }
        _open = false;
        _panel.TranslateTo(0, 400, 200, Easing.CubicIn);
        this.FadeTo(0, 180).ContinueWith(_ =>
        {
            MainThread.BeginInvokeOnMainThread(() => { IsVisible = false; InputTransparent = true; });
        });
    }
}

using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;
using MostaqlK.Features.Chrome;
using Plugin.Maui.BottomSheet;
using BottomSheetSizeMode = Plugin.BottomSheet.BottomSheetSizeMode;
#if ANDROID
using Plugin.Maui.BottomSheet.PlatformConfiguration.AndroidSpecific;
#endif
using PluginBottomSheet = Plugin.Maui.BottomSheet.BottomSheet;

namespace MostaqlK.Features.Design;

/// <summary>
/// The mockup's bottom sheet (.sheet-overlay + .sheet-panel): dimmed scrim, rounded-top panel
/// with drag handle, header (title + close), scrollable body and optional footer. Presented by
/// <see cref="PluginBottomSheet"/> — a real platform sheet (Material BottomSheetDialog on
/// Android, UISheetPresentationController on iOS): native drag-to-dismiss with nested-scroll
/// handoff, scrim tap, back-button/predictive-back dismissal, and edge-to-edge insets. Used for
/// the sources picker, pipeline radar, filters, and platform manager sheets.
/// </summary>
public sealed class V4Sheet : Grid
{
    private readonly PluginBottomSheet _sheet;
    private readonly ScrollView _bodyScroll;
    private readonly VerticalStackLayout _bodyStack;
    private readonly VerticalStackLayout _panelStack;
    private readonly Border _panel;

    public V4Sheet()
    {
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

        // .sheet-panel — surface, 1px top hairline, 20px top radius. The native dialog supplies
        // the same corner radius; the Border keeps the mockup's exact chrome inside it.
        _panel = new Border
        {
            BackgroundColor = V4.Surface,
            Stroke = V4.Line,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(20, 20, 0, 0) },
            Content = _panelStack,
        };

        _sheet = new PluginBottomSheet
        {
            // Chrome is fully custom (handle/header inside _panel); the native layer only
            // contributes the sheet behavior: drag, scrim, back, insets.
            ShowHeader = false,
            HasHandle = false,
            IsModal = true,
            IsCancelable = true,
            IsDraggable = true,
            SizeMode = BottomSheetSizeMode.FitToContent,
            CornerRadius = 20,
            Padding = 0,
            // .sheet-overlay scrim — rgba(2,6,23,0.48).
            WindowBackgroundColor = Color.FromRgba(2 / 255.0, 6 / 255.0, 23 / 255.0, 0.48),
            Content = new BottomSheetContent { Content = _panel },
        };

#if ANDROID
        // .sheet-panel { max-height: 82% } — the dialog's behavior cap is in physical pixels.
        var metrics = Microsoft.Maui.ApplicationModel.Platform.CurrentActivity?.Resources?.DisplayMetrics
            ?? Android.App.Application.Context?.Resources?.DisplayMetrics;
        if (metrics is not null)
        {
            _sheet.On<Microsoft.Maui.Controls.PlatformConfiguration.Android>()
                .SetMaxHeight((int)(metrics.HeightPixels * 0.82));
        }
#endif

        Children.Add(_sheet);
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

    public void Open() => _sheet.IsOpen = true;

    public void Close() => _sheet.IsOpen = false;
}

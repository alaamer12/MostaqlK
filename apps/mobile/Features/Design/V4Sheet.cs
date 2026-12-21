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
    private readonly FaIcon _titleIcon;
    private readonly Grid _headerRow;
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

        _headerRow = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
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
        // Mockup sheet titles may lead with a brand-tinted glyph (filters: fa-sliders).
        _titleIcon = new FaIcon
        {
            FontSize = 13,
            TextColor = V4.BrandInk,
            VerticalOptions = LayoutOptions.Center,
            IsVisible = false,
        };
        var titleBlock = new HorizontalStackLayout
        {
            Spacing = 6,
            VerticalOptions = LayoutOptions.Center,
            Children = { _titleIcon, titleLabel },
        };
        titleLabel.HorizontalOptions = LayoutOptions.Start;
        Grid.SetColumn(titleBlock, 0);
        _headerRow.Children.Add(titleBlock);
        var close = V4Kit.IconButton(FaGlyph.Xmark, Close, size: 13);
        close.WidthRequest = 30;
        close.HeightRequest = 30;
        Grid.SetColumn(close, 2);
        _headerRow.Children.Add(close);

        // .sheet-header carries a 1px bottom border (.line).
        var headerLine = new BoxView { HeightRequest = 1, Color = V4.Line };
        _bodyStack = new VerticalStackLayout { Padding = new Thickness(14, 12), Spacing = 14 };
        _bodyScroll = new ScrollView { Content = _bodyStack };

        _panelStack = new VerticalStackLayout { Spacing = 0, Children = { handle, _headerRow, headerLine, _bodyScroll } };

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
        _sheet.Opened += (_, _) => StripSheetBottomInset();
    }

#if ANDROID
    /// <summary>
    /// MAUI's platform containers consume the window's gesture/nav inset as bottom padding
    /// when hosted in the dialog window, inflating the sheet ~25dp past its content and pushing
    /// the top edge above the mockup position. The mockup sheet is edge-to-edge, so strip the
    /// inset listener from the whole platform subtree and zero the padding it already applied
    /// (only on ViewGroups — MAUI lays out padding itself; platform padding there can only come
    /// from the inset pass).
    /// </summary>
    private void StripSheetBottomInset()
    {
        // The sheet content lives in the dialog window's own hierarchy — reach it through
        // the handler's MauiBottomSheet → BottomSheetDialog → decor view.
        var decor = (_sheet.Handler?.PlatformView
                as Plugin.Maui.BottomSheet.Platform.Android.MauiBottomSheet)
            ?.BottomSheet?.Window?.DecorView;
        if (decor is null)
        {
            return;
        }

        var stack = new Stack<Android.Views.View>();
        stack.Push(decor);
        while (stack.Count > 0)
        {
            var view = stack.Pop();
            AndroidX.Core.View.ViewCompat.SetOnApplyWindowInsetsListener(view, null);
            if (view is Android.Views.ViewGroup group)
            {
                if (group.PaddingBottom > 0)
                {
                    group.SetPadding(group.PaddingLeft, group.PaddingTop, group.PaddingRight, 0);
                }

                for (var i = 0; i < group.ChildCount; i++)
                {
                    stack.Push(group.GetChildAt(i));
                }
            }
        }
    }
#endif

    public static readonly BindableProperty TitleProperty = BindableProperty.Create(
        nameof(Title), typeof(string), typeof(V4Sheet), string.Empty);
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    /// <summary>Optional leading glyph in the sheet title (mockup h2 icon, e.g. fa-sliders).</summary>
    public FaGlyph? TitleIcon
    {
        get => (FaGlyph?)GetValue(TitleIconProperty);
        set => SetValue(TitleIconProperty, value);
    }

    public static readonly BindableProperty TitleIconProperty = BindableProperty.Create(
        nameof(TitleIcon), typeof(FaGlyph?), typeof(V4Sheet), null,
        propertyChanged: (b, _, v) =>
        {
            if (b is V4Sheet s && v is FaGlyph glyph)
            {
                s._titleIcon.Icon = glyph;
                s._titleIcon.IsVisible = true;
            }
        });

    /// <summary>The vertical stack inside the scrollable sheet body — add rows here.</summary>
    public VerticalStackLayout BodyStack => _bodyStack;

    /// <summary>Pins a footer strip (.sheet-footer: 1px top hairline) below the scroll body.</summary>
    public void SetFooter(View footer)
    {
        if (_panelStack.Children.Contains(footer))
        {
            return;
        }
        _panelStack.Children.Add(new BoxView { HeightRequest = 1, Color = V4.Line });
        _panelStack.Children.Add(footer);
    }

    private View? _headerAccessory;

    /// <summary>
    /// Optional view between the title and the close button (mockup header pills, e.g. the
    /// sources sheet's unread-count chip). Set before or after construction.
    /// </summary>
    public View? HeaderAccessory
    {
        get => _headerAccessory;
        set
        {
            if (_headerAccessory is not null)
            {
                _headerRow.Children.Remove(_headerAccessory);
            }
            _headerAccessory = value;
            if (value is not null)
            {
                Grid.SetColumn(value, 1);
                value.VerticalOptions = LayoutOptions.Center;
                _headerRow.Children.Add(value);
            }
        }
    }

    public void Open() => _sheet.IsOpen = true;

    public void Close() => _sheet.IsOpen = false;
}

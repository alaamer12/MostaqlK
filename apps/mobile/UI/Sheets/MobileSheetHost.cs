using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.UI.Controls;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.Tokens;

namespace MostaqlK.UI.Sheets;

/// <summary>
/// Shared rounded-top bottom sheet panel shell hosted inside the sealed native sheet service.
/// Relies on the OS sheet grabber (<c>HasHandle = true</c>) instead of a DIY drag handle, and
/// renders header (optional leading <see cref="FaIcon"/>, title, optional accessory, >= 48x48
/// close button), scrollable body, and optional pinned footer wired to non-destructive safe insets.
/// </summary>
public sealed class MobileSheetHost : Border
{
    private readonly Grid _headerRow;
    private readonly Grid _rootGrid;
    private readonly VerticalStackLayout _bodyStack;
    private readonly BoxView _footerHairline;
    private readonly ContentView _footerSlot;
    private View? _headerAccessory;
    private bool _insetsWired;

    public VerticalStackLayout BodyStack => _bodyStack;

    public ScrollView BodyScroll { get; }

    public MobileSheetHost(
        string title,
        Action onClose,
        FaGlyph? titleIcon = null,
        View? headerAccessory = null)
    {
        ArgumentNullException.ThrowIfNull(onClose);

        FlowDirection = FlowDirection.RightToLeft;
        StrokeThickness = 0;
        Padding = 0;
        BackgroundColor = Colors.Transparent;
        VerticalOptions = LayoutOptions.Start;

        var titleBlock = new HorizontalStackLayout
        {
            Spacing = 8,
            VerticalOptions = LayoutOptions.Center,
        };
        if (titleIcon is { } glyph)
        {
            var icon = new FaIcon
            {
                Icon = glyph,
                FontSize = 14,
                VerticalOptions = LayoutOptions.Center,
            };
            icon.SetDynamicResource(Label.TextColorProperty, "BrandInk");
            titleBlock.Children.Add(icon);
        }

        var titleLabel = new Label
        {
            Text = title,
            FontFamily = "TajawalExtraBold",
            FontSize = 15,
            VerticalOptions = LayoutOptions.Center,
        };
        titleLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
        titleBlock.Children.Add(titleLabel);

        var closeIcon = new FaIcon
        {
            Icon = FaGlyph.Xmark,
            FontSize = 14,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };
        closeIcon.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var closeButton = new Border
        {
            WidthRequest = 48,
            HeightRequest = 48,
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Center,
            Content = closeIcon,
        };
        closeButton.Behaviors.Add(new PressableEffect { IsBorderless = true });
        var closeTap = new TapGestureRecognizer();
        closeTap.Tapped += (_, _) => onClose();
        closeButton.GestureRecognizers.Add(closeTap);
        SemanticProperties.SetDescription(closeButton, "إغلاق");

        _headerRow = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto },
                new ColumnDefinition { Width = GridLength.Auto },
            },
            ColumnSpacing = 8,
            Padding = new Thickness(16, 2, 6, 6),
            MinimumHeightRequest = 48,
        };
        Grid.SetColumn(titleBlock, 0);
        Grid.SetColumn(closeButton, 2);
        _headerRow.Children.Add(titleBlock);
        _headerRow.Children.Add(closeButton);

        if (headerAccessory is not null)
        {
            SetHeaderAccessory(headerAccessory);
        }

        var headerHairline = new BoxView { HeightRequest = 1 };
        headerHairline.SetDynamicResource(BoxView.ColorProperty, "Hairline");

        _bodyStack = new VerticalStackLayout
        {
            Padding = new Thickness(16, 12, 16, 16),
            Spacing = 12,
        };
        BodyScroll = new ScrollView
        {
            Content = _bodyStack,
            VerticalOptions = LayoutOptions.Start,
        };

        _footerHairline = new BoxView { HeightRequest = 1, IsVisible = false };
        _footerHairline.SetDynamicResource(BoxView.ColorProperty, "Hairline");

        _footerSlot = new ContentView
        {
            Padding = new Thickness(16, 12, 16, 12),
            IsVisible = false,
        };

        _rootGrid = new Grid
        {
            VerticalOptions = LayoutOptions.Start,
            RowDefinitions =
            {
                new RowDefinition { Height = GridLength.Auto }, // Header
                new RowDefinition { Height = GridLength.Auto }, // Header hairline
                new RowDefinition { Height = GridLength.Auto }, // Scrollable body (hugs content in FitToContent)
                new RowDefinition { Height = GridLength.Auto }, // Footer hairline
                new RowDefinition { Height = GridLength.Auto }, // Pinned footer
            },
        };
        Grid.SetRow(_headerRow, 0);
        Grid.SetRow(headerHairline, 1);
        Grid.SetRow(BodyScroll, 2);
        Grid.SetRow(_footerHairline, 3);
        Grid.SetRow(_footerSlot, 4);

        _rootGrid.Children.Add(_headerRow);
        _rootGrid.Children.Add(headerHairline);
        _rootGrid.Children.Add(BodyScroll);
        _rootGrid.Children.Add(_footerHairline);
        _rootGrid.Children.Add(_footerSlot);

        Content = _rootGrid;
    }

    public void SetHeaderAccessory(View? accessory)
    {
        if (_headerAccessory is not null)
        {
            _headerRow.Children.Remove(_headerAccessory);
        }

        _headerAccessory = accessory;
        if (accessory is not null)
        {
            accessory.VerticalOptions = LayoutOptions.Center;
            Grid.SetColumn(accessory, 1);
            _headerRow.Children.Add(accessory);
        }
    }

    public void SetFooter(View footer)
    {
        ArgumentNullException.ThrowIfNull(footer);
        _footerSlot.Content = footer;
        _footerHairline.IsVisible = true;
        _footerSlot.IsVisible = true;
    }

    /// <summary>Wires non-destructive bottom inset padding onto the footer (when present) or body stack.</summary>
    public void AttachInsets(Action<View> wireInsets)
    {
        ArgumentNullException.ThrowIfNull(wireInsets);
        if (_insetsWired)
        {
            return;
        }

        _insetsWired = true;
        View target = _footerSlot.IsVisible ? _footerSlot : _bodyStack;
        wireInsets(target);
    }
}

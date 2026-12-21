using System.Windows.Input;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.UI.DesignSystem;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Composite <see cref="Border"/>-based action button supporting a native
/// <see cref="ActivityIndicator"/> spinner when <see cref="IsLoading"/> is <c>true</c>,
/// <see cref="AppButtonVariant"/> dynamic-resource theming, a dedicated
/// <see cref="PressableEffect"/>, and an enforced 48dp minimum touch target.
/// Companion to <see cref="AppButton"/> (which subclasses <see cref="Button"/> and cannot host
/// child views).
/// </summary>
public class AppActionButton : Border
{
    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(
            nameof(Text),
            typeof(string),
            typeof(AppActionButton),
            string.Empty,
            propertyChanged: static (b, _, v) => ((AppActionButton)b)._label.Text = v as string ?? string.Empty);

    public static readonly BindableProperty VariantProperty =
        BindableProperty.Create(
            nameof(Variant),
            typeof(AppButtonVariant),
            typeof(AppActionButton),
            AppButtonVariant.Primary,
            propertyChanged: static (b, _, v) => ((AppActionButton)b).ApplyVariant((AppButtonVariant)v));

    public static readonly BindableProperty IsLoadingProperty =
        BindableProperty.Create(
            nameof(IsLoading),
            typeof(bool),
            typeof(AppActionButton),
            false,
            propertyChanged: static (b, _, v) => ((AppActionButton)b).UpdateLoadingState((bool)v));

    public static readonly BindableProperty CommandProperty =
        BindableProperty.Create(nameof(Command), typeof(ICommand), typeof(AppActionButton));

    public static readonly BindableProperty CommandParameterProperty =
        BindableProperty.Create(nameof(CommandParameter), typeof(object), typeof(AppActionButton));

    private readonly Label _label;
    private readonly ActivityIndicator _spinner;

    public event EventHandler? Clicked;

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public AppButtonVariant Variant
    {
        get => (AppButtonVariant)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    public bool IsLoading
    {
        get => (bool)GetValue(IsLoadingProperty);
        set => SetValue(IsLoadingProperty, value);
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    public AppActionButton()
    {
        MinimumHeightRequest = 48;
        MinimumWidthRequest = 48;
        StrokeShape = new RoundRectangle
        {
            CornerRadius = new CornerRadius(DesignTokens.CornerRadius.Default),
        };

        _spinner = new ActivityIndicator
        {
            IsRunning = false,
            IsVisible = false,
            WidthRequest = 18,
            HeightRequest = 18,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
        };

        _label = new Label
        {
            FontFamily = "TajawalMedium",
            FontSize = 14,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
        };

        Content = new Grid
        {
            ColumnSpacing = DesignTokens.Spacing.S,
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
            },
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children = { _spinner, _label },
        };
        Grid.SetColumn(_spinner, 0);
        Grid.SetColumn(_label, 1);

        Behaviors.Add(new PressableEffect { ApplyHoverHighlight = false });

        var tap = new TapGestureRecognizer();
        tap.Tapped += OnTapped;
        GestureRecognizers.Add(tap);

        ApplyVariant(Variant);
    }

    private void ApplyVariant(AppButtonVariant variant)
    {
        RemoveDynamicResource(BackgroundColorProperty);
        RemoveDynamicResource(StrokeProperty);
        _label.RemoveDynamicResource(Label.TextColorProperty);
        _spinner.RemoveDynamicResource(ActivityIndicator.ColorProperty);

        switch (variant)
        {
            case AppButtonVariant.Primary:
                SetDynamicResource(BackgroundColorProperty, "Brand");
                _label.SetDynamicResource(Label.TextColorProperty, "OnBrand");
                _spinner.SetDynamicResource(ActivityIndicator.ColorProperty, "OnBrand");
                StrokeThickness = 0;
                Padding = new Thickness(DesignTokens.Spacing.L, DesignTokens.Spacing.M);
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(DesignTokens.CornerRadius.Default) };
                break;

            case AppButtonVariant.Secondary:
                SetDynamicResource(BackgroundColorProperty, "SurfaceElevated");
                SetDynamicResource(StrokeProperty, "HairlineBrush");
                _label.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
                _spinner.SetDynamicResource(ActivityIndicator.ColorProperty, "TextPrimary");
                StrokeThickness = 1;
                Padding = new Thickness(DesignTokens.Spacing.L, DesignTokens.Spacing.M);
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(DesignTokens.CornerRadius.Default) };
                break;

            case AppButtonVariant.Ghost:
                BackgroundColor = Colors.Transparent;
                _label.SetDynamicResource(Label.TextColorProperty, "BrandInk");
                _spinner.SetDynamicResource(ActivityIndicator.ColorProperty, "BrandInk");
                StrokeThickness = 0;
                Padding = new Thickness(DesignTokens.Spacing.M, 10);
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(DesignTokens.CornerRadius.Default) };
                break;

            case AppButtonVariant.Danger:
                SetDynamicResource(BackgroundColorProperty, "DangerSoft");
                SetDynamicResource(StrokeProperty, "BorderDangerBrush");
                _label.SetDynamicResource(Label.TextColorProperty, "Danger");
                _spinner.SetDynamicResource(ActivityIndicator.ColorProperty, "Danger");
                StrokeThickness = 1;
                Padding = new Thickness(DesignTokens.Spacing.L, DesignTokens.Spacing.M);
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(DesignTokens.CornerRadius.Default) };
                break;

            case AppButtonVariant.Icon:
                BackgroundColor = Colors.Transparent;
                _label.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
                _spinner.SetDynamicResource(ActivityIndicator.ColorProperty, "TextPrimary");
                StrokeThickness = 0;
                Padding = new Thickness(DesignTokens.Spacing.S);
                StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(24) };
                break;
        }
    }

    private void UpdateLoadingState(bool isLoading)
    {
        _spinner.IsVisible = isLoading;
        _spinner.IsRunning = isLoading;
        Opacity = isLoading ? 0.8 : 1.0;
        InputTransparent = isLoading;
    }

    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if (!IsEnabled || IsLoading)
        {
            return;
        }

        Clicked?.Invoke(this, EventArgs.Empty);
        if (Command is { } command && command.CanExecute(CommandParameter))
        {
            command.Execute(CommandParameter);
        }
    }
}

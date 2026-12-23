using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using MostaqlK.Core.Navigation;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.Controls;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.Tokens;
using MostaqlK.UI.PlatformComponents;

namespace MostaqlK.UI.Chrome;

/// <summary>
/// Pushed-screen header bar with a >= 48x48 RTL back button («رجوع»), centered title, optional
/// trailing action view, and optional <see cref="OnBackOverride"/> callback (used by dirty forms
/// such as <c>ProfileEditPage</c> to prompt before discarding unsaved edits).
/// </summary>
public class MobileBackBar : Grid
{
    public static readonly BindableProperty TitleProperty = BindableProperty.Create(
        nameof(Title),
        typeof(string),
        typeof(MobileBackBar),
        string.Empty);

    public static readonly BindableProperty TrailingProperty = BindableProperty.Create(
        nameof(Trailing),
        typeof(View),
        typeof(MobileBackBar),
        null,
        propertyChanged: OnTrailingChanged);

    private readonly Grid _inner;
    private readonly IHapticService? _haptics;
    private bool _isNavigating;

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>Optional view pinned to the inline-end side (e.g. mark-all-read action).</summary>
    public View? Trailing
    {
        get => (View?)GetValue(TrailingProperty);
        set => SetValue(TrailingProperty, value);
    }

    /// <summary>
    /// Optional async guard invoked before popping the page. Returning <c>true</c> means the
    /// override handled the back action (e.g. showed a discard-changes sheet) and skips pop.
    /// </summary>
    public Func<Task<bool>>? OnBackOverride { get; set; }

    public MobileBackBar()
    {
        _haptics = IPlatformApplication.Current?.Services?.GetService<IHapticService>();
        FlowDirection = FlowDirection.RightToLeft;
        SafeAreaInsets.ApplyTop(this);

        RowDefinitions =
        [
            new RowDefinition(GridLength.Auto),
            new RowDefinition(new GridLength(1)),
        ];

        _inner = new Grid
        {
            ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
            ],
            ColumnSpacing = 8,
            Padding = new Thickness(12, 8, 12, 8),
            MinimumHeightRequest = 56,
        };
        _inner.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceCard");

        var backIcon = new FaIcon
        {
            Icon = PlatformSelect.For(
                windows: FaGlyph.ArrowRight,
                android: FaGlyph.ArrowRight,
                ios: FaGlyph.ChevronRight,
                macCatalyst: FaGlyph.ChevronRight),
            FontSize = 14,
            VerticalOptions = LayoutOptions.Center,
        };
        backIcon.SetDynamicResource(Label.TextColorProperty, ThemeTokenKeys.TextPrimary);

        var backLabel = new Label
        {
            FontFamily = "TajawalBold",
            FontSize = 13,
            Text = "رجوع",
            VerticalOptions = LayoutOptions.Center,
        };
        backLabel.SetDynamicResource(Label.TextColorProperty, "TextPrimary");

        var back = new Border
        {
            MinimumWidthRequest = 48,
            MinimumHeightRequest = 48,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            Padding = new Thickness(12, 8),
            VerticalOptions = LayoutOptions.Center,
            Content = new HorizontalStackLayout
            {
                Spacing = 6,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                Children = { backIcon, backLabel },
            },
        };
        back.SetDynamicResource(VisualElement.BackgroundColorProperty, "SurfaceElevated");
        back.SetDynamicResource(Border.StrokeProperty, "HairlineBrush");
        back.Behaviors.Add(new PressableEffect { IsBorderless = true });

        var backTap = new TapGestureRecognizer();
        backTap.Tapped += async (_, _) => await HandleBackAsync();
        back.GestureRecognizers.Add(backTap);
        SemanticProperties.SetDescription(back, "رجوع");

        var title = new Label
        {
            FontFamily = "TajawalExtraBold",
            FontSize = 15,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            HorizontalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.TailTruncation,
        };
        title.SetDynamicResource(Label.TextColorProperty, "TextPrimary");
        title.SetBinding(Label.TextProperty, new Binding(nameof(Title), source: this));

        Grid.SetColumn(back, 0);
        Grid.SetColumn(title, 1);
        _inner.Children.Add(back);
        _inner.Children.Add(title);

        var hairline = new BoxView { HeightRequest = 1 };
        hairline.SetDynamicResource(BoxView.ColorProperty, "Hairline");

        Grid.SetRow(_inner, 0);
        Grid.SetRow(hairline, 1);
        Children.Add(_inner);
        Children.Add(hairline);
    }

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
            view.VerticalOptions = LayoutOptions.Center;
            bar._inner.Children.Add(view);
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "MobileBackBar_HandleBackAsync")]
    private async Task HandleBackAsync()
    {
        if (_isNavigating)
        {
            return;
        }

        _isNavigating = true;
        try
        {
            _haptics?.Selection();
            if (OnBackOverride is { } overrideHandler && await overrideHandler())
            {
                return;
            }

            if (Shell.Current is { } shell && shell.Navigation.NavigationStack.Count > 1)
            {
                await shell.GoToAsync("..");
            }
            else if (Shell.Current is { } fallbackShell)
            {
                await fallbackShell.GoToAsync(AppRoutes.MainWindow);
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("MobileBackBar.HandleBackAsync"), ex);
        }
        finally
        {
            _isNavigating = false;
        }
    }
}

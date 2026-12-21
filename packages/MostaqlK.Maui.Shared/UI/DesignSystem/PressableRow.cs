using System.Windows.Input;
using Microsoft.Maui.Controls.Shapes;

namespace MostaqlK.UI.DesignSystem;

/// <summary>
/// Reusable <see cref="Border"/>-based interactive row or card container with its own dedicated
/// <see cref="PressableEffect"/>, enforced 48dp minimum touch target, theme-aware surface/hairline
/// dynamic resources, and a built-in single-flight tap guard so rapid double-taps cannot
/// double-push navigation routes.
/// </summary>
public class PressableRow : Border
{
    public static readonly BindableProperty IsCardProperty =
        BindableProperty.Create(
            nameof(IsCard),
            typeof(bool),
            typeof(PressableRow),
            true,
            propertyChanged: OnSurfaceChanged);

    public static readonly BindableProperty UseElevatedSurfaceProperty =
        BindableProperty.Create(
            nameof(UseElevatedSurface),
            typeof(bool),
            typeof(PressableRow),
            false,
            propertyChanged: OnSurfaceChanged);

    public static readonly BindableProperty CommandProperty =
        BindableProperty.Create(
            nameof(Command),
            typeof(ICommand),
            typeof(PressableRow));

    public static readonly BindableProperty CommandParameterProperty =
        BindableProperty.Create(
            nameof(CommandParameter),
            typeof(object),
            typeof(PressableRow));

    public static readonly BindableProperty DebounceMsProperty =
        BindableProperty.Create(
            nameof(DebounceMs),
            typeof(int),
            typeof(PressableRow),
            250);

    private readonly TapGestureRecognizer _tapRecognizer;
    private bool _isDispatching;
    private long _lastDispatchTick;

    /// <summary>Raised when the row is tapped and passes the single-flight debounce guard.</summary>
    public event EventHandler<TappedEventArgs>? Tapped;

    public bool IsCard
    {
        get => (bool)GetValue(IsCardProperty);
        set => SetValue(IsCardProperty, value);
    }

    public bool UseElevatedSurface
    {
        get => (bool)GetValue(UseElevatedSurfaceProperty);
        set => SetValue(UseElevatedSurfaceProperty, value);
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

    public int DebounceMs
    {
        get => (int)GetValue(DebounceMsProperty);
        set => SetValue(DebounceMsProperty, value);
    }

    public PressableRow()
    {
        MinimumHeightRequest = 48;
        Padding = new Thickness(DesignTokens.Spacing.M);
        StrokeShape = new RoundRectangle
        {
            CornerRadius = new CornerRadius(DesignTokens.CornerRadius.Default),
        };

        Behaviors.Add(new PressableEffect { ApplyHoverHighlight = true });

        _tapRecognizer = new TapGestureRecognizer();
        _tapRecognizer.Tapped += OnRowTapped;
        GestureRecognizers.Add(_tapRecognizer);

        ApplySurfaceResources();
    }

    private static void OnSurfaceChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is PressableRow row)
        {
            row.ApplySurfaceResources();
        }
    }

    private void ApplySurfaceResources()
    {
        if (IsCard)
        {
            SetDynamicResource(
                BackgroundColorProperty,
                UseElevatedSurface ? "SurfaceElevated" : "SurfaceCard");
            SetDynamicResource(StrokeProperty, "HairlineBrush");
            StrokeThickness = 1;
        }
        else
        {
            RemoveDynamicResource(BackgroundColorProperty);
            RemoveDynamicResource(StrokeProperty);
            BackgroundColor = Colors.Transparent;
            StrokeThickness = 0;
        }
    }

    private void OnRowTapped(object? sender, TappedEventArgs e)
    {
        if (!IsEnabled || _isDispatching)
        {
            return;
        }

        var now = Environment.TickCount64;
        var debounce = Math.Max(0, DebounceMs);
        if (debounce > 0 && _lastDispatchTick > 0 && (now - _lastDispatchTick) < debounce)
        {
            return;
        }

        _isDispatching = true;
        _lastDispatchTick = now;

        try
        {
            Tapped?.Invoke(this, e);

            if (Command is { } command && command.CanExecute(CommandParameter))
            {
                command.Execute(CommandParameter);
            }
        }
        finally
        {
            _isDispatching = false;
        }
    }
}

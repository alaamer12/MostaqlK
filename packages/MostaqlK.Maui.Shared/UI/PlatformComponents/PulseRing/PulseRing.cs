using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Declarative expanding-and-fading radial pulse ring driven on the native render thread
/// (<c>AnimatorSet</c> on Android, <c>CAAnimationGroup</c> on iOS) with zero UI-thread timer ticks.
/// Honors <see cref="MotionPreferences.IsReducedMotionRequested"/> and stops automatically when
/// detached, unloaded, or inactive.
/// </summary>
public partial class PulseRing : Border
{
    public static readonly BindableProperty IsActiveProperty = BindableProperty.Create(
        nameof(IsActive),
        typeof(bool),
        typeof(PulseRing),
        false,
        propertyChanged: static (b, _, _) => ((PulseRing)b).SyncPulseState());

    public static readonly BindableProperty DurationMsProperty = BindableProperty.Create(
        nameof(DurationMs),
        typeof(uint),
        typeof(PulseRing),
        2400u,
        propertyChanged: static (b, _, _) => ((PulseRing)b).SyncPulseState());

    public static readonly BindableProperty MaxScaleProperty = BindableProperty.Create(
        nameof(MaxScale),
        typeof(double),
        typeof(PulseRing),
        1.28d,
        propertyChanged: static (b, _, _) => ((PulseRing)b).SyncPulseState());

    public static readonly BindableProperty StartOpacityProperty = BindableProperty.Create(
        nameof(StartOpacity),
        typeof(double),
        typeof(PulseRing),
        0.45d,
        propertyChanged: static (b, _, _) => ((PulseRing)b).SyncPulseState());

    private bool _isLoaded;

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public uint DurationMs
    {
        get => (uint)GetValue(DurationMsProperty);
        set => SetValue(DurationMsProperty, value);
    }

    public double MaxScale
    {
        get => (double)GetValue(MaxScaleProperty);
        set => SetValue(MaxScaleProperty, value);
    }

    public double StartOpacity
    {
        get => (double)GetValue(StartOpacityProperty);
        set => SetValue(StartOpacityProperty, value);
    }

    public PulseRing()
    {
        InputTransparent = true;
        Opacity = 0;
        Scale = 1;
        IsVisible = false;
        StrokeShape = new RoundRectangle { CornerRadius = 67 };

        Loaded += (_, _) =>
        {
            _isLoaded = true;
            SyncPulseState();
        };
        Unloaded += (_, _) =>
        {
            _isLoaded = false;
            StopNativePulse();
            Opacity = 0;
            Scale = 1;
            IsVisible = false;
        };
        HandlerChanged += (_, _) => SyncPulseState();
        HandlerChanging += (_, _) => StopNativePulse();
    }

    private void SyncPulseState()
    {
        if (!_isLoaded || !IsActive || MotionPreferences.IsReducedMotionRequested || Handler is null)
        {
            StopNativePulse();
            Opacity = 0;
            Scale = 1;
            IsVisible = false;
            return;
        }

        IsVisible = true;
        StartNativePulse();
    }

    partial void StartNativePulse();
    partial void StopNativePulse();
}

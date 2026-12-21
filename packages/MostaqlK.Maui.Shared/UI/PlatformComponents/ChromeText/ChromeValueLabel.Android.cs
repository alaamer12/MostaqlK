using Android.Graphics;
using Android.Widget;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using AColor = Android.Graphics.Color;
using AColorMatrix = Android.Graphics.Matrix;
using MauiColor = Microsoft.Maui.Graphics.Color;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Android half of <see cref="ChromeValueLabel"/>: sweeps a single reused
/// <see cref="LinearGradient"/> shader across <see cref="TextView.Paint"/> using a reused
/// translation <see cref="AColorMatrix"/>, driven by ONE app-wide 33 ms
/// <see cref="IDispatcherTimer"/> routed through <see cref="TickerGuard"/>.
/// Honors <see cref="MotionPreferences.IsReducedMotionRequested"/> and ancestor visibility,
/// parking cleanly at the static centered specular band.
/// </summary>
public partial class ChromeValueLabel
{
    private const double CycleDurationMs = 3200;
    private const double SweepDurationMs = CycleDurationMs * 0.55;
    private const double PatternPeriod = 2.6;
    private const float InkEdgeStart = 0.40f;
    private const float SpecularCenter = 0.50f;
    private const float InkEdgeEnd = 0.60f;
    private const float SpecularInkWeight = 0.35f;
    private const double StaticPhase = SpecularCenter - (1.0 / (2.0 * PatternPeriod));

    private static readonly List<ChromeValueLabel> ActiveLabels = [];
    private static IDispatcherTimer? _sharedTicker;
    private static long _startTicks;

    private TextView? _textView;
    private LinearGradient? _shader;
    private readonly AColorMatrix _shaderMatrix = new();
    private int _shaderWidthPx;
    private MauiColor _lastInk = Colors.Transparent;
    private bool _registered;
    private bool _parked;

    partial void InitializeChromeAnimationCore()
    {
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SizeChanged += OnLabelSizeChanged;
    }

    partial void AttachChromeCore()
    {
        if (Handler?.PlatformView is not TextView textView)
        {
            ClearNativeShader();
            return;
        }

        _textView = textView;
        RebuildShaderIfNeeded(force: true);
        ApplyPhase(StaticPhase);
        _parked = true;
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        BrandPalette.PaletteChanged += OnPaletteChanged;
        Register();
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        BrandPalette.PaletteChanged -= OnPaletteChanged;
        Unregister();
        ClearNativeShader();
    }

    private void OnLabelSizeChanged(object? sender, EventArgs e)
    {
        RebuildShaderIfNeeded(force: false);
    }

    private void OnPaletteChanged()
    {
        if (_textView is null)
        {
            return;
        }

        RebuildShaderIfNeeded(force: true);
        ApplyPhase(_parked ? StaticPhase : CurrentCyclePhase());
    }

    private void Register()
    {
        if (_registered)
        {
            return;
        }

        _registered = true;
        lock (ActiveLabels)
        {
            ActiveLabels.Add(this);
        }

        EnsureSharedTickerRunning();
    }

    private void Unregister()
    {
        if (!_registered)
        {
            return;
        }

        _registered = false;
        lock (ActiveLabels)
        {
            ActiveLabels.Remove(this);
        }
    }

    private void ClearNativeShader()
    {
        if (_textView?.Paint is { } paint && ReferenceEquals(paint.Shader, _shader))
        {
            paint.SetShader(null);
            _textView.Invalidate();
        }

        _shader?.Dispose();
        _shader = null;
        _textView = null;
        _shaderWidthPx = 0;
    }

    private void RebuildShaderIfNeeded(bool force)
    {
        if (_textView is not { } textView)
        {
            return;
        }

        int width = textView.Width;
        if (width <= 1)
        {
            return;
        }

        var ink = TextColor ?? BrandPalette.BrandInk;
        if (!force && _shader is not null && _shaderWidthPx == width && ink.Equals(_lastInk))
        {
            return;
        }

        _lastInk = ink;
        _shaderWidthPx = width;

        var specular = Lighten(ink);
        int inkArgb = ToAndroidColor(ink).ToArgb();
        int specularArgb = ToAndroidColor(specular).ToArgb();

        _shader?.Dispose();
        float span = (float)(width * PatternPeriod);
        _shader = new LinearGradient(
            0f,
            0f,
            span,
            width * 0.25f,
            [inkArgb, inkArgb, specularArgb, inkArgb, inkArgb],
            [0f, InkEdgeStart, SpecularCenter, InkEdgeEnd, 1f],
            Shader.TileMode.Clamp!);

        if (textView.Paint is { } paint)
        {
            paint.SetShader(_shader);
            textView.Invalidate();
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ChromeValueLabel.Android_Tick")]
    private void Tick(double nowMs)
    {
        try
        {
            if (!IsEffectivelyVisible() || Handler is null || _textView is null)
            {
                Park();
                return;
            }

            if (_shader is null || _textView.Width != _shaderWidthPx)
            {
                RebuildShaderIfNeeded(force: false);
            }

            if (_shader is null)
            {
                return;
            }

            if (MotionPreferences.IsReducedMotionRequested)
            {
                Park();
                return;
            }

            _parked = false;
            ApplyPhase(ComputePhase(nowMs));
        }
        catch (Exception ex)
        {
            MostaqlK.Services.Diagnostics.InteractionLogger.Fault(PlainString.From("ChromeValueLabel.Android.Tick"), ex);
            Unregister();
        }
    }

    private void Park()
    {
        if (_parked)
        {
            return;
        }

        _parked = true;
        ApplyPhase(StaticPhase);
    }

    private void ApplyPhase(double phase)
    {
        if (_shader is null || _textView is not { } textView || _shaderWidthPx <= 1)
        {
            return;
        }

        float translateX = (float)(-(_shaderWidthPx * PatternPeriod) * phase);
        _shaderMatrix.SetTranslate(translateX, 0f);
        _shader.SetLocalMatrix(_shaderMatrix);
        if (textView.Paint is { } paint && !ReferenceEquals(paint.Shader, _shader))
        {
            paint.SetShader(_shader);
        }

        textView.Invalidate();
    }

    private static double CurrentCyclePhase()
    {
        var nowMs = (double)(Environment.TickCount64 - _startTicks);
        return ComputePhase(nowMs);
    }

    private static double ComputePhase(double nowMs)
    {
        var elapsed = nowMs % CycleDurationMs;
        if (elapsed < 0)
        {
            elapsed += CycleDurationMs;
        }

        return elapsed >= SweepDurationMs ? 1.0 : EaseInOut(elapsed / SweepDurationMs);
    }

    private static double EaseInOut(double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        return t < 0.5
            ? 2.0 * t * t
            : 1.0 - (Math.Pow((-2.0 * t) + 2.0, 2.0) / 2.0);
    }

    private static MauiColor Lighten(MauiColor ink) => MauiColor.FromRgba(
        (ink.Red * SpecularInkWeight) + (1f - SpecularInkWeight),
        (ink.Green * SpecularInkWeight) + (1f - SpecularInkWeight),
        (ink.Blue * SpecularInkWeight) + (1f - SpecularInkWeight),
        ink.Alpha);

    private static AColor ToAndroidColor(MauiColor color) => new(
        (byte)ToByte(color.Red),
        (byte)ToByte(color.Green),
        (byte)ToByte(color.Blue),
        (byte)ToByte(color.Alpha));

    private static int ToByte(float channel) =>
        Math.Clamp((int)MathF.Round(channel * 255f), 0, 255);

    private bool IsEffectivelyVisible()
    {
        for (Element? node = this; node is not null; node = node.Parent)
        {
            if (node is VisualElement visual && !visual.IsVisible)
            {
                return false;
            }
        }

        return true;
    }

    private static void EnsureSharedTickerRunning()
    {
        if (_sharedTicker is not null || Application.Current?.Dispatcher is not { } dispatcher)
        {
            return;
        }

        _startTicks = Environment.TickCount64;
        _sharedTicker = dispatcher.CreateTimer();
        _sharedTicker.Interval = TimeSpan.FromMilliseconds(33);
        _sharedTicker.Tick += (_, _) => TickerGuard.Run(
            _sharedTicker,
            NonEmptyString.From(PlainString.From("ChromeValueLabel")),
            OnSharedTickerTick);
        _sharedTicker.Start();
    }

    private static void OnSharedTickerTick()
    {
        var nowMs = (double)(Environment.TickCount64 - _startTicks);
        lock (ActiveLabels)
        {
            for (var i = ActiveLabels.Count - 1; i >= 0; i--)
            {
                ActiveLabels[i].Tick(nowMs);
            }
        }
    }
}

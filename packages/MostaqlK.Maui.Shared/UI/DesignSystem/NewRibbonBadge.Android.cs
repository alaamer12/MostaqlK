using Android.Graphics;
using Android.Graphics.Drawables;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.PlatformComponents;
using AColor = Android.Graphics.Color;
using AView = Android.Views.View;
using MauiColor = Microsoft.Maui.Graphics.Color;

namespace MostaqlK.UI.DesignSystem;

/// <summary>
/// Android half of <see cref="NewRibbonBadge"/>: brushed-metal chrome sheen painted into the
/// native <see cref="AView.Background"/> via ONE reused <see cref="LinearGradient"/> shader
/// and <see cref="Matrix"/> driven by a single shared 33 ms <see cref="IDispatcherTimer"/>
/// routed through <see cref="TickerGuard"/> (exact same 3.2 s / 55% sweep contract as Windows).
/// </summary>
public partial class NewRibbonBadge
{
    private const double CycleDurationMs = 3200;
    private const double SweepDurationMs = CycleDurationMs * 0.55;
    private const double PatternPeriod = 2.6;
    private const double SheenBaseWeight = 0.55;

    private static readonly Lock RegistryLock = new();
    private static readonly List<NewRibbonBadge> ActiveBadges = [];
    private static readonly NonEmptyString TickerName = NonEmptyString.From(PlainString.From("NewRibbonBadge.Android"));
    private static IDispatcherTimer? _sharedTicker;
    private static long _startTicks;

    private RibbonSheenDrawable? _sheenDrawable;
    private bool _chromeRegistered;

    partial void InitializeChrome()
    {
        _background.HandlerChanged += OnSurfaceHandlerChanged;
    }

    partial void RegisterChrome()
    {
        if (_chromeRegistered)
        {
            return;
        }

        _chromeRegistered = true;
        BrandPalette.PaletteChanged -= OnAndroidPaletteChanged;
        BrandPalette.PaletteChanged += OnAndroidPaletteChanged;

        AttachDrawableIfReady();

        lock (RegistryLock)
        {
            if (!ActiveBadges.Contains(this))
            {
                ActiveBadges.Add(this);
            }
        }

        EnsureSharedTickerRunning();
    }

    partial void UnregisterChrome()
    {
        if (!_chromeRegistered)
        {
            return;
        }

        _chromeRegistered = false;
        BrandPalette.PaletteChanged -= OnAndroidPaletteChanged;
        UnregisterFromRegistry(this);
    }

    private static void UnregisterFromRegistry(NewRibbonBadge badge)
    {
        lock (RegistryLock)
        {
            ActiveBadges.Remove(badge);
            if (ActiveBadges.Count == 0 && _sharedTicker is not null)
            {
                _sharedTicker.Stop();
                _sharedTicker = null;
            }
        }
    }

    private void OnSurfaceHandlerChanged(object? sender, EventArgs e)
    {
        if (_chromeRegistered)
        {
            AttachDrawableIfReady();
        }
    }

    private void OnAndroidPaletteChanged()
    {
        _sheenDrawable?.SetPalette(BrandPalette.Brand);
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "NewRibbonBadge_AttachAndroidDrawable")]
    private void AttachDrawableIfReady()
    {
        try
        {
            if (_background.Handler?.PlatformView is not AView nativeView)
            {
                return;
            }

            _sheenDrawable ??= new RibbonSheenDrawable(BrandPalette.Brand);
            _sheenDrawable.SetPalette(BrandPalette.Brand);
            nativeView.Background = _sheenDrawable;
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("NewRibbonBadge.Android.AttachDrawable"), ex);
        }
    }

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

    private void AdvanceAndroidSheen(double nowMs)
    {
        if (!IsActive || !IsEffectivelyVisible() || _sheenDrawable is null || _background.Handler is null)
        {
            return;
        }

        if (MotionPreferences.IsReducedMotionRequested)
        {
            _sheenDrawable.SetProgress(0.5f);
            return;
        }

        var elapsed = nowMs % CycleDurationMs;
        if (elapsed >= SweepDurationMs)
        {
            _sheenDrawable.SetProgress(0f);
            return;
        }

        var t = elapsed / SweepDurationMs;
        var eased = t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2;
        _sheenDrawable.SetProgress((float)eased);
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
        _sharedTicker.Tick += (_, _) => TickerGuard.Run(_sharedTicker, TickerName, static () =>
        {
            var nowMs = (double)(Environment.TickCount64 - _startTicks);
            lock (RegistryLock)
            {
                for (var i = ActiveBadges.Count - 1; i >= 0; i--)
                {
                    ActiveBadges[i].AdvanceAndroidSheen(nowMs);
                }
            }
        });
        _sharedTicker.Start();
    }

    private sealed class RibbonSheenDrawable : Drawable
    {
        private readonly Android.Graphics.Paint _paint = new(PaintFlags.AntiAlias);
        private readonly Matrix _matrix = new();
        private readonly float[] _stops = [0f, 0.40f, 0.50f, 0.60f, 1f];
        private LinearGradient? _shader;
        private int _lastWidth;
        private int _baseColor;
        private int _specularColor;
        private float _progress = 0.5f;

        public RibbonSheenDrawable(MauiColor brand)
        {
            SetPalette(brand);
        }

        public void SetPalette(MauiColor brand)
        {
            _baseColor = ToArgb(brand);
            var spec = new MauiColor(
                (float)((brand.Red * SheenBaseWeight) + (1.0 - SheenBaseWeight)),
                (float)((brand.Green * SheenBaseWeight) + (1.0 - SheenBaseWeight)),
                (float)((brand.Blue * SheenBaseWeight) + (1.0 - SheenBaseWeight)),
                brand.Alpha);
            _specularColor = ToArgb(spec);
            RebuildShader(_lastWidth);
            InvalidateSelf();
        }

        public void SetProgress(float progress)
        {
            if (Math.Abs(_progress - progress) < 0.002f)
            {
                return;
            }

            _progress = progress;
            UpdateMatrix();
            InvalidateSelf();
        }

        public override void Draw(Canvas canvas)
        {
            var bounds = Bounds;
            if (bounds.IsEmpty)
            {
                return;
            }

            if (_shader is null || _lastWidth != bounds.Width())
            {
                RebuildShader(bounds.Width());
            }

            UpdateMatrix();
            canvas.DrawRect(bounds, _paint);
        }

        public override void SetAlpha(int alpha) => _paint.Alpha = alpha;

        public override void SetColorFilter(ColorFilter? colorFilter) => _paint.SetColorFilter(colorFilter);

        public override int Opacity => (int)Format.Translucent;

        private void RebuildShader(int width)
        {
            if (width <= 0)
            {
                return;
            }

            _lastWidth = width;
            var span = width * (float)PatternPeriod;
            _shader = new LinearGradient(
                0f,
                0f,
                span,
                0f,
                [_baseColor, _baseColor, _specularColor, _baseColor, _baseColor],
                _stops,
                Shader.TileMode.Clamp!);
            _paint.SetShader(_shader);
        }

        private void UpdateMatrix()
        {
            if (_shader is null || _lastWidth <= 0)
            {
                return;
            }

            var span = _lastWidth * (float)PatternPeriod;
            var travel = span - _lastWidth;
            var tx = -travel * _progress;
            _matrix.SetTranslate(tx, 0f);
            _shader.SetLocalMatrix(_matrix);
        }

        private static int ToArgb(MauiColor c) => new AColor(
            (byte)Math.Clamp((int)MathF.Round(c.Red * 255f), 0, 255),
            (byte)Math.Clamp((int)MathF.Round(c.Green * 255f), 0, 255),
            (byte)Math.Clamp((int)MathF.Round(c.Blue * 255f), 0, 255),
            (byte)Math.Clamp((int)MathF.Round(c.Alpha * 255f), 0, 255)).ToArgb();
    }
}

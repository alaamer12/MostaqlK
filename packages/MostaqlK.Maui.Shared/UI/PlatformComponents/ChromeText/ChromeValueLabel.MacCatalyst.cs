using CoreAnimation;
using CoreGraphics;
using Foundation;
using MostaqlK.UI.DesignSystem.BrandTokens;
using UIKit;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// MacCatalyst half of <see cref="ChromeValueLabel"/>: attaches a CoreAnimation
/// <see cref="CAGradientLayer"/> specular sheen masked to the label's rendered text glyphs
/// (preserving CoreText Arabic/RTL shaping) and sweeps its <c>startPoint</c>/<c>endPoint</c>
/// on the render thread over a 3.2 s cycle. Honors
/// <see cref="MotionPreferences.IsReducedMotionRequested"/> by parking cleanly at a static
/// specular phase with zero active animations. Falls back cleanly to a plain label whenever
/// the native layer or bounds are unavailable.
/// </summary>
public partial class ChromeValueLabel
{
    private const double CycleDurationSeconds = 3.2;
    private const double SweepKeyTime = 0.55;
    private const float SpecularInkWeight = 0.35f;
    private const string SweepAnimationKey = "mostaqlk.chrome.sweep";

    private UILabel? _uiLabel;
    private CAGradientLayer? _sheenLayer;
    private CALayer? _maskLayer;
    private CGSize _lastBoundsSize;
    private string? _lastText;

    partial void InitializeChromeAnimationCore()
    {
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        SizeChanged += OnLabelSizeChanged;
        PropertyChanged += OnLabelPropertyChanged;
    }

    partial void AttachChromeCore()
    {
        DetachSheenLayer();

        if (Handler?.PlatformView is not UILabel uiLabel)
        {
            return;
        }

        _uiLabel = uiLabel;
        RebuildSheenIfReady();
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        BrandPalette.PaletteChanged += OnPaletteChanged;
        RebuildSheenIfReady();
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        BrandPalette.PaletteChanged -= OnPaletteChanged;
        DetachSheenLayer();
    }

    private void OnLabelSizeChanged(object? sender, EventArgs e) => RebuildSheenIfReady();

    private void OnLabelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Text) or nameof(TextColor) or nameof(FontSize) or nameof(FontFamily))
        {
            RebuildSheenIfReady();
        }
    }

    private void OnPaletteChanged() => RebuildSheenIfReady();

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "ChromeValueLabel.MacCatalyst_RebuildSheenIfReady")]
    private void RebuildSheenIfReady()
    {
        if (_uiLabel is not { } uiLabel || uiLabel.Layer is null)
        {
            return;
        }

        var bounds = uiLabel.Bounds;
        if (bounds.Width < 2 || bounds.Height < 2)
        {
            return;
        }

        try
        {
            var ink = TextColor ?? BrandPalette.BrandInk;
            var specular = Lighten(ink);

            if (_sheenLayer is null)
            {
                _sheenLayer = new CAGradientLayer
                {
                    Locations =
                    [
                        NSNumber.FromFloat(0f),
                        NSNumber.FromFloat(0.40f),
                        NSNumber.FromFloat(0.50f),
                        NSNumber.FromFloat(0.60f),
                        NSNumber.FromFloat(1f),
                    ],
                    StartPoint = new CGPoint(-1.1, 0.35),
                    EndPoint = new CGPoint(1.5, 0.65),
                };
                _maskLayer = new CALayer { ContentsGravity = CALayer.GravityResize };
                _sheenLayer.Mask = _maskLayer;
                uiLabel.Layer.AddSublayer(_sheenLayer);
            }

            _sheenLayer.Frame = bounds;
            _sheenLayer.Colors =
            [
                ToCGColor(ink),
                ToCGColor(ink),
                ToCGColor(specular),
                ToCGColor(ink),
                ToCGColor(ink),
            ];

            if (_maskLayer is not null && (bounds.Size != _lastBoundsSize || !string.Equals(uiLabel.Text, _lastText, StringComparison.Ordinal)))
            {
                _lastBoundsSize = bounds.Size;
                _lastText = uiLabel.Text;
                _maskLayer.Frame = bounds;

                var renderer = new UIGraphicsImageRenderer(bounds.Size);
                using var maskImage = renderer.CreateImage(_ => uiLabel.DrawText(bounds));
                _maskLayer.Contents = maskImage.CGImage;
            }

            UpdateAnimationState();
        }
        catch (Exception ex)
        {
            _ = ex; // Decorative sheen must never compromise label rendering.
            DetachSheenLayer();
        }
    }

    private void UpdateAnimationState()
    {
        if (_sheenLayer is null)
        {
            return;
        }

        _sheenLayer.RemoveAnimation(SweepAnimationKey);

        if (MotionPreferences.IsReducedMotionRequested)
        {
            // Parked static metal phase: specular band centered on the digits.
            _sheenLayer.StartPoint = new CGPoint(-0.8, 0.35);
            _sheenLayer.EndPoint = new CGPoint(1.8, 0.65);
            return;
        }

        var timing = CAMediaTimingFunction.FromControlPoints(0.42f, 0f, 0.58f, 1f);
        var startAnim = CAKeyFrameAnimation.FromKeyPath("startPoint");
        startAnim.Values =
        [
            NSValue.FromCGPoint(new CGPoint(-2.6, 0.35)),
            NSValue.FromCGPoint(new CGPoint(0.0, 0.35)),
            NSValue.FromCGPoint(new CGPoint(0.0, 0.35)),
        ];
        startAnim.KeyTimes = [NSNumber.FromDouble(0), NSNumber.FromDouble(SweepKeyTime), NSNumber.FromDouble(1)];
        startAnim.TimingFunctions = [timing, timing];

        var endAnim = CAKeyFrameAnimation.FromKeyPath("endPoint");
        endAnim.Values =
        [
            NSValue.FromCGPoint(new CGPoint(0.0, 0.65)),
            NSValue.FromCGPoint(new CGPoint(2.6, 0.65)),
            NSValue.FromCGPoint(new CGPoint(2.6, 0.65)),
        ];
        endAnim.KeyTimes = [NSNumber.FromDouble(0), NSNumber.FromDouble(SweepKeyTime), NSNumber.FromDouble(1)];
        endAnim.TimingFunctions = [timing, timing];

        var group = new CAAnimationGroup
        {
            Animations = [startAnim, endAnim],
            Duration = CycleDurationSeconds,
            RepeatCount = float.PositiveInfinity,
            RemovedOnCompletion = false,
        };

        _sheenLayer.AddAnimation(group, SweepAnimationKey);
    }

    private void DetachSheenLayer()
    {
        if (_sheenLayer is not null)
        {
            _sheenLayer.RemoveAllAnimations();
            _sheenLayer.Mask = null;
            _sheenLayer.RemoveFromSuperLayer();
            _sheenLayer.Dispose();
            _sheenLayer = null;
        }

        _maskLayer?.Dispose();
        _maskLayer = null;
        _uiLabel = null;
        _lastBoundsSize = CGSize.Empty;
        _lastText = null;
    }

    private static Color Lighten(Color ink) => Color.FromRgba(
        (ink.Red * SpecularInkWeight) + (1f - SpecularInkWeight),
        (ink.Green * SpecularInkWeight) + (1f - SpecularInkWeight),
        (ink.Blue * SpecularInkWeight) + (1f - SpecularInkWeight),
        ink.Alpha);

    private static CGColor ToCGColor(Color color) =>
        new((nfloat)color.Red, (nfloat)color.Green, (nfloat)color.Blue, (nfloat)color.Alpha);
}

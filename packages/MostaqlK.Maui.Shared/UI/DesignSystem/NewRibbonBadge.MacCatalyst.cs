using CoreAnimation;
using CoreGraphics;
using Foundation;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;
using MostaqlK.UI.PlatformComponents;
using UIKit;
using MauiColor = Microsoft.Maui.Graphics.Color;

namespace MostaqlK.UI.DesignSystem;

/// <summary>
/// MacCatalyst half of <see cref="NewRibbonBadge"/>: native render-server <see cref="CAGradientLayer"/>
/// brushed-metal sheen animated via <see cref="CAAnimationGroup"/> (3.2 s cycle, 55% sweep,
/// zero managed per-frame ticker work). Parks cleanly under reduced motion.
/// </summary>
public partial class NewRibbonBadge
{
    private const double CycleDurationSec = 3.2;
    private const double SheenBaseWeight = 0.55;
    private const string SheenAnimKey = "NewRibbonBadgeSheen";

    private CAGradientLayer? _gradientLayer;
    private bool _chromeRegistered;

    partial void InitializeChrome()
    {
        _background.HandlerChanged += OnSurfaceHandlerChanged;
        _background.SizeChanged += OnSurfaceSizeChanged;
        PropertyChanged += OnBadgePropertyChanged;
    }

    private void OnBadgePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(IsActive), StringComparison.Ordinal))
        {
            SyncLayerAnimation();
        }
    }

    partial void RegisterChrome()
    {
        if (_chromeRegistered)
        {
            return;
        }

        _chromeRegistered = true;
        BrandPalette.PaletteChanged -= OnIosPaletteChanged;
        BrandPalette.PaletteChanged += OnIosPaletteChanged;

        EnsureLayerAttached();
        SyncLayerAnimation();
    }

    partial void UnregisterChrome()
    {
        if (!_chromeRegistered)
        {
            return;
        }

        _chromeRegistered = false;
        BrandPalette.PaletteChanged -= OnIosPaletteChanged;
        _gradientLayer?.RemoveAnimation(SheenAnimKey);
    }

    private void OnSurfaceHandlerChanged(object? sender, EventArgs e)
    {
        if (_chromeRegistered)
        {
            EnsureLayerAttached();
            SyncLayerAnimation();
        }
    }

    private void OnSurfaceSizeChanged(object? sender, EventArgs e)
    {
        if (_gradientLayer is not null && _background.Handler?.PlatformView is UIView view)
        {
            _gradientLayer.Frame = view.Bounds;
        }
    }

    private void OnIosPaletteChanged()
    {
        ApplyGradientColors();
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "NewRibbonBadge_AttachIosLayer")]
    private void EnsureLayerAttached()
    {
        try
        {
            if (_background.Handler?.PlatformView is not UIView nativeView)
            {
                return;
            }

            if (_gradientLayer is null)
            {
                _gradientLayer = new CAGradientLayer
                {
                    StartPoint = new CGPoint(0, 0.5),
                    EndPoint = new CGPoint(1, 0.5),
                    Locations =
                    [
                        NSNumber.FromDouble(0.0),
                        NSNumber.FromDouble(0.40),
                        NSNumber.FromDouble(0.50),
                        NSNumber.FromDouble(0.60),
                        NSNumber.FromDouble(1.0),
                    ],
                };
            }

            _gradientLayer.Frame = nativeView.Bounds;
            ApplyGradientColors();

            if (_gradientLayer.SuperLayer != nativeView.Layer)
            {
                _gradientLayer.RemoveFromSuperLayer();
                nativeView.Layer.InsertSublayer(_gradientLayer, 0);
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("NewRibbonBadge.MacCatalyst.AttachLayer"), ex);
        }
    }

    private void ApplyGradientColors()
    {
        if (_gradientLayer is null)
        {
            return;
        }

        var brand = BrandPalette.Brand;
        var spec = new MauiColor(
            (float)((brand.Red * SheenBaseWeight) + (1.0 - SheenBaseWeight)),
            (float)((brand.Green * SheenBaseWeight) + (1.0 - SheenBaseWeight)),
            (float)((brand.Blue * SheenBaseWeight) + (1.0 - SheenBaseWeight)),
            brand.Alpha);

        var b = ToCGColor(brand);
        var s = ToCGColor(spec);
        _gradientLayer.Colors = [b, b, s, b, b];
    }

    private void SyncLayerAnimation()
    {
        if (_gradientLayer is null)
        {
            return;
        }

        _gradientLayer.RemoveAnimation(SheenAnimKey);
        if (!IsActive || MotionPreferences.IsReducedMotionRequested)
        {
            return;
        }

        var startAnim = CABasicAnimation.FromKeyPath("startPoint");
        startAnim.SetFrom(NSValue.FromCGPoint(new CGPoint(-1.6, 0.5)));
        startAnim.SetTo(NSValue.FromCGPoint(new CGPoint(0.0, 0.5)));
        startAnim.Duration = CycleDurationSec * 0.55;
        startAnim.TimingFunction = CAMediaTimingFunction.FromName(CAMediaTimingFunction.EaseInEaseOut);

        var endAnim = CABasicAnimation.FromKeyPath("endPoint");
        endAnim.SetFrom(NSValue.FromCGPoint(new CGPoint(1.0, 0.5)));
        endAnim.SetTo(NSValue.FromCGPoint(new CGPoint(2.6, 0.5)));
        endAnim.Duration = CycleDurationSec * 0.55;
        endAnim.TimingFunction = CAMediaTimingFunction.FromName(CAMediaTimingFunction.EaseInEaseOut);

        var group = new CAAnimationGroup
        {
            Animations = [startAnim, endAnim],
            Duration = CycleDurationSec,
            RepeatCount = float.PositiveInfinity,
            RemovedOnCompletion = false,
        };
        _gradientLayer.AddAnimation(group, SheenAnimKey);
    }

    private static CGColor ToCGColor(MauiColor c) =>
        new((nfloat)c.Red, (nfloat)c.Green, (nfloat)c.Blue, (nfloat)c.Alpha);
}

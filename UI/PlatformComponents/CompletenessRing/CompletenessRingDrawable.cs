using Microsoft.Maui.Graphics;
using MostaqlK.UI.DesignSystem.Tokens;

namespace MostaqlK.UI.PlatformComponents.CompletenessRing;

/// <summary>
/// The reference-profile ring: a track circle in the theme's hairline colour and a brand arc whose
/// swept angle IS the filled share of the canon (v4 <c>profile.html</c> .arc, :399-401 and :86-88).
/// <para>
/// It owns no timer and no animation — the figure is a pure function of the measurement, so a page
/// change invalidates once and nothing ever runs per frame. That is also why this unit cannot break an
/// animation-safety rule: there is no tick to throw from. The mockup's 450 ms dash-offset transition is
/// the one effect deliberately not ported, because <c>MotionPreferences</c> has to be asked for a motion
/// that adds no information.
/// </para>
/// </summary>
public sealed class CompletenessRingDrawable : IDrawable
{
    private double _ratio;

    /// <summary>Filled share of the reference file, 0..1. Values outside the range are clamped, not rejected.</summary>
    public double Ratio
    {
        get => _ratio;
        set => _ratio = Math.Clamp(value, 0d, 1d);
    }

    /// <summary>Ring thickness in device-independent pixels; non-positive means proportional (the mockup's 7px at 168px).</summary>
    public float StrokeThickness { get; set; } = -1f;

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        var diameter = Math.Min(dirtyRect.Width, dirtyRect.Height);
        var stroke = StrokeThickness > 0 ? StrokeThickness : Math.Max(3f, diameter * 0.042f);
        var radius = (diameter / 2f) - (stroke / 2f) - 1f;
        if (radius <= 2f)
        {
            return;
        }

        var cx = dirtyRect.Center.X;
        var cy = dirtyRect.Center.Y;

        canvas.Antialias = true;

        // var(--line): the unfilled part of the reference, always visible so an empty ring reads as a
        // whole circle of work rather than as a control that failed to draw.
        canvas.StrokeColor = ThemeTokens.Border;
        canvas.StrokeSize = stroke;
        canvas.DrawCircle(cx, cy, radius);

        if (_ratio <= 0.001)
        {
            return;
        }

        // var(--brand): the live source ramp, so a source morph repaints this ring with no code of its
        // own — the same rule the radar's discovery ring follows.
        canvas.StrokeLineCap = LineCap.Round;
        canvas.StrokeColor = MostaqlK.UI.DesignSystem.BrandTokens.BrandPalette.Brand;
        canvas.DrawArc(
            cx - radius,
            cy - radius,
            radius * 2f,
            radius * 2f,
            90f,
            90f - (float)(_ratio * 360d),
            true,
            false);
        canvas.StrokeLineCap = LineCap.Butt;
    }
}

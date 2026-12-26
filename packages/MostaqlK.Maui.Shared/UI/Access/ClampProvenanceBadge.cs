using Microsoft.Maui.Controls;
using MostaqlK.Core.Configuration;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.Tokens;

namespace MostaqlK.UI.Access;

/// <summary>
/// ADR-0021 clamping-provenance badge for settings surfaces. Renders the
/// <see cref="ConfigClampOutcome"/> of an <see cref="EffectiveNumericResolution"/>:
/// safety/surface/channel clamps are neutral explanatory hints and NEVER carry
/// an upgrade CTA; only <see cref="ConfigClampOutcome.ConfigClampedByPlan"/>
/// renders the upgrade affordance, fired through
/// <see cref="IAccessUpgradeHandler.HandleBoundUpgradeAsync"/>.
/// </summary>
public sealed class ClampProvenanceBadge : Border
{
    /// <summary>The resolution to present; <see langword="null"/> collapses the badge.</summary>
    public static readonly BindableProperty ResolutionProperty = BindableProperty.Create(
        nameof(Resolution), typeof(EffectiveNumericResolution), typeof(ClampProvenanceBadge),
        propertyChanged: OnResolutionChanged);

    /// <summary>Host upgrade seam for plan-layer clamps.</summary>
    public static readonly BindableProperty UpgradeHandlerProperty = BindableProperty.Create(
        nameof(UpgradeHandler), typeof(IAccessUpgradeHandler), typeof(ClampProvenanceBadge),
        propertyChanged: OnResolutionChanged);

    public EffectiveNumericResolution? Resolution
    {
        get => (EffectiveNumericResolution?)GetValue(ResolutionProperty);
        set => SetValue(ResolutionProperty, value);
    }

    public IAccessUpgradeHandler? UpgradeHandler
    {
        get => (IAccessUpgradeHandler?)GetValue(UpgradeHandlerProperty);
        set => SetValue(UpgradeHandlerProperty, value);
    }

    public ClampProvenanceBadge()
    {
        StrokeThickness = 1;
        Padding = new Thickness(DesignTokens.Spacing.XS, 2);
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
        {
            CornerRadius = new CornerRadius(DesignTokens.CornerRadius.Small),
        };
        IsVisible = false;
    }

    private static void OnResolutionChanged(BindableObject bindable, object? oldValue, object? newValue)
    {
        if (bindable is ClampProvenanceBadge badge)
        {
            badge.Rebuild();
        }
    }

    private void Rebuild()
    {
        if (Resolution is not { } resolution)
        {
            IsVisible = false;
            Content = null;
            return;
        }

        switch (resolution.Outcome)
        {
            case ConfigClampOutcome.ConfigUnclamped:
                IsVisible = false;
                Content = null;
                return;

            case ConfigClampOutcome.ConfigClampedBySafety safety:
                Present($"محدود بحد أمان ({LayerName(safety.Layer)}): {resolution.Effective.Value}",
                    tone: ThemeTokens.TextSecondary, onTap: null);
                return;

            case ConfigClampOutcome.ConfigClampedBySurface surface:
                Present($"محدود بحد المضيف ({surface.EnvelopeId}): {resolution.Effective.Value}",
                    tone: ThemeTokens.TextSecondary, onTap: null);
                return;

            case ConfigClampOutcome.ConfigDisjointFallback disjoint:
                Present($"تعارض حدود ({LayerName(disjoint.MinOwner)}/{LayerName(disjoint.MaxOwner)}) — طُبّق الحد الأشد",
                    tone: ThemeTokens.Warning, onTap: null);
                return;

            case ConfigClampOutcome.ConfigClampedByPlan plan:
                // The ONLY outcome allowed to carry an upgrade affordance.
                Present($"محدود بالباقة الحالية: {resolution.Effective.Value}",
                    tone: ThemeTokens.Accent,
                    onTap: UpgradeHandler is null
                        ? null
                        : () => _ = UpgradeHandler.HandleBoundUpgradeAsync(
                            plan, resolution.Key, resolution));
                return;

            default:
                throw new InvalidOperationException($"Unhandled ConfigClampOutcome: {resolution.Outcome.GetType().Name}");
        }
    }

    private void Present(string text, Color tone, Action? onTap)
    {
        Stroke = tone;
        var label = new Label { Text = text, FontSize = 11, TextColor = tone };
        if (onTap is not null)
        {
            var tap = new TapGestureRecognizer { Command = new Command(onTap) };
            label.GestureRecognizers.Add(tap);
        }

        Content = label;
        IsVisible = true;
    }

    private static string LayerName(BoundLimitingLayer layer) => layer switch
    {
        BoundLimitingLayer.System => "النظام",
        BoundLimitingLayer.Source => "المصدر",
        BoundLimitingLayer.Surface => "المضيف",
        BoundLimitingLayer.ChannelEnvironment => "القناة",
        BoundLimitingLayer.Plan => "الباقة",
        BoundLimitingLayer.User => "المستخدم",
        _ => layer.ToString(),
    };
}

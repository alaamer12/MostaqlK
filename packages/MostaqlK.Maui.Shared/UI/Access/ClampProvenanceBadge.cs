using Microsoft.Maui.Controls;
using MostaqlK.Core;
using MostaqlK.Core.Configuration;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.Tokens;

namespace MostaqlK.UI.Access;

/// <summary>
/// ADR-0021 clamping-provenance badge for settings surfaces. Renders the
/// <see cref="ConfigClampOutcome"/> of an <see cref="EffectiveNumericResolution"/>
/// via exhaustive Dunet <c>.Match(...)</c>: safety/surface/channel clamps are
/// neutral explanatory hints and NEVER carry an upgrade CTA; only
/// <see cref="ConfigClampOutcome.ConfigClampedByPlan"/> renders the upgrade
/// affordance, fired through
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
            Hide();
            return;
        }

        resolution.Outcome.Match(
            _ => Hide(),
            safety => Present(
                $"محدود بحد أمان ({LayerName(safety.Layer)}): {resolution.Effective.Value}",
                ThemeTokenKeys.TextSecondary,
                onTap: null),
            surface => Present(
                $"محدود بحد المضيف ({surface.EnvelopeId}): {resolution.Effective.Value}",
                ThemeTokenKeys.TextSecondary,
                onTap: null),
            plan => Present(
                $"محدود بالباقة الحالية: {resolution.Effective.Value}",
                ThemeTokenKeys.Brand,
                onTap: UpgradeHandler is null
                    ? null
                    : () => FireBoundUpgradeSafe(plan, resolution)),
            disjoint => Present(
                $"تعارض حدود ({LayerName(disjoint.MinOwner)}/{LayerName(disjoint.MaxOwner)}) — طُبّق الحد الأشد",
                ThemeTokenKeys.Warning,
                onTap: null));
    }

    private void Hide()
    {
        IsVisible = false;
        Content = null;
    }

    private void Present(string text, string toneKey, Action? onTap)
    {
        this.SetDynamicResource(StrokeProperty, toneKey);
        var label = new Label { Text = text, FontSize = 11 };
        label.SetDynamicResource(Label.TextColorProperty, toneKey);
        if (onTap is not null)
        {
            var tap = new TapGestureRecognizer { Command = new Command(onTap) };
            label.GestureRecognizers.Add(tap);
        }

        Content = label;
        IsVisible = true;
    }

    private void FireBoundUpgradeSafe(
        ConfigClampOutcome.ConfigClampedByPlan plan,
        EffectiveNumericResolution resolution)
    {
        _ = RunBoundUpgradeAsync(plan, resolution);
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "bound upgrade handler failure logged without crashing UI")]
    private async Task RunBoundUpgradeAsync(
        ConfigClampOutcome.ConfigClampedByPlan plan,
        EffectiveNumericResolution resolution)
    {
        if (UpgradeHandler is not { } handler)
        {
            return;
        }

        try
        {
            await handler.HandleBoundUpgradeAsync(plan, resolution.Key, resolution).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            InteractionLogger.Fault(PlainString.From("ClampProvenanceBadge.HandleBoundUpgrade"), ex);
        }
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

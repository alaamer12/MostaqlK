using Microsoft.Maui.Controls;
using MostaqlK.Core;
using MostaqlK.Core.Access;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.Tokens;

namespace MostaqlK.UI.Access;

/// <summary>
/// ADR-0021 access gate: renders the gated content only when the
/// <see cref="AccessVerdict"/> allows it, and renders the verdict-appropriate
/// surface otherwise. The verdict is interpreted exhaustively via Dunet
/// <c>.Match(...)</c> — hosts never re-derive precedence and never see souls.
/// <para>
/// Paywall discipline is structural, not cosmetic:
/// <see cref="AccessVerdict.AccessHidden"/> renders an empty view (zero-leak);
/// <see cref="AccessVerdict.AccessForbidden"/> and
/// <see cref="AccessVerdict.AccessUnsupportedOnHost"/> render neutral notices
/// with no upgrade CTA; only <see cref="AccessVerdict.AccessRequiresUpgrade"/>
/// and <see cref="AccessVerdict.AccessQuotaExceeded"/> offer remediation, and
/// only through <see cref="IAccessUpgradeHandler"/>.
/// </para>
/// </summary>
public sealed class AccessGateView : ContentView
{
    /// <summary>The evaluated verdict. <see langword="null"/> renders nothing (not yet evaluated).</summary>
    public static readonly BindableProperty VerdictProperty = BindableProperty.Create(
        nameof(Verdict), typeof(AccessVerdict), typeof(AccessGateView),
        propertyChanged: OnVerdictChanged);

    /// <summary>The feature content shown when the verdict allows access.</summary>
    public static readonly BindableProperty GatedContentProperty = BindableProperty.Create(
        nameof(GatedContent), typeof(View), typeof(AccessGateView),
        propertyChanged: OnVerdictChanged);

    /// <summary>Host upgrade seam; required for upgrade/quota CTAs to do anything.</summary>
    public static readonly BindableProperty UpgradeHandlerProperty = BindableProperty.Create(
        nameof(UpgradeHandler), typeof(IAccessUpgradeHandler), typeof(AccessGateView));

    /// <summary>Command fired with the picked <see cref="SourceId"/> on <c>UnavailableBySource</c>.</summary>
    public static readonly BindableProperty SuggestedSourceSelectedCommandProperty = BindableProperty.Create(
        nameof(SuggestedSourceSelectedCommand), typeof(Command<SourceId>), typeof(AccessGateView));

    public AccessVerdict? Verdict
    {
        get => (AccessVerdict?)GetValue(VerdictProperty);
        set => SetValue(VerdictProperty, value);
    }

    public View? GatedContent
    {
        get => (View?)GetValue(GatedContentProperty);
        set => SetValue(GatedContentProperty, value);
    }

    public IAccessUpgradeHandler? UpgradeHandler
    {
        get => (IAccessUpgradeHandler?)GetValue(UpgradeHandlerProperty);
        set => SetValue(UpgradeHandlerProperty, value);
    }

    public Command<SourceId>? SuggestedSourceSelectedCommand
    {
        get => (Command<SourceId>?)GetValue(SuggestedSourceSelectedCommandProperty);
        set => SetValue(SuggestedSourceSelectedCommandProperty, value);
    }

    private bool _hardRedirectFired;

    private static void OnVerdictChanged(BindableObject bindable, object? oldValue, object? newValue)
    {
        if (bindable is AccessGateView view)
        {
            view.Rebuild();
        }
    }

    private void Rebuild()
    {
        _hardRedirectFired = false;
        Content = Verdict is null
            ? null
            : Verdict.Match<View?>(
                _ => GatedContent,
                WrapDegraded,
                RenderRequiresUpgrade,
                RenderQuotaExceeded,
                RenderUnavailableBySource,
                unsupported => Panel(
                    unsupported.Requirement.ToString(),
                    body: string.Empty,
                    toneKey: ThemeTokenKeys.TextSecondary),
                forbidden => Panel(
                    $"تم رفض الوصول ({forbidden.Policy}). {RemediationLabel(forbidden.Remediation)}",
                    body: string.Empty,
                    toneKey: ThemeTokenKeys.TextSecondary),
                _ => null); // zero-leak: indistinguishable from absent
    }

    private View WrapDegraded(AccessVerdict.AccessDegraded degraded)
    {
        if (GatedContent is null)
        {
            return new ContentView();
        }

        var caveats = new VerticalStackLayout { Spacing = DesignTokens.Spacing.XS };
        foreach (var caveat in degraded.Caveats)
        {
            var label = new Label
            {
                Text = caveat.Message.ToString(),
                FontSize = 12,
            };
            label.SetDynamicResource(Label.TextColorProperty, ThemeTokenKeys.TextSecondary);
            caveats.Children.Add(label);
        }

        return new VerticalStackLayout
        {
            Spacing = DesignTokens.Spacing.XS,
            Children = { GatedContent, caveats },
        };
    }

    private View RenderRequiresUpgrade(AccessVerdict.AccessRequiresUpgrade verdict)
    {
        var panel = Panel(
            title: verdict.Message?.ToString() ?? "هذه الميزة تتطلب باقة أعلى.",
            body: $"الباقة المطلوبة: {verdict.RequiredPlan}",
            toneKey: ThemeTokenKeys.Warning);

        switch (verdict.Presentation)
        {
            case UpgradePresentationMode.LockedBadge:
                if (GatedContent is null)
                {
                    return panel;
                }

                // Feature stays visible; a badge marks it plan-gated and routes taps.
                return new Grid
                {
                    Children =
                    {
                        GatedContent,
                        BadgeStrip("ميزة الباقة", ThemeTokenKeys.Warning,
                            onTap: () => FireUpgradeSafe(verdict)),
                    },
                };

            case UpgradePresentationMode.InteractivePreview:
                return GatedContent is null
                    ? panel
                    : new VerticalStackLayout
                    {
                        Spacing = DesignTokens.Spacing.S,
                        Children = { GatedContent, UpgradeButton(verdict) },
                    };

            case UpgradePresentationMode.BlurredOverlay:
                var overlay = new Grid
                {
                    Children =
                    {
                        new VerticalStackLayout
                        {
                            Spacing = DesignTokens.Spacing.S,
                            VerticalOptions = LayoutOptions.Center,
                            HorizontalOptions = LayoutOptions.Center,
                            Padding = new Thickness(DesignTokens.Spacing.M),
                            Children = { panel, UpgradeButton(verdict) },
                        },
                    },
                };
                overlay.SetDynamicResource(BackgroundColorProperty, "Scrim");

                return new Grid
                {
                    Children =
                    {
                        GatedContent ?? new ContentView(),
                        overlay,
                    },
                };

            case UpgradePresentationMode.HardRedirect:
                if (!_hardRedirectFired)
                {
                    _hardRedirectFired = true;
                    FireUpgradeSafe(verdict);
                }

                return panel;

            default:
                throw new ArgumentOutOfRangeException(
                    nameof(verdict), verdict.Presentation, "Unhandled UpgradePresentationMode.");
        }
    }

    private View RenderQuotaExceeded(AccessVerdict.AccessQuotaExceeded verdict)
    {
        var panel = Panel(
            title: "تم استنفاد حد الاستخدام",
            body: $"المؤشر {verdict.Metric}: {verdict.Used.Value}/{verdict.Limit.Value} — يتجدد في \u2066{verdict.ResetAtUtc}\u2069.",
            toneKey: ThemeTokenKeys.Danger);

        var upgrade = new PressableButton
        {
            Text = "ترقية أو شحن الرصيد",
        };
        upgrade.SetDynamicResource(Button.BackgroundColorProperty, ThemeTokenKeys.Brand);
        upgrade.SetDynamicResource(Button.TextColorProperty, ThemeTokenKeys.OnBrand);
        upgrade.Clicked += (_, _) => FireQuotaSafe(verdict);

        return new VerticalStackLayout
        {
            Spacing = DesignTokens.Spacing.S,
            Children = { panel, upgrade },
        };
    }

    private View RenderUnavailableBySource(AccessVerdict.AccessUnavailableBySource verdict)
    {
        var stack = new VerticalStackLayout { Spacing = DesignTokens.Spacing.S };
        stack.Children.Add(Panel(
            verdict.Reason.ToString(), body: string.Empty, toneKey: ThemeTokenKeys.TextSecondary));

        foreach (var source in verdict.SuggestedSources)
        {
            var suggestion = new PressableButton
            {
                Text = $"جرّب {source}",
            };
            suggestion.SetDynamicResource(Button.BackgroundColorProperty, ThemeTokenKeys.BrandSoft);
            suggestion.SetDynamicResource(Button.TextColorProperty, ThemeTokenKeys.Brand);
            var picked = source;
            suggestion.Clicked += (_, _) => SuggestedSourceSelectedCommand?.Execute(picked);
            stack.Children.Add(suggestion);
        }

        return stack;
    }

    private static View Panel(string title, string body, string toneKey)
    {
        var titleLabel = new Label { Text = title, FontAttributes = FontAttributes.Bold };
        titleLabel.SetDynamicResource(Label.TextColorProperty, ThemeTokenKeys.TextPrimary);

        var bodyLabel = new Label
        {
            Text = body,
            FontSize = 12,
            IsVisible = body.Length > 0,
        };
        bodyLabel.SetDynamicResource(Label.TextColorProperty, ThemeTokenKeys.TextSecondary);

        var border = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
            {
                CornerRadius = new CornerRadius(DesignTokens.CornerRadius.Default),
            },
            Padding = new Thickness(DesignTokens.Spacing.M),
            Content = new VerticalStackLayout
            {
                Spacing = DesignTokens.Spacing.XS,
                Children = { titleLabel, bodyLabel },
            },
        };
        border.SetDynamicResource(Border.StrokeProperty, toneKey);
        return border;
    }

    private static View BadgeStrip(string text, string toneKey, Action onTap)
    {
        var label = new Label { Text = text, FontSize = 11 };
        label.SetDynamicResource(Label.TextColorProperty, toneKey);

        var badge = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
            {
                CornerRadius = new CornerRadius(DesignTokens.CornerRadius.Small),
            },
            Padding = new Thickness(DesignTokens.Spacing.XS, 2),
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.End,
            Content = label,
        };
        badge.SetDynamicResource(Border.StrokeProperty, toneKey);
        badge.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(onTap) });
        return badge;
    }

    private View UpgradeButton(AccessVerdict.AccessRequiresUpgrade verdict)
    {
        var button = new PressableButton
        {
            Text = "الترقية لفتح الميزة",
        };
        button.SetDynamicResource(Button.BackgroundColorProperty, ThemeTokenKeys.Brand);
        button.SetDynamicResource(Button.TextColorProperty, ThemeTokenKeys.OnBrand);
        button.Clicked += (_, _) => FireUpgradeSafe(verdict);
        return button;
    }

    private void FireUpgradeSafe(AccessVerdict.AccessRequiresUpgrade verdict)
    {
        _ = RunUpgradeAsync(verdict);
    }

    private void FireQuotaSafe(AccessVerdict.AccessQuotaExceeded verdict)
    {
        _ = RunQuotaAsync(verdict);
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "upgrade handler failure logged without crashing UI")]
    private async Task RunUpgradeAsync(AccessVerdict.AccessRequiresUpgrade verdict)
    {
        if (UpgradeHandler is not { } handler)
        {
            return;
        }

        try
        {
            await handler.HandleUpgradeAsync(verdict).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            InteractionLogger.Fault(PlainString.From("AccessGateView.HandleUpgrade"), ex);
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "quota upgrade handler failure logged without crashing UI")]
    private async Task RunQuotaAsync(AccessVerdict.AccessQuotaExceeded verdict)
    {
        if (UpgradeHandler is not { } handler)
        {
            return;
        }

        try
        {
            await handler.HandleQuotaAsync(verdict).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            InteractionLogger.Fault(PlainString.From("AccessGateView.HandleQuota"), ex);
        }
    }

    private static string RemediationLabel(RemediationAction remediation) => remediation switch
    {
        RemediationAction.ContactAdmin => "تواصل مع المسؤول.",
        RemediationAction.VerifyAccount => "تحقّق من حسابك.",
        RemediationAction.SuggestSources => "جرّب مصدرًا آخر.",
        RemediationAction.TriggerUpgrade => "يتطلب ترقية الباقة.",
        RemediationAction.ShowQuotaUpgrade => "يتطلب ترقية أو شحن الرصيد.",
        RemediationAction.None => string.Empty,
        _ => string.Empty,
    };
}

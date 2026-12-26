using Microsoft.Maui.Controls;
using MostaqlK.Core.Access;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem;
using MostaqlK.UI.DesignSystem.Tokens;

namespace MostaqlK.UI.Access;

/// <summary>
/// ADR-0021 access gate: renders the gated content only when the
/// <see cref="AccessVerdict"/> allows it, and renders the verdict-appropriate
/// surface otherwise. The verdict is interpreted exhaustively — hosts never
/// re-derive precedence and never see souls.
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
        Content = Verdict switch
        {
            null => null,
            AccessVerdict.AccessHidden => null, // zero-leak: indistinguishable from absent
            AccessVerdict.AccessAllowed => GatedContent,
            AccessVerdict.AccessDegraded degraded => WrapDegraded(degraded),
            AccessVerdict.AccessRequiresUpgrade upgrade => RenderRequiresUpgrade(upgrade),
            AccessVerdict.AccessQuotaExceeded quota => RenderQuotaExceeded(quota),
            AccessVerdict.AccessUnavailableBySource unavailable => RenderUnavailableBySource(unavailable),
            AccessVerdict.AccessUnsupportedOnHost unsupported => Panel(
                unsupported.Requirement.ToString(), body: string.Empty, tone: ThemeTokens.TextSecondary),
            AccessVerdict.AccessForbidden forbidden => Panel(
                $"تم رفض الوصول ({forbidden.Policy}). {forbidden.Remediation}",
                body: string.Empty, tone: ThemeTokens.TextSecondary),
            _ => throw new InvalidOperationException($"Unhandled AccessVerdict variant: {Verdict?.GetType().Name}"),
        };
    }

    private View WrapDegraded(AccessVerdict.AccessDegraded degraded)
    {
        if (GatedContent is null)
        {
            return GatedContent ?? new ContentView();
        }

        var caveats = new VerticalStackLayout { Spacing = DesignTokens.Spacing.XS };
        foreach (var caveat in degraded.Caveats)
        {
            caveats.Children.Add(new Label
            {
                Text = caveat.Message.ToString(),
                FontSize = 12,
                TextColor = ThemeTokens.TextSecondary,
            });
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
            tone: ThemeTokens.Warning);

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
                        BadgeStrip("ميزة الباقة", ThemeTokens.Warning,
                            onTap: () => _ = FireUpgrade(verdict)),
                    },
                };

            case UpgradePresentationMode.InteractivePreview:
                // Content renders; the upgrade affordance sits alongside — hosts
                // wrap interactive actions through IAccessUpgradeHandler themselves.
                return GatedContent is null
                    ? panel
                    : new VerticalStackLayout
                    {
                        Spacing = DesignTokens.Spacing.S,
                        Children = { GatedContent, UpgradeButton(verdict) },
                    };

            case UpgradePresentationMode.BlurredOverlay:
                // Scrim approximation of the blur: content stays mounted but is
                // covered by a translucent panel carrying the CTA.
                return new Grid
                {
                    Children =
                    {
                        GatedContent ?? new ContentView(),
                        new Grid
                        {
                            BackgroundColor = ThemeTokens.Scrim,
                            Children = { panel },
                        },
                    },
                };

            case UpgradePresentationMode.HardRedirect:
                // Navigate once per verdict instance; the host handler owns the
                // actual paywall surface.
                if (!_hardRedirectFired)
                {
                    _hardRedirectFired = true;
                    _ = FireUpgrade(verdict);
                }

                return panel;

            default:
                throw new InvalidOperationException($"Unhandled UpgradePresentationMode: {verdict.Presentation}");
        }
    }

    private View RenderQuotaExceeded(AccessVerdict.AccessQuotaExceeded verdict)
    {
        var panel = Panel(
            title: "تم استنفاد حد الاستخدام",
            body: $"المقاس {verdict.Metric}: {verdict.Used.Value}/{verdict.Limit.Value} — يتجدد في {verdict.ResetAtUtc}.",
            tone: ThemeTokens.Danger);

        var upgrade = new PressableButton
        {
            Text = "ترقية أو شحن الرصيد",
            BackgroundColor = ThemeTokens.Accent,
            TextColor = ThemeTokens.Background,
        };
        upgrade.Clicked += async (_, _) =>
        {
            if (UpgradeHandler is not null)
            {
                await UpgradeHandler.HandleQuotaAsync(verdict).ConfigureAwait(false);
            }
        };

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
            verdict.Reason.ToString(), body: string.Empty, tone: ThemeTokens.TextSecondary));

        foreach (var source in verdict.SuggestedSources)
        {
            var suggestion = new PressableButton
            {
                Text = $"جرّب {source}",
                BackgroundColor = ThemeTokens.AccentSoft,
                TextColor = ThemeTokens.Accent,
            };
            var picked = source;
            suggestion.Clicked += (_, _) => SuggestedSourceSelectedCommand?.Execute(picked);
            stack.Children.Add(suggestion);
        }

        return stack;
    }

    private static View Panel(string title, string body, Color tone) => new Border
    {
        Stroke = tone,
        StrokeThickness = 1,
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
        {
            CornerRadius = new CornerRadius(DesignTokens.CornerRadius.Default),
        },
        Padding = new Thickness(DesignTokens.Spacing.M),
        Content = new VerticalStackLayout
        {
            Spacing = DesignTokens.Spacing.XS,
            Children =
            {
                new Label { Text = title, FontAttributes = FontAttributes.Bold, TextColor = ThemeTokens.TextPrimary },
                new Label
                {
                    Text = body,
                    FontSize = 12,
                    TextColor = ThemeTokens.TextSecondary,
                    IsVisible = body.Length > 0,
                },
            },
        },
    };

    private static View BadgeStrip(string text, Color tone, Action onTap)
    {
        var badge = new Border
        {
            Stroke = tone,
            StrokeThickness = 1,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle
            {
                CornerRadius = new CornerRadius(DesignTokens.CornerRadius.Small),
            },
            Padding = new Thickness(DesignTokens.Spacing.XS, 2),
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.End,
            Content = new Label { Text = text, FontSize = 11, TextColor = tone },
        };
        badge.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(onTap) });
        return badge;
    }

    private View UpgradeButton(AccessVerdict.AccessRequiresUpgrade verdict)
    {
        var button = new PressableButton
        {
            Text = "الترقية لفتح الميزة",
            BackgroundColor = ThemeTokens.Accent,
            TextColor = ThemeTokens.Background,
        };
        button.Clicked += async (_, _) => await FireUpgrade(verdict).ConfigureAwait(false);
        return button;
    }

    private async Task FireUpgrade(AccessVerdict.AccessRequiresUpgrade verdict)
    {
        if (UpgradeHandler is not null)
        {
            await UpgradeHandler.HandleUpgradeAsync(verdict).ConfigureAwait(false);
        }
    }
}

using CommunityToolkit.Maui.Behaviors;
using CommunityToolkit.Maui.Core;
using Microsoft.Maui.Controls;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.Tokens;

namespace MostaqlK.UI.Chrome;

/// <summary>
/// Keeps the native OS status bar color and icon polarity synchronized with
/// <see cref="ThemeTokens"/> by attaching and updating
/// <see cref="StatusBarBehavior"/> (<c>CommunityToolkit.Maui</c>) with
/// <see cref="StatusBarApplyOn.OnPageNavigatedTo"/>.
/// </summary>
public static class StatusBarSync
{
    /// <summary>Attaches live status-bar theme synchronization directly to <paramref name="page"/>.</summary>
    public static void Attach(Page page, string colorTokenKey = "SurfaceCard")
    {
        ArgumentNullException.ThrowIfNull(page);

        // StatusBarBehavior is annotated iOS-only in CommunityToolkit.Maui, but the toolkit
        // implements it for Android as well and this app ships only android + ios targets —
        // the net11.0-ios TFM's analyzer-visible platform surface includes maccatalyst, which
        // is not a shipped target, so CA1416 cannot be satisfied by a runtime guard here.
#pragma warning disable CA1416 // StatusBarBehavior: ios-annotated, also works on Android; maccatalyst is not a mobile target.
        var behavior = page.Behaviors.OfType<StatusBarBehavior>().FirstOrDefault();
        if (behavior is null)
        {
            behavior = new StatusBarBehavior
            {
                ApplyOn = StatusBarApplyOn.OnPageNavigatedTo,
            };
            page.Behaviors.Add(behavior);
        }

        void Apply()
        {
            var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
            behavior.StatusBarColor = ThemeTokens.Get(PlainString.From(colorTokenKey));
            behavior.StatusBarStyle = isDark
                ? StatusBarStyle.LightContent
                : StatusBarStyle.DarkContent;
        }

        void OnRequestedThemeChanged(object? sender, AppThemeChangedEventArgs e) => Apply();

        page.Loaded += (_, _) =>
        {
            ThemeTokens.TokensChanged -= Apply;
            ThemeTokens.TokensChanged += Apply;
            if (Application.Current is { } app)
            {
                app.RequestedThemeChanged -= OnRequestedThemeChanged;
                app.RequestedThemeChanged += OnRequestedThemeChanged;
            }

            Apply();
        };

        page.Unloaded += (_, _) =>
        {
            ThemeTokens.TokensChanged -= Apply;
            if (Application.Current is { } app)
            {
                app.RequestedThemeChanged -= OnRequestedThemeChanged;
            }
        };

        Apply();
#pragma warning restore CA1416
    }

    /// <summary>
    /// Attaches live status-bar sync once <paramref name="host"/> is mounted inside a <see cref="Page"/>
    /// (used by reusable scaffolds such as <see cref="TabScaffold"/>).
    /// </summary>
    public static void AttachToHost(View host, string colorTokenKey = "SurfaceCard")
    {
        ArgumentNullException.ThrowIfNull(host);

        var attached = false;
        host.Loaded += (_, _) =>
        {
            if (attached)
            {
                return;
            }

            for (Element? node = host; node is not null; node = node.Parent)
            {
                if (node is Page page)
                {
                    attached = true;
                    Attach(page, colorTokenKey);
                    return;
                }
            }
        };
    }
}

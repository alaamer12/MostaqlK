using System.Collections.Generic;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using MostaqlK.Types.Primitives;

namespace MostaqlK.UI.DesignSystem.Tokens;

/// <summary>
/// The theme-only counterpart to <see cref="BrandTokens.BrandPalette"/>: writes every
/// <see cref="NeutralTokenSet"/> color (and its SolidColorBrush twin) into the application ROOT
/// resource dictionary so <c>{DynamicResource …}</c> consumers repaint on a theme flip, and
/// exposes the same values to draw/chrome code that cannot use DynamicResource.
/// <para>
/// Neutral values never vary by source; a source swap does not touch this table. Initialize runs
/// once from the <c>App</c> constructor immediately after <see cref="BrandTokens.BrandPalette.Initialize"/>,
/// before any window exists.
/// </para>
/// </summary>
public static class ThemeTokens
{
    private static readonly Dictionary<string, Color> ColorCache = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, SolidColorBrush> BrushCache = new(StringComparer.Ordinal);

    private static Application? _app;
    private static bool? _lastAppliedIsDark;
    private static bool _hasApplied;

    /// <summary>Raised after a theme flip rewrote the token values. Imperative painters
    /// (settings rows, native chrome) subscribe on their on-screen lifetime.</summary>
    public static event Action? TokensChanged;

    public static void Initialize(Application app)
    {
        if (!ReferenceEquals(_app, app))
        {
            if (_app is { } old)
            {
                old.RequestedThemeChanged -= OnRequestedThemeChanged;
            }

            _app = app;
            app.RequestedThemeChanged += OnRequestedThemeChanged;
        }

        Apply();
    }

    private static void OnRequestedThemeChanged(object? sender, AppThemeChangedEventArgs e) => Apply();

    /// <summary>Copies the current-theme token table and brush twins into the supplied dictionary.</summary>
    public static void ApplyToResources(ResourceDictionary resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        var isDark = _app?.RequestedTheme == AppTheme.Dark;
        foreach (var token in NeutralTokenSet.All)
        {
            var color = Parse(isDark ? token.Dark : token.Light);
            ColorCache[token.Name] = color;

            if (!resources.TryGetValue(token.Name, out var existingColorObj)
                || existingColorObj is not Color existingColor
                || !existingColor.Equals(color))
            {
                resources[token.Name] = color;
            }

            if (NeutralTokenSet.BrushTokens.Contains(token.Name))
            {
                var brushKey = token.Name + "Brush";
                if (resources.TryGetValue(brushKey, out var existingBrushObj)
                    && existingBrushObj is SolidColorBrush existingBrush)
                {
                    if (!existingBrush.Color.Equals(color))
                    {
                        existingBrush.Color = color;
                    }

                    BrushCache[token.Name] = existingBrush;
                }
                else
                {
                    var brush = new SolidColorBrush(color);
                    BrushCache[token.Name] = brush;
                    resources[brushKey] = brush;
                }
            }
        }
    }

    private static void Apply()
    {
        // Resource-dictionary mutation and DynamicResource re-resolution are UI-thread work;
        // AppThemeChanged can arrive off the UI thread on some platforms.
        if (!MainThread.IsMainThread)
        {
            MainThread.BeginInvokeOnMainThread(Apply);
            return;
        }

        if (_app is not { } app)
        {
            return;
        }

        var isDark = app.RequestedTheme == AppTheme.Dark;
        if (_hasApplied && _lastAppliedIsDark == isDark)
        {
            return;
        }

        _hasApplied = true;
        _lastAppliedIsDark = isDark;

        ApplyToResources(app.Resources);
        TokensChanged?.Invoke();
    }

    /// <summary>Current-theme color for a token name (Transparent for an unknown name — fails
    /// visibly instead of silently pinning a stale value).</summary>
    public static Color Get(PlainString name) => GetCore(name.Value);

    private static Color GetCore(string name)
    {
        if (ColorCache.TryGetValue(name, out var cached))
        {
            return cached;
        }

        if (NeutralTokenSet.Find(PlainString.From(name)) is not { } token)
        {
            return Colors.Transparent;
        }

        var value = Parse(_app?.RequestedTheme == AppTheme.Dark ? token.Dark : token.Light);
        ColorCache[name] = value;
        return value;
    }

    /// <summary>Current-theme brush for a Brush token; a fresh brush for a Color-only token.</summary>
    public static SolidColorBrush GetBrush(PlainString name) =>
        BrushCache.TryGetValue(name.Value, out var brush) ? brush : new SolidColorBrush(Get(name));

    private static Color Parse(string hex) =>
        Color.TryParse(hex, out var color) ? color : Colors.Transparent;

    // Typed getters for C# consumers. XAML uses the DynamicResource keys directly.
    public static Color Background => GetCore(nameof(Background));
    public static Color BackgroundChrome => GetCore(nameof(BackgroundChrome));
    public static Color Surface => GetCore(nameof(Surface));
    public static Color SurfacePage => GetCore(nameof(SurfacePage));
    public static Color SurfaceCard => GetCore(nameof(SurfaceCard));
    public static Color SurfaceElevated => GetCore(nameof(SurfaceElevated));
    public static Color SurfaceRaised => GetCore(nameof(SurfaceRaised));
    public static Color SurfaceSunken => GetCore(nameof(SurfaceSunken));
    public static Color SurfaceHover => GetCore(nameof(SurfaceHover));
    public static Color SurfaceField => GetCore(nameof(SurfaceField));
    public static Color SurfaceDeep => GetCore(nameof(SurfaceDeep));
    public static Color SurfaceTooltip => GetCore(nameof(SurfaceTooltip));
    public static Color DangerSoft => GetCore(nameof(DangerSoft));
    public static Color WarningSoft => GetCore(nameof(WarningSoft));
    public static Color PositiveSoft => GetCore(nameof(PositiveSoft));
    public static Color Hairline => GetCore(nameof(Hairline));
    public static Color TextPrimary => GetCore(nameof(TextPrimary));
    public static Color TextStrong => GetCore(nameof(TextStrong));
    public static Color TextSecondary => GetCore(nameof(TextSecondary));
    public static Color TextSecondaryStrong => GetCore(nameof(TextSecondaryStrong));
    public static Color TextMuted => GetCore(nameof(TextMuted));
    public static Color TextFaint => GetCore(nameof(TextFaint));
    public static Color TextSubtle => GetCore(nameof(TextSubtle));
    public static Color TextDescription => GetCore(nameof(TextDescription));
    public static Color TextDisplay => GetCore(nameof(TextDisplay));
    public static Color Border => GetCore(nameof(Border));
    public static Color BorderSubtle => GetCore(nameof(BorderSubtle));
    public static Color BorderMuted => GetCore(nameof(BorderMuted));
    public static Color BorderPositive => GetCore(nameof(BorderPositive));
    public static Color BorderDanger => GetCore(nameof(BorderDanger));
    public static Color Accent => GetCore(nameof(Accent));
    public static Color AccentSoft => GetCore(nameof(AccentSoft));
    public static Color AccentSoftPanel => GetCore(nameof(AccentSoftPanel));
    public static Color Positive => GetCore(nameof(Positive));
    public static Color PositiveAction => GetCore(nameof(PositiveAction));
    public static Color Danger => GetCore(nameof(Danger));
    public static Color DangerStrong => GetCore(nameof(DangerStrong));
    public static Color Warning => GetCore(nameof(Warning));
    public static Color PollActive => GetCore(nameof(PollActive));
    public static Color PollInactive => GetCore(nameof(PollInactive));
    public static Color DataQueue => GetCore(nameof(DataQueue));
    public static Color DataWorker => GetCore(nameof(DataWorker));
    public static Color DataCompleted => GetCore(nameof(DataCompleted));
    public static Color DataError => GetCore(nameof(DataError));
    public static Color DataIdle => GetCore(nameof(DataIdle));
    public static Color DataDiscovery => GetCore(nameof(DataDiscovery));
    public static Color Letterbox => GetCore(nameof(Letterbox));
    public static Color Scrim => GetCore(nameof(Scrim));
    public static Color ShimmerBase => GetCore(nameof(ShimmerBase));
    public static Color ShimmerHighlight => GetCore(nameof(ShimmerHighlight));
    public static Color TitleBarBackground => GetCore(nameof(TitleBarBackground));
    public static Color TitleBarInk => GetCore(nameof(TitleBarInk));
    public static Color TitleBarHover => GetCore(nameof(TitleBarHover));
    public static Color TitleBarPressed => GetCore(nameof(TitleBarPressed));
}

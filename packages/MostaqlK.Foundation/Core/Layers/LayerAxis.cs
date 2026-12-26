using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Layers;

/// <summary>
/// The sparse axes a layer key may bind. Platform is deliberately absent: it is a <em>total</em>
/// axis resolved at build time by filename convention (<c>X.Windows.cs</c> / <c>_X.Mobile.cs</c>),
/// and per the layered-isolability standard a total axis lives in names, never in runtime keys.
/// </summary>
public enum LayerAxis
{
    /// <summary>The active source/site module (mostaql, nafezly, …). Switches at runtime.</summary>
    Source,

    /// <summary>The release channel (stable, canary). Fixed per binary, named explicitly in every key.</summary>
    Channel,

    /// <summary>The host surface family (desktop, mobile, admin, telegram, web). Isolates host-only settings/rows.</summary>
    Surface,

    /// <summary>The deployment environment (dev, test, staging, production). Fixed per host boot via <c>MOSTAQLK_ENV</c>.</summary>
    Environment,
}

/// <summary>Typed identifiers for <see cref="LayerAxis.Channel"/> values, so a typo is a compile error.</summary>
public static class ChannelLayer
{
    public static LowercaseString Stable { get; } = LowercaseString.FromNormalized(PlainString.From("stable"));
    public static LowercaseString Canary { get; } = LowercaseString.FromNormalized(PlainString.From("canary"));
}

/// <summary>Typed identifiers for <see cref="LayerAxis.Environment"/> values (canonical mode names).</summary>
public static class EnvironmentLayer
{
    public static LowercaseString Development { get; } = LowercaseString.FromNormalized(PlainString.From("dev"));
    public static LowercaseString Test { get; } = LowercaseString.FromNormalized(PlainString.From("test"));
    public static LowercaseString Staging { get; } = LowercaseString.FromNormalized(PlainString.From("staging"));
    public static LowercaseString Production { get; } = LowercaseString.FromNormalized(PlainString.From("production"));
}

/// <summary>Typed identifiers for <see cref="LayerAxis.Surface"/> values.</summary>
public static class SurfaceLayer
{
    public static LowercaseString Desktop { get; } = LowercaseString.FromNormalized(PlainString.From("desktop"));
    public static LowercaseString Mobile { get; } = LowercaseString.FromNormalized(PlainString.From("mobile"));
    public static LowercaseString Admin { get; } = LowercaseString.FromNormalized(PlainString.From("admin"));
    public static LowercaseString Telegram { get; } = LowercaseString.FromNormalized(PlainString.From("telegram"));
    public static LowercaseString PlatformApi { get; } = LowercaseString.FromNormalized(PlainString.From("platform_api"));
    public static LowercaseString Web { get; } = LowercaseString.FromNormalized(PlainString.From("web"));
}

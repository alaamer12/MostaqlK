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

    /// <summary>The host surface family (desktop, mobile, admin, web). Isolates host-only settings/rows.</summary>
    Surface,
}

/// <summary>Typed identifiers for <see cref="LayerAxis.Channel"/> values, so a typo is a compile error.</summary>
public static class ChannelLayer
{
    public static LowercaseString Stable { get; } = LowercaseString.FromNormalized(PlainString.From("stable"));
    public static LowercaseString Canary { get; } = LowercaseString.FromNormalized(PlainString.From("canary"));
}

/// <summary>Typed identifiers for <see cref="LayerAxis.Surface"/> values.</summary>
public static class SurfaceLayer
{
    public static LowercaseString Desktop { get; } = LowercaseString.FromNormalized(PlainString.From("desktop"));
    public static LowercaseString Mobile { get; } = LowercaseString.FromNormalized(PlainString.From("mobile"));
    public static LowercaseString Admin { get; } = LowercaseString.FromNormalized(PlainString.From("admin"));
    public static LowercaseString Web { get; } = LowercaseString.FromNormalized(PlainString.From("web"));
}

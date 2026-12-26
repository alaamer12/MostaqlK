using MostaqlK.Core.Environment;
using MostaqlK.Core.Platform;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Layers;

/// <summary>
/// Reports the current values of the sparse axes as a resolution context. The channel is fixed per
/// binary (read from <see cref="ChannelIdentity"/>); the surface derives from <see cref="CurrentPlatform"/>;
/// the environment derives from <see cref="EnvironmentContext.Mode"/>; the source is supplied by the
/// caller because it switches at runtime and Core must not reach into Services.
/// </summary>
public static class LayerContext
{
    /// <summary>The current channel value: <see cref="ChannelLayer.Stable"/> or <see cref="ChannelLayer.Canary"/>.</summary>
    public static LowercaseString Channel => ChannelIdentity.IsCanary ? ChannelLayer.Canary : ChannelLayer.Stable;

    /// <summary>The current surface value matching <see cref="CurrentPlatform.Surface"/>.</summary>
    public static LowercaseString Surface => CurrentPlatform.Surface.ToWire();

    /// <summary>The current environment value: the canonical <see cref="EnvironmentContext.Mode"/> name.</summary>
    public static NonEmptyString Environment =>
        NonEmptyString.From(PlainString.From(EnvironmentModeParser.ToCanonicalName(EnvironmentContext.Mode)));

    /// <summary>
    /// Builds the context for a resolution. <paramref name="sourceKey"/> is the active source's id
    /// key; pass null when the seam does not vary by source. Channel, surface, and environment
    /// coordinates are always populated. <paramref name="surfaceOverride"/>,
    /// <paramref name="channelOverride"/>, and <paramref name="environmentOverride"/> pin coordinates
    /// for resolutions evaluated outside the running host (tests, catalog scans, offline matrix
    /// evaluation, flag targeting-rule dry runs).
    /// </summary>
    public static IReadOnlyDictionary<LayerAxis, NonEmptyString> For(
        SourceId? sourceKey = null,
        AppSurface? surfaceOverride = null,
        LowercaseString? channelOverride = null,
        EnvironmentMode? environmentOverride = null)
    {
        var surface = surfaceOverride ?? CurrentPlatform.Surface;
        var context = new Dictionary<LayerAxis, NonEmptyString>
        {
            [LayerAxis.Channel] = NonEmptyString.From(channelOverride ?? Channel),
            [LayerAxis.Surface] = NonEmptyString.From(surface.ToWire()),
            [LayerAxis.Environment] = environmentOverride is { } env
                ? NonEmptyString.From(PlainString.From(EnvironmentModeParser.ToCanonicalName(env)))
                : Environment,
        };

        if (sourceKey is { } activeSource)
        {
            context[LayerAxis.Source] = NonEmptyString.From(activeSource.Primitive);
        }

        return context;
    }
}

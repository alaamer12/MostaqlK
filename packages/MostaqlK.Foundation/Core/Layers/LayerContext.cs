using MostaqlK.Core.Platform;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Layers;

/// <summary>
/// Reports the current values of the sparse axes as a resolution context. The channel is fixed per
/// binary (read from <see cref="ChannelIdentity"/>); the surface derives from <see cref="CurrentPlatform"/>;
/// the source is supplied by the caller because it switches at runtime and Core must not reach into Services.
/// </summary>
public static class LayerContext
{
    /// <summary>The current channel value: <see cref="ChannelLayer.Stable"/> or <see cref="ChannelLayer.Canary"/>.</summary>
    public static LowercaseString Channel => ChannelIdentity.IsCanary ? ChannelLayer.Canary : ChannelLayer.Stable;

    /// <summary>The current surface value matching <see cref="CurrentPlatform.Surface"/>.</summary>
    public static LowercaseString Surface => CurrentPlatform.Surface.ToWire();

    /// <summary>
    /// Builds the context for a resolution. <paramref name="sourceKey"/> is the active source's id
    /// key; pass null when the seam does not vary by source. Channel and surface coordinates are
    /// always populated.
    /// </summary>
    public static IReadOnlyDictionary<LayerAxis, NonEmptyString> For(SourceId? sourceKey = null) =>
        For(sourceKey, surfaceOverride: null);

    /// <summary>
    /// Builds the context for a resolution with an explicit optional <paramref name="surfaceOverride"/>.
    /// </summary>
    public static IReadOnlyDictionary<LayerAxis, NonEmptyString> For(SourceId? sourceKey, AppSurface? surfaceOverride)
    {
        var surface = surfaceOverride ?? CurrentPlatform.Surface;
        var context = new Dictionary<LayerAxis, NonEmptyString>
        {
            [LayerAxis.Channel] = NonEmptyString.From(Channel),
            [LayerAxis.Surface] = NonEmptyString.From(surface.ToWire()),
        };

        if (sourceKey is { } activeSource)
        {
            context[LayerAxis.Source] = NonEmptyString.From(activeSource.Primitive);
        }

        return context;
    }
}

using MostaqlK.Core.Platform;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Layers;

/// <summary>
/// Reports the current values of the sparse axes as a resolution context. The channel is fixed per
/// binary (read from <see cref="ChannelIdentity"/>); the source is supplied by the caller because
/// it switches at runtime and Core must not reach into Services.
/// </summary>
public static class LayerContext
{
    /// <summary>The current channel value: <see cref="ChannelLayer.Stable"/> or <see cref="ChannelLayer.Canary"/>.</summary>
    public static LowercaseString Channel => ChannelIdentity.IsCanary ? ChannelLayer.Canary : ChannelLayer.Stable;

    /// <summary>
    /// Builds the context for a resolution. <paramref name="sourceKey"/> is the active source's id
    /// key; pass null when the seam does not vary by source. The channel coordinate is always
    /// present, so a channel-less registration can still match.
    /// </summary>
    public static IReadOnlyDictionary<LayerAxis, NonEmptyString> For(SourceId? sourceKey = null)
    {
        var context = new Dictionary<LayerAxis, NonEmptyString>
        {
            [LayerAxis.Channel] = NonEmptyString.From(Channel),
        };

        if (sourceKey is { } activeSource)
        {
            context[LayerAxis.Source] = NonEmptyString.From(activeSource.Primitive);
        }

        return context;
    }
}

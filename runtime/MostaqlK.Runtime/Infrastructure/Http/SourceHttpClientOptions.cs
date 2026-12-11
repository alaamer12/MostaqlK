using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Http;

public sealed record SourceHttpClientOptions(
    PlainBool? AllowAutoRedirect = null,
    PlainBool RejectPrivateDestinations = default,
    TimeSpan? Timeout = null)
{
    /// <summary>Effective auto-redirect flag, defaulting to <see cref="PlainBool.True"/> when omitted.</summary>
    public PlainBool EffectiveAllowAutoRedirect => AllowAutoRedirect ?? PlainBool.True;
}

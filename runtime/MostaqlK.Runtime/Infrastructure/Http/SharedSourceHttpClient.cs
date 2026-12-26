using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;

namespace MostaqlK.Infrastructure.Http;

/// <summary>
/// Single composition point for the shared host-level <see cref="HttpClient"/>:
/// every host resolves the same client — the default source's policy when
/// <see cref="SourceId.LegacyDefaultSource"/> is mounted, a descriptor-free
/// neutral client otherwise — so an unmounted source can never crash startup
/// and the fallback rule lives in exactly one place.
/// </summary>
public static class SharedSourceHttpClient
{
    /// <summary>Builds the shared client for a host from its registry and policy factory.</summary>
    public static HttpClient Create(SourceRegistry registry, IHttpClientPolicyFactory factory)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(factory);
        return registry.TryGet(SourceId.LegacyDefaultSource, out var descriptor).Value
            ? factory.Create(descriptor)
            : factory.CreateNeutral();
    }
}

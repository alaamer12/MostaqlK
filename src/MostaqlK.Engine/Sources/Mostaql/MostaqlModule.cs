using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Core.Sources;

namespace MostaqlK.Sources.Mostaql;

/// <summary>
/// Composition entry point for the Mostaql source. Everything Mostaql-specific the
/// container knows about is registered here and nowhere else.
/// </summary>
public sealed class MostaqlModule : ISourceModule
{
    public ISourceDescriptor Descriptor => MostaqlSource.Instance;

    public void Register(IServiceCollection services)
    {
        services.AddSingleton<MostaqlFetcher>();
        // The listing/detail strategies are module-internal seams constructed inside the discovery
        // and enrichment services, deliberately NOT registered as the shared IListingStrategy /
        // IDetailStrategy interfaces — same rule the Nafezly module follows, so a second source
        // cannot cross-wire this module's parsing through DI's last-wins single injection.
        services.AddSingleton<ISourceDiscovery, MostaqlDiscovery>();
        services.AddSingleton<ISourceEnrichment, MostaqlEnrichment>();
    }
}

public static class MostaqlSourceRegistration
{
    /// <summary>Registers the Mostaql source module (descriptor + services). Idempotent per app build.</summary>
    public static IServiceCollection AddMostaqlSource(this IServiceCollection services)
    {
        services.AddSingleton<ISourceDescriptor>(MostaqlSource.Instance);
        services.AddSingleton<ISourceModule, MostaqlModule>();
        new MostaqlModule().Register(services);
        return services;
    }
}

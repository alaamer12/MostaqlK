using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Core.Sources;

namespace MostaqlK.Sources.Upwork;

/// <summary>
/// Composition entry point for the upwork source. Everything upwork-specific the container knows
/// about is registered here and nowhere else (per-source module rule in structure.md). Mirrors
/// <see cref="Nafezly.NafezlyModule"/>: the strategies are deliberately NOT registered as the
/// shared <c>IListingStrategy</c>/<c>IDetailStrategy</c> interfaces — DI last-wins would
/// cross-wire another source's discovery onto this module's parser.
/// </summary>
public sealed class UpworkModule : ISourceModule
{
    public ISourceDescriptor Descriptor => UpworkSource.Instance;

    public void Register(IServiceCollection services)
    {
        services.AddSingleton<UpworkFetcher>();
        services.AddSingleton<ISourceDiscovery, UpworkDiscovery>();
        services.AddSingleton<ISourceEnrichment, UpworkEnrichment>();
    }
}

/// <summary>Desktop-canary mount for the upwork source module (OCP proof for rel.sources.upwork.enabled).</summary>
public static class UpworkServiceCollectionExtensions
{
    /// <summary>Registers the upwork source module (descriptor + services). Idempotent per app build.</summary>
    public static IServiceCollection AddUpworkSource(this IServiceCollection services)
    {
        services.AddSingleton<ISourceDescriptor>(UpworkSource.Instance);
        services.AddSingleton<ISourceModule, UpworkModule>();
        new UpworkModule().Register(services);
        return services;
    }
}

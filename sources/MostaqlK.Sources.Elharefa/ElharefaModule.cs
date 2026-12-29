using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Core.Sources;

namespace MostaqlK.Sources.Elharefa;

/// <summary>
/// Composition entry point for the elharefa source. Everything elharefa-specific
/// the container knows about is registered here and nowhere else (per-source
/// module rule). Mirrors <see cref="Upwork.UpworkModule"/>: the strategies are
/// deliberately NOT registered as the shared <c>IListingStrategy</c>/
/// <c>IDetailStrategy</c> interfaces — DI last-wins would cross-wire another
/// source's discovery onto this module's parser.
/// </summary>
public sealed class ElharefaModule : ISourceModule
{
    public ISourceDescriptor Descriptor => ElharefaSource.Instance;

    public void Register(IServiceCollection services)
    {
        services.AddSingleton<ElharefaFetcher>();
        // Browser fallback defaults to the no-op; browser-capable hosts (admin)
        // override this registration AFTER AddElharefaSource when their flag allows.
        services.AddSingleton<IElharefaBrowserFallback>(NullElharefaBrowserFallback.Instance);
        services.AddSingleton<ISourceDiscovery, ElharefaDiscovery>();
        services.AddSingleton<ISourceEnrichment, ElharefaEnrichment>();
    }
}

/// <summary>Desktop-canary mount for the elharefa source module (rel.sources.elharefa.enabled).</summary>
public static class ElharefaServiceCollectionExtensions
{
    /// <summary>Registers the elharefa source module (descriptor + services). Idempotent per app build.</summary>
    public static IServiceCollection AddElharefaSource(this IServiceCollection services)
    {
        services.AddSingleton<ISourceDescriptor>(ElharefaSource.Instance);
        services.AddSingleton<ISourceModule, ElharefaModule>();
        new ElharefaModule().Register(services);
        return services;
    }
}

using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Core.Sources;
using MostaqlK.Sources.Mostaql.Contributions;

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
        services.AddSingleton<IListingStrategy, MostaqlListingStrategy>();
        services.AddSingleton<IDetailStrategy, MostaqlDetailStrategy>();
        services.AddSingleton<ISourceDiscovery, MostaqlDiscovery>();
        services.AddSingleton<ISourceEnrichment, MostaqlEnrichment>();
        // v4 R1.10 / D53: the WAF token bootstrap. Registered here and nowhere else, so shared HTTP
        // never learns that this site needs a token. The mint itself is platform-side and not wired
        // yet — `UnavailableTokenMint` says so, which makes the provider's IsEnabled false and keeps
        // the fetcher on its honest typed challenge error instead of a claimed capability.
        services.AddSingleton<ITokenMint, UnavailableTokenMint>();
        services.AddSingleton<MostaqlWafTokenProvider>();
        // v4 D10: expiry is detected by probing a session-only URL, because a dead Mostaql session is
        // HTTP 200 and a status code cannot tell an expired cookie from an empty profile.
        services.AddSingleton<ISourceSessionProbe, MostaqlSessionProbe>();
        services.AddSingleton<IWafTokenProvider>(sp => sp.GetRequiredService<MostaqlWafTokenProvider>());
        // The rail entry for this source's own profile page (v4 R2.2) — contributed as data, so the
        // shared rail renders it without naming mostaql anywhere.
        services.AddSingleton<ISourcePageContribution, MostaqlProfilePageContribution>();
        // The module's own settings rows (contract §10): the WAF kill switch lives here, not in the
        // shared catalog, so the shared settings page renders it without knowing mostaql exists.
        services.AddSingleton<ISourceSettingsContribution, MostaqlSettingsContribution>();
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

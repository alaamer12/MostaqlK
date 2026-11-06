using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MostaqlK.Core.Sources;
using MostaqlK.Sources.Mostaql.Contributions;

namespace MostaqlK.Sources.Mostaql;

/// <summary>
/// Composition entry point for the Mostaql source. Everything Mostaql-specific the
/// container knows about is registered here and nowhere else.
/// </summary>
public sealed partial class MostaqlModule : ISourceModule
{
    public ISourceDescriptor Descriptor => MostaqlSource.Instance;

    /// <summary>
    /// Filled in only by the platform variants (<c>MostaqlModule.Windows.cs</c>,
    /// <c>MostaqlModule.Android.cs</c>) — a JS-capable engine is a platform fact, so the shared module
    /// cannot name one. Where no variant implements it, the call compiles away and the fallback below
    /// binds, which is the honest "this platform mints nothing" answer.
    /// </summary>
    partial void AddPlatformTokenMint(IServiceCollection services);

    public void Register(IServiceCollection services)
    {
        services.AddSingleton<MostaqlFetcher>();
        services.AddSingleton<IListingStrategy, MostaqlListingStrategy>();
        services.AddSingleton<IDetailStrategy, MostaqlDetailStrategy>();
        services.AddSingleton<ISourceDiscovery, MostaqlDiscovery>();
        services.AddSingleton<ISourceEnrichment, MostaqlEnrichment>();
        // v4 R1.10 / D53: the WAF token bootstrap. Registered here and nowhere else, so shared HTTP
        // never learns that this site needs a token. The mint itself is platform-side; the variant
        // that has an engine registers it, and everywhere else `UnavailableTokenMint` says so, which
        // keeps the fetcher on its honest typed challenge error instead of a claimed capability.
        AddPlatformTokenMint(services);
        services.TryAddSingleton<ITokenMint, UnavailableTokenMint>();
        services.AddSingleton<MostaqlWafTokenProvider>();
        // v4 D10: expiry is detected by probing a session-only URL, because a dead Mostaql session is
        // HTTP 200 and a status code cannot tell an expired cookie from an empty profile.
        services.AddSingleton<ISourceSessionProbe, MostaqlSessionProbe>();
        // v4 R2.8: reading the user's own profile, which is what the token bootstrap is for. Rides the
        // listing poll; the runner that decides when is built per pipeline by the factory.
        services.AddSingleton<ISourceProfileRead, MostaqlProfileRead>();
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

using System.Diagnostics.CodeAnalysis;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Platform;

/// <summary>
/// Host DI registration shorthands for platform-asymmetric capabilities and in-process authority
/// enforcers.
/// </summary>
public static class HostServiceExtensions
{
    /// <summary>
    /// Registers a singleton <see cref="CapabilityToken{TService}"/> resolved for
    /// <see cref="CurrentPlatform.Current"/> via <see cref="PlatformCapability{T}.ResolveToken"/>.
    /// </summary>
    /// <typeparam name="TService">The capability abstraction type.</typeparam>
    /// <param name="services">Target service collection.</param>
    /// <param name="windows">Factory used on Windows, or <see langword="null"/> if unavailable.</param>
    /// <param name="android">Factory used on Android, or <see langword="null"/> if unavailable.</param>
    /// <param name="ios">Factory used on iOS, or <see langword="null"/> if unavailable.</param>
    /// <param name="macCatalyst">Factory used on Mac Catalyst, or <see langword="null"/> if unavailable.</param>
    /// <param name="headless">Factory used on Headless hosts, or <see langword="null"/> if unavailable.</param>
    /// <param name="unsupportedReason">Optional diagnostic reason used when unavailable on the active platform.</param>
    /// <returns>The updated <see cref="IServiceCollection"/>.</returns>
    public static IServiceCollection AddPlatformCapability<TService>(
        this IServiceCollection services,
        Func<IServiceProvider, TService>? windows = null,
        Func<IServiceProvider, TService>? android = null,
        Func<IServiceProvider, TService>? ios = null,
        Func<IServiceProvider, TService>? macCatalyst = null,
        Func<IServiceProvider, TService>? headless = null,
        NonEmptyString? unsupportedReason = null)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(services);

        if (unsupportedReason is { } providedReason && string.IsNullOrWhiteSpace(providedReason.Value))
        {
            throw new ArgumentException("Unsupported reason must be non-blank.", nameof(unsupportedReason));
        }

        services.AddSingleton<CapabilityToken<TService>>(sp =>
            PlatformCapability<TService>.ResolveToken(
                windows: windows is null ? null : () => windows(sp),
                android: android is null ? null : () => android(sp),
                ios: ios is null ? null : () => ios(sp),
                macCatalyst: macCatalyst is null ? null : () => macCatalyst(sp),
                headless: headless is null ? null : () => headless(sp),
                unsupportedReason: unsupportedReason));

        return services;
    }

    /// <summary>
    /// Registers an authority enforcer <typeparamref name="TEnforcer"/> as a container-owned
    /// singleton (preserving <see cref="IDisposable"/> / <see cref="IAsyncDisposable"/> teardown)
    /// and wires <see cref="IMauiInitializeService"/> bootstrap when implemented so the enforcer
    /// activates automatically on host startup.
    /// </summary>
    /// <typeparam name="TEnforcer">Concrete authority enforcer type.</typeparam>
    /// <param name="services">Target service collection.</param>
    /// <returns>The updated <see cref="IServiceCollection"/>.</returns>
    public static IServiceCollection AddAuthorityEnforcer<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TEnforcer>(
        this IServiceCollection services)
        where TEnforcer : class
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<TEnforcer>();

        if (typeof(IMauiInitializeService).IsAssignableFrom(typeof(TEnforcer)))
        {
            services.AddSingleton<IMauiInitializeService>(static sp =>
                new AuthorityEnforcerInitializer<TEnforcer>(sp.GetRequiredService<TEnforcer>()));
        }

        return services;
    }

    private sealed class AuthorityEnforcerInitializer<TEnforcer>(TEnforcer enforcer) : IMauiInitializeService
        where TEnforcer : class
    {
        public void Initialize(IServiceProvider services) =>
            ((IMauiInitializeService)enforcer).Initialize(services);
    }
}

namespace MostaqlK.Core.Environment;

/// <summary>
/// The capability matrix: what each <see cref="EnvironmentMode"/> may do.
/// Call sites ask capability questions, never compare mode names. Matrix
/// decisions recorded in the environment ADR:
/// dev shortcuts + test mocks allowed in dev AND test; seeded/fixture data
/// allowed in dev, test, and local staging; never in production.
/// </summary>
public readonly record struct EnvironmentCapabilities
{
    private EnvironmentCapabilities(
        bool isProductionBehavior,
        bool canUseDevShortcuts,
        bool canUseTestMocks,
        bool canUseLocalSeededData,
        bool shouldRateLimitAuth,
        bool shouldExposeErrorDebug,
        bool allowLoopbackWildcardCors,
        bool allowLoopbackOrigins,
        bool useSecureCookies,
        bool canOverrideFeatureFlags)
    {
        IsProductionBehavior = isProductionBehavior;
        CanUseDevShortcuts = canUseDevShortcuts;
        CanUseTestMocks = canUseTestMocks;
        CanUseLocalSeededData = canUseLocalSeededData;
        ShouldRateLimitAuth = shouldRateLimitAuth;
        ShouldExposeErrorDebug = shouldExposeErrorDebug;
        AllowLoopbackWildcardCors = allowLoopbackWildcardCors;
        AllowLoopbackOrigins = allowLoopbackOrigins;
        UseSecureCookies = useSecureCookies;
        CanOverrideFeatureFlags = canOverrideFeatureFlags;
    }

    /// <summary>Staging and production run strict (production) behavior.</summary>
    public bool IsProductionBehavior { get; }

    /// <summary>Dev-login, preview flags, debug overlays — dev and test only.</summary>
    public bool CanUseDevShortcuts { get; }

    /// <summary>Test outbox, fake tokens, fixture hooks — dev and test only.</summary>
    public bool CanUseTestMocks { get; }

    /// <summary>Local DBs, fixture feeds/endpoints — dev, test, local staging; never production.</summary>
    public bool CanUseLocalSeededData { get; }

    /// <summary>Auth rate limiting — every production-behavior mode (staging included).</summary>
    public bool ShouldRateLimitAuth { get; }

    /// <summary>Debug fields in error bodies — dev and test only.</summary>
    public bool ShouldExposeErrorDebug { get; }

    /// <summary>Wildcard loopback CORS — dev and test only.</summary>
    public bool AllowLoopbackWildcardCors { get; }

    /// <summary>Loopback API/origin URLs permitted (server surfaces; mobile/desktop never in staging/prod).</summary>
    public bool AllowLoopbackOrigins { get; }

    /// <summary>Secure cookies — always in production; by-protocol elsewhere.</summary>
    public bool UseSecureCookies { get; }

    /// <summary>
    /// End-user/runtime flag-override surfaces (settings <c>ff_*</c> keys, in-app
    /// flag playgrounds) may steer flag evaluation — dev and test only. In
    /// staging/production, flags resolve from compiled defaults plus host-level
    /// authority (deploy env vars, the admin flag store); a client-side override
    /// is never honored there.
    /// </summary>
    public bool CanOverrideFeatureFlags { get; }

    /// <summary>The single capability matrix. Edit here, nowhere else.</summary>
    public static EnvironmentCapabilities For(EnvironmentMode mode) => mode switch
    {
        EnvironmentMode.Development => new(
            isProductionBehavior: false,
            canUseDevShortcuts: true,
            canUseTestMocks: true,
            canUseLocalSeededData: true,
            shouldRateLimitAuth: false,
            shouldExposeErrorDebug: true,
            allowLoopbackWildcardCors: true,
            allowLoopbackOrigins: true,
            useSecureCookies: false,
            canOverrideFeatureFlags: true),
        EnvironmentMode.Test => new(
            isProductionBehavior: false,
            canUseDevShortcuts: true,
            canUseTestMocks: true,
            canUseLocalSeededData: true,
            shouldRateLimitAuth: false,
            shouldExposeErrorDebug: true,
            allowLoopbackWildcardCors: true,
            allowLoopbackOrigins: true,
            useSecureCookies: false,
            canOverrideFeatureFlags: true),
        EnvironmentMode.Staging => new(
            isProductionBehavior: true,
            canUseDevShortcuts: false,
            canUseTestMocks: false,
            canUseLocalSeededData: true,
            shouldRateLimitAuth: true,
            shouldExposeErrorDebug: false,
            allowLoopbackWildcardCors: false,
            allowLoopbackOrigins: false,
            useSecureCookies: true,
            canOverrideFeatureFlags: false),
        EnvironmentMode.Production => new(
            isProductionBehavior: true,
            canUseDevShortcuts: false,
            canUseTestMocks: false,
            canUseLocalSeededData: false,
            shouldRateLimitAuth: true,
            shouldExposeErrorDebug: false,
            allowLoopbackWildcardCors: false,
            allowLoopbackOrigins: false,
            useSecureCookies: true,
            canOverrideFeatureFlags: false),
        _ => throw EnvironmentModeParser.UnknownMode(mode),
    };
}

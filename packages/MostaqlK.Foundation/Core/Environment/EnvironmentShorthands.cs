namespace MostaqlK.Core.Environment;

/// <summary>
/// Ergonomic capability shorthands — the only API call sites should use for
/// environment-dependent behavior. Each reads the ambient
/// <see cref="EnvironmentContext"/> so a guard can be exercised per-mode in
/// tests without touching process env.
/// </summary>
public static class EnvironmentShorthands
{
    /// <summary>Dev-login, preview flags, debug overlays.</summary>
    public static bool CanUseDevShortcuts() => EnvironmentContext.Capabilities.CanUseDevShortcuts;

    /// <summary>Test outbox, fake tokens, fixture hooks, env-driven test toggles.</summary>
    public static bool CanUseTestMocks() => EnvironmentContext.Capabilities.CanUseTestMocks;

    /// <summary>Local DBs, fixture feeds/endpoints, seeded data.</summary>
    public static bool CanUseLocalSeededData() => EnvironmentContext.Capabilities.CanUseLocalSeededData;

    /// <summary>Auth rate limiting (staging and production).</summary>
    public static bool ShouldRateLimitAuth() => EnvironmentContext.Capabilities.ShouldRateLimitAuth;

    /// <summary>Debug fields in error bodies.</summary>
    public static bool ShouldExposeErrorDebug() => EnvironmentContext.Capabilities.ShouldExposeErrorDebug;

    /// <summary>Wildcard loopback CORS.</summary>
    public static bool AllowLoopbackWildcardCors() => EnvironmentContext.Capabilities.AllowLoopbackWildcardCors;

    /// <summary>Loopback API/origin URLs permitted on this surface.</summary>
    public static bool AllowLoopbackOrigins() => EnvironmentContext.Capabilities.AllowLoopbackOrigins;

    /// <summary>Secure cookies required.</summary>
    public static bool UseSecureCookies() => EnvironmentContext.Capabilities.UseSecureCookies;

    /// <summary>Staging or production strict behavior.</summary>
    public static bool IsProductionBehavior() => EnvironmentContext.Capabilities.IsProductionBehavior;

    /// <summary>True when the active mode is exactly <paramref name="mode"/>.</summary>
    public static bool IsMode(EnvironmentMode mode) => EnvironmentContext.Mode == mode;
}

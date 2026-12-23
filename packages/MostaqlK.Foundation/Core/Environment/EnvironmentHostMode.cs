namespace MostaqlK.Core.Environment;

/// <summary>
/// Host-side mode resolution for surfaces without a configuration system
/// (MAUI shells, tools). <c>MOSTAQLK_ENV</c> wins; an unrecognized value
/// fails boot; unset falls back to the build configuration — Debug means a
/// developer run (dev), anything shipped means production (the safe
/// default). Mobile shells cannot read process env at runtime, so the
/// compile-time fallback is their contract.
/// </summary>
public static class EnvironmentHostMode
{
    /// <summary>Resolves the mode for a host process and establishes <see cref="EnvironmentContext"/>.</summary>
    /// <param name="isDebugBuild">True for Debug-configuration builds (developer runs).</param>
    /// <param name="readEnv">Env reader override for tests; defaults to <see cref="ProcessEnvironment"/>.</param>
    public static EnvironmentMode Initialize(bool isDebugBuild, Func<string, string?>? readEnv = null)
    {
        var read = readEnv ?? ProcessEnvironment.Get;
        var raw = read(EnvironmentVariableNames.Mode);
        EnvironmentMode mode;
        if (EnvironmentModeParser.TryParse(raw, out var parsed))
        {
            mode = parsed;
        }
        else if (!string.IsNullOrWhiteSpace(raw))
        {
            throw EnvironmentConfigException.Create(
                EnvironmentViolationCodes.InvalidMode,
                $"{EnvironmentVariableNames.Mode}='{raw}' is not a recognized mode. Accepted: dev|test|staging|production (+aliases).");
        }
        else
        {
            mode = isDebugBuild ? EnvironmentMode.Development : EnvironmentMode.Production;
        }

        EnvironmentContext.Use(mode);
        return mode;
    }
}

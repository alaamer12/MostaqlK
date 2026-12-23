using MostaqlK.Core.Environment;

namespace MostaqlK.Admin.Configuration;

/// <summary>
/// The admin host's environment-mode seam. Resolves the canonical
/// <c>MOSTAQLK_ENV</c> mode variable, falling back to a deliberate mapping
/// from the toolchain-owned <c>ASPNETCORE_ENVIRONMENT</c> name when the
/// project variable is unset, and establishes the ambient
/// <see cref="EnvironmentContext"/> every shared-tier capability check reads.
/// An unrecognized explicit value fails boot (ENV-003); an unset value in a
/// deployed context can never silently become dev because unknown host
/// environment names map to <see cref="EnvironmentMode.Production"/>.
/// </summary>
public static class AdminEnvironment
{
    /// <summary>
    /// Resolves the deployment mode. <c>MOSTAQLK_ENV</c> wins; otherwise the
    /// host environment name maps: Development→dev, Testing→test,
    /// Staging→staging, everything else→production (safest).
    /// </summary>
    public static EnvironmentMode ResolveMode(IConfiguration configuration, IHostEnvironment hostEnvironment)
    {
        var raw = configuration[EnvironmentVariableNames.Mode];
        if (EnvironmentModeParser.TryParse(raw, out var mode))
        {
            return mode;
        }

        if (!string.IsNullOrWhiteSpace(raw))
        {
            throw EnvironmentConfigException.Create(
                EnvironmentViolationCodes.InvalidMode,
                $"{EnvironmentVariableNames.Mode}='{raw}' is not a recognized mode. Accepted: dev|test|staging|production (+aliases).");
        }

        return hostEnvironment.EnvironmentName switch
        {
            "Development" => EnvironmentMode.Development,
            "Testing" => EnvironmentMode.Test,
            "Staging" => EnvironmentMode.Staging,
            _ => EnvironmentMode.Production,
        };
    }

    /// <summary>
    /// Resolves the mode, establishes <see cref="EnvironmentContext"/>, and
    /// runs strict registry validation for the admin surface. Call once at
    /// boot before any service that reads capabilities.
    /// </summary>
    public static EnvironmentMode Initialize(IConfiguration configuration, IHostEnvironment hostEnvironment)
    {
        var mode = ResolveMode(configuration, hostEnvironment);
        EnvironmentContext.Use(mode);

        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (System.Collections.DictionaryEntry entry in System.Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key)
            {
                values[key] = entry.Value as string;
            }
        }

        EnvironmentValidator.ThrowIfInvalid(values, mode, "admin", "runtime");
        return mode;
    }
}

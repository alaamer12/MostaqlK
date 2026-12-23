using MostaqlK.Core.Primitives;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Environment;

/// <summary>
/// The canonical deployment mode for every MostaqlK surface. One mode per
/// exposure class, kept strictly separate from toolchain-owned variables
/// (<c>ASPNETCORE_ENVIRONMENT</c>, <c>APP_ENV</c>, <c>NODE_ENV</c>, build
/// configuration). Aliases are accepted at the parsing boundary only; two
/// names never denote two modes.
/// </summary>
public enum EnvironmentMode
{
    /// <summary>Local development. Dev shortcuts and test mocks allowed; seeded data allowed.</summary>
    Development = 0,

    /// <summary>Test runs. Test mocks allowed; dev shortcuts allowed per owner decision.</summary>
    Test = 1,

    /// <summary>Staging. Production behavior; local seeded data allowed for rehearsal only.</summary>
    Staging = 2,

    /// <summary>Production. Strictest capabilities; no shortcuts, mocks, seeds, or loopback.</summary>
    Production = 3,
}

/// <summary>
/// Parses and maps <see cref="EnvironmentMode"/> values, including accepted
/// aliases (<c>dev</c>, <c>development</c>, <c>local</c>, <c>test</c>,
/// <c>staging</c>, <c>stage</c>, <c>prod</c>, <c>production</c>) and the
/// toolchain names each surface maps to.
/// </summary>
public static class EnvironmentModeParser
{
    /// <summary>The project-scoped canonical mode variable name.</summary>
    public const string CanonicalVariableName = "MOSTAQLK_ENV";

    /// <summary>
    /// Parses a raw mode value. Returns <see langword="false"/> for unset,
    /// empty, or unrecognized values — callers decide the fallback policy
    /// (deployed contexts must fail, explicit local-dev may default).
    /// </summary>
    public static bool TryParse(string? raw, out EnvironmentMode mode)
    {
        mode = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        switch (TextNormalization.CanonicalKey(PlainString.From(raw)).Value)
        {
            case "dev":
            case "development":
            case "local":
                mode = EnvironmentMode.Development;
                return true;
            case "test":
            case "tests":
                mode = EnvironmentMode.Test;
                return true;
            case "staging":
            case "stage":
            case "stg":
                mode = EnvironmentMode.Staging;
                return true;
            case "prod":
            case "production":
                mode = EnvironmentMode.Production;
                return true;
            default:
                return false;
        }
    }

    /// <summary>Canonical wire name used in templates, logs, and diagnostics.</summary>
    public static string ToCanonicalName(EnvironmentMode mode) => mode switch
    {
        EnvironmentMode.Development => "dev",
        EnvironmentMode.Test => "test",
        EnvironmentMode.Staging => "staging",
        EnvironmentMode.Production => "production",
        _ => throw UnknownMode(mode),
    };

    /// <summary>.NET toolchain mapping (<see cref="Microsoft.Extensions.Hosting.IHostEnvironment.EnvironmentName"/>).</summary>
    public static string ToDotNetEnvironmentName(EnvironmentMode mode) => mode switch
    {
        EnvironmentMode.Development => "Development",
        EnvironmentMode.Test => "Development",
        EnvironmentMode.Staging => "Staging",
        EnvironmentMode.Production => "Production",
        _ => throw UnknownMode(mode),
    };

    /// <summary>Node/Bun/Astro mapping (<c>NODE_ENV</c>/<c>APP_ENV</c> vocabulary).</summary>
    public static string ToNodeEnvironmentName(EnvironmentMode mode) => mode switch
    {
        EnvironmentMode.Development => "development",
        EnvironmentMode.Test => "test",
        EnvironmentMode.Staging => "production",
        EnvironmentMode.Production => "production",
        _ => throw UnknownMode(mode),
    };

    /// <summary>Single construction site for the enum-exhaustiveness guard.</summary>
    internal static ArgumentOutOfRangeException UnknownMode(EnvironmentMode mode) =>
        new(nameof(mode), mode, null);
}

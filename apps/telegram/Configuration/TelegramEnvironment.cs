using System.Globalization;
using DotNetEnv.Extensions;
using MostaqlK.Core;
using MostaqlK.Core.Environment;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.Configuration;

/// <summary>
/// The single environment seam for the Telegram bot host. Loads the layered
/// <c>.env</c> file (process environment always wins), reads every
/// <c>MOSTAQLK_TG_*</c> variable exactly once, and validates the result eagerly
/// at boot — a missing required variable fails startup with the variable NAMES
/// only, never values. Feature-flag overrides (<c>MOSTAQLK_FF_*</c>) are owned
/// by <c>FeatureFlagEvaluator</c> and intentionally not read here.
/// </summary>
public static class TelegramEnvironment
{
    /// <summary>Environment-variable prefix owned by this seam.</summary>
    public const string Prefix = "MOSTAQLK_TG_";

    /// <summary>
    /// Loads configuration from the process environment plus an optional
    /// <c>.env</c> file at <paramref name="envFilePath"/> (default:
    /// <c>&lt;contentRoot&gt;/.env</c>). Throws <see cref="InvalidOperationException"/>
    /// listing missing required variables when the bot cannot start.
    /// </summary>
    /// <param name="contentRoot">Application content root (used for the default .env path and DataRoot).</param>
    /// <param name="readProcessEnv">Process-env reader; injectable for tests.</param>
    /// <param name="envFilePath">Explicit .env path; pass <see langword="null"/> for the default.</param>
    public static TelegramOptions Load(
        PlainString contentRoot,
        Func<string, string?>? readProcessEnv = null,
        string? envFilePath = null)
    {
        var fileValues = ReadDotEnv(envFilePath ?? Path.Combine(contentRoot.Value, ".env"));
        var readEnv = readProcessEnv ?? Environment.GetEnvironmentVariable;

        // Precedence: OS/process env > .env file (same contract as the admin DotEnvLoader).
        string? Get(string name)
        {
            var fromProcess = readEnv(name);
            return !string.IsNullOrEmpty(fromProcess) ? fromProcess : fileValues.GetValueOrDefault(name);
        }

#pragma warning disable S1075 // seam-owned dev default upstream; loopback is the dev contract here
        var platformApiUrl = Get(Prefix + "PLATFORM_API_URL") ?? "http://localhost:5000";
#pragma warning restore S1075
        var mode = ResolveMode(Get(EnvironmentVariableNames.Mode), platformApiUrl);

        var botApiUrl = Get(Prefix + "BOT_API_URL");
        if (!string.IsNullOrWhiteSpace(botApiUrl))
        {
            if (!Uri.TryCreate(botApiUrl, UriKind.Absolute, out var botApiUri)
                || (!string.Equals(botApiUri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal)
                    && !string.Equals(botApiUri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)))
            {
                throw new InvalidOperationException(
                    $"{Prefix}BOT_API_URL must be an absolute http(s) URL when set; got '{botApiUrl}'.");
            }

            // The bot token rides every request — plain http is only tolerable against
            // loopback emulators; a remote http endpoint would expose it to MITM.
            if (string.Equals(botApiUri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal)
                && !botApiUri.IsLoopback)
            {
                throw new InvalidOperationException(
                    $"{Prefix}BOT_API_URL must use https for non-loopback hosts; got '{botApiUrl}'.");
            }
        }

        var options = new TelegramOptions
        {
            Mode = mode,
            BotToken = Get(Prefix + "BOT_TOKEN"),
            BotApiUrl = string.IsNullOrWhiteSpace(botApiUrl) ? null : botApiUrl,
            PlatformApiUrl = platformApiUrl,
            ApiKey = Get(Prefix + "API_KEY") ?? string.Empty,
            DataRoot = Get(Prefix + "DATA_ROOT")
                ?? Path.Combine(contentRoot.Value, "data"),
            PollIntervalSeconds = ParseInt(Get(Prefix + "POLL_INTERVAL_SECONDS"), 30),
            FeedSyncIntervalSeconds = 60,
            DeliveryIntervalMilliseconds = 1000,
            MaxFeedPagesPerCycle = 10,
            MaxQueryFeedsPerCycle = ParseInt(Get(Prefix + "MAX_QUERY_FEEDS_PER_CYCLE"), 25),
            DeliveryBatchSize = 50,
            FeedFilter = Get(Prefix + "FEED_FILTER"),
            // Bridge MOSTAQLK_FF_* (and any future flag env) from .env into the evaluator.
            EnvReader = Get,
        };

        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(options.BotToken))
        {
            missing.Add(Prefix + "BOT_TOKEN");
        }

        if (string.IsNullOrWhiteSpace(options.ApiKey))
        {
            missing.Add(Prefix + "API_KEY");
        }

        if (!Uri.TryCreate(options.PlatformApiUrl, UriKind.Absolute, out var apiUri)
            || (!string.Equals(apiUri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal)
                && !string.Equals(apiUri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException(
                $"{Prefix}PLATFORM_API_URL must be an absolute http(s) URL; got '{options.PlatformApiUrl}'.");
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                "Telegram bot configuration is incomplete. Missing required environment variables: "
                + string.Join(", ", missing)
                + ". Set them in the process environment or apps/telegram/.env (see .env.example).");
        }

        // Strict registry validation for the telegram surface: required-in-mode
        // variables and forbidden loopback upstreams fail boot with names only.
        var values = EnvironmentRegistry.All
            .Where(d => !d.Key.EndsWith('*'))
            .ToDictionary(d => d.Key, d => Get(d.Key), StringComparer.Ordinal);

        EnvironmentValidator.ThrowIfInvalid(values, mode, "telegram");
        EnvironmentContext.Use(mode);

        return options;
    }

    /// <summary>
    /// Resolves the canonical mode: explicit <c>MOSTAQLK_ENV</c> wins; an
    /// unrecognized value fails boot; unset infers from the API upstream —
    /// loopback means a local development bot, a remote URL means a deployed
    /// one (production is the safe default for ambiguous remote configs).
    /// </summary>
    private static EnvironmentMode ResolveMode(string? rawMode, string platformApiUrl)
    {
        if (EnvironmentModeParser.TryParse(rawMode, out var mode))
        {
            return mode;
        }

        if (!string.IsNullOrWhiteSpace(rawMode))
        {
            throw EnvironmentConfigException.Create(
                EnvironmentViolationCodes.InvalidMode,
                $"{EnvironmentVariableNames.Mode}='{rawMode}' is not a recognized mode. Accepted: dev|test|staging|production (+aliases).");
        }

        return EnvironmentLoopback.IsLoopbackUrl(platformApiUrl)
            ? EnvironmentMode.Development
            : EnvironmentMode.Production;
    }

    /// <summary>
    /// Parses a <c>.env</c> file via DotNetEnv without touching the process
    /// environment: <c>KEY=VALUE</c> lines, <c>#</c> comments, optional
    /// surrounding quotes, <c>export</c> prefixes and <c>${VAR}</c>
    /// interpolation. Later duplicate keys win within the file; process
    /// environment always overrides file values. A missing file yields an
    /// empty map.
    /// </summary>
    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "dotenv-parse-fail-fast")]
    internal static IReadOnlyDictionary<string, string> ReadDotEnv(string path)
    {
        // NoEnvVars loads still accumulate into the library's static
        // FakeEnvVars (used for ${} interpolation lookups); clear it so each
        // Load is deterministic and test runs cannot leak values across files.
        DotNetEnv.Env.FakeEnvVars.Clear();
        try
        {
            return DotNetEnv.Env.NoEnvVars().Load(path).ToDotEnvDictionary();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Failed to parse .env file '{path}'. Every non-empty line must be a KEY=VALUE assignment, a comment, or blank.",
                ex);
        }
    }

    private static int ParseInt(string? raw, int fallback) =>
        int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? parsed
            : fallback;
}

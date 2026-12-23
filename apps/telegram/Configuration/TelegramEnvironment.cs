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

        var options = new TelegramOptions
        {
            BotToken = Get(Prefix + "BOT_TOKEN"),
            PlatformApiUrl = Get(Prefix + "PLATFORM_API_URL") ?? "http://localhost:5000",
            ApiKey = Get(Prefix + "API_KEY") ?? string.Empty,
            DataRoot = Get(Prefix + "DATA_ROOT")
                ?? Path.Combine(contentRoot.Value, "data"),
            PollIntervalSeconds = ParseInt(Get(Prefix + "POLL_INTERVAL_SECONDS"), 30),
            FeedSyncIntervalSeconds = 60,
            DeliveryIntervalMilliseconds = 1000,
            MaxFeedPagesPerCycle = 10,
            DeliveryBatchSize = 50,
            FeedFilter = Get(Prefix + "FEED_FILTER"),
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
            || (apiUri.Scheme != Uri.UriSchemeHttp && apiUri.Scheme != Uri.UriSchemeHttps))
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

        return options;
    }

    /// <summary>
    /// Parses a minimal <c>.env</c> file: <c>KEY=VALUE</c> lines, <c>#</c> comments,
    /// optional surrounding quotes, blank lines skipped. Later duplicate keys win
    /// within the file; process environment always overrides file values.
    /// </summary>
    internal static IReadOnlyDictionary<string, string> ReadDotEnv(string path)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!File.Exists(path))
        {
            return values;
        }

        foreach (var rawLine in File.ReadLines(path))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            if (line.StartsWith("export ", StringComparison.Ordinal))
            {
                line = line[7..].TrimStart();
            }

            var separator = line.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (value.Length >= 2
                && ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
            {
                value = value[1..^1];
            }

            if (key.Length > 0)
            {
                values[key] = value;
            }
        }

        return values;
    }

    private static int ParseInt(string? raw, int fallback) =>
        int.TryParse(raw, out var parsed) && parsed > 0 ? parsed : fallback;
}

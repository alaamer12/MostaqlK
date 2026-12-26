using MostaqlK.Core.Environment;

namespace MostaqlK.Telegram.Configuration;

/// <summary>Bot runtime options bound from MOSTAQLK_TG_* environment variables.</summary>
public sealed class TelegramOptions
{
    public const string SectionName = "Telegram";

    /// <summary>
    /// Canonical deployment mode resolved from <c>MOSTAQLK_ENV</c> (or
    /// inferred: loopback API URL → dev, remote → production). Drives the
    /// ambient <see cref="EnvironmentContext"/> capability matrix.
    /// </summary>
    public EnvironmentMode Mode { get; set; } = EnvironmentMode.Development;

    /// <summary>Bot token from BotFather — required unless a fake transport is injected.</summary>
    public string? BotToken { get; set; }

    /// <summary>
    /// Optional Bot API base-URL override (local emulator / private bot API
    /// server). <see langword="null"/> means the real api.telegram.org.
    /// </summary>
    public string? BotApiUrl { get; set; }

    /// <summary>
    /// Platform API v1 base URL (admin host). Empty until the env seam binds
    /// it — the seam owns the dev default so this options type never carries
    /// a loopback literal (env-hygiene gate).
    /// </summary>
    public string PlatformApiUrl { get; set; } = string.Empty;

    /// <summary>Consumer API key (mk_...) provisioned via admin CLI.</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>
    /// Merged process-env &gt; .env reader captured by the environment seam. Bridges
    /// <c>MOSTAQLK_FF_*</c> file values into the flag evaluator, which otherwise sees
    /// process environment only. <see langword="null"/> outside <see cref="TelegramEnvironment.Load"/>.
    /// </summary>
    public Func<string, string?>? EnvReader { get; set; }

    /// <summary>Local data root for telegram.sv1.db.</summary>
    public string DataRoot { get; set; } = "data";

    /// <summary>Long-poll timeout per GetUpdates call.</summary>
    public int PollIntervalSeconds { get; set; } = 30;

    /// <summary>Feed sync cadence.</summary>
    public int FeedSyncIntervalSeconds { get; set; } = 60;

    /// <summary>Delivery drain cadence.</summary>
    public int DeliveryIntervalMilliseconds { get; set; } = 1000;

    /// <summary>Max feed pages consumed per sync cycle (safety bound).</summary>
    public int MaxFeedPagesPerCycle { get; set; } = 10;

    /// <summary>
    /// Max distinct saved-query feeds synced per cycle (safety bound). Cycles rotate
    /// through the query set so every query is polled within ceil(N / cap) cycles —
    /// an unbounded fan-out would exceed the cycle interval and the consumer rate limit.
    /// </summary>
    public int MaxQueryFeedsPerCycle { get; set; } = 25;

    /// <summary>Ledger rows claimed per dispatch cycle.</summary>
    public int DeliveryBatchSize { get; set; } = 50;

    /// <summary>Optional hermetic feed filter forwarded to GET /projects.</summary>
    public string? FeedFilter { get; set; }
}

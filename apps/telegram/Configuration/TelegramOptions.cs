namespace MostaqlK.Telegram.Configuration;

/// <summary>Bot runtime options bound from MOSTAQLK_TG_* environment variables.</summary>
public sealed class TelegramOptions
{
    public const string SectionName = "Telegram";

    /// <summary>Bot token from BotFather — required unless a fake transport is injected.</summary>
    public string? BotToken { get; set; }

    /// <summary>Platform API v1 base URL (admin host).</summary>
    public string PlatformApiUrl { get; set; } = "http://localhost:5000";

    /// <summary>Consumer API key (mk_...) provisioned via admin CLI.</summary>
    public string ApiKey { get; set; } = string.Empty;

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

    /// <summary>Ledger rows claimed per dispatch cycle.</summary>
    public int DeliveryBatchSize { get; set; } = 50;

    /// <summary>Optional hermetic feed filter forwarded to GET /projects.</summary>
    public string? FeedFilter { get; set; }
}

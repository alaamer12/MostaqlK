namespace MostaqlK.Core.Environment;

/// <summary>
/// Single-origin constants for every environment variable name. Surfaces and
/// gates reference these — never a re-typed literal — so a rename is a
/// one-line change and drift is impossible by construction.
/// </summary>
public static class EnvironmentVariableNames
{
    // Canonical mode
    public const string Mode = "MOSTAQLK_ENV";

    // Release channel override for non-MAUI hosts (admin, telegram); MAUI hosts
    // stamp the channel from their own build metadata instead.
    public const string Channel = "MOSTAQLK_CHANNEL";

    // Admin host
    public const string AdminDataRoot = "Admin__DataRoot";
    public const string AdminDataRootAlias = "ADMIN_DATA_ROOT";
    public const string AdminEmail = "ADMIN_EMAIL";
    public const string AdminPassword = "ADMIN_PASSWORD";
    public const string RailwayVolumeMountPath = "RAILWAY_VOLUME_MOUNT_PATH";
    public const string DotNetRunningInContainer = "DOTNET_RUNNING_IN_CONTAINER";
    public const string AdminAspNetCoreEnvironment = "ASPNETCORE_ENVIRONMENT";

    // Telegram bot
    public const string TelegramBotToken = "MOSTAQLK_TG_BOT_TOKEN";
    public const string TelegramBotApiUrl = "MOSTAQLK_TG_BOT_API_URL";
#pragma warning disable S6418 // variable NAME constant, not a secret value
    public const string TelegramApiKey = "MOSTAQLK_TG_API_KEY";
#pragma warning restore S6418
    public const string TelegramPlatformApiUrl = "MOSTAQLK_TG_PLATFORM_API_URL";
    public const string TelegramDataRoot = "MOSTAQLK_TG_DATA_ROOT";
    public const string TelegramPollIntervalSeconds = "MOSTAQLK_TG_POLL_INTERVAL_SECONDS";
    public const string TelegramFeedFilter = "MOSTAQLK_TG_FEED_FILTER";
    public const string TelegramMaxQueryFeedsPerCycle = "MOSTAQLK_TG_MAX_QUERY_FEEDS_PER_CYCLE";

    // Web (Astro SSR + scripts)
    public const string WebAppEnv = "APP_ENV";
    public const string WebAppChannel = "APP_CHANNEL";
    public const string WebSiteUrl = "SITE_URL";
    public const string WebPbUrl = "PB_URL";
    public const string WebPbSuperuserEmail = "PB_SUPERUSER_EMAIL";
    public const string WebPbSuperuserPassword = "PB_SUPERUSER_PASSWORD";
    public const string WebSessionSecret = "SESSION_SECRET";
    public const string WebSessionCookieName = "SESSION_COOKIE_NAME";
    public const string WebSessionCookieSecure = "SESSION_COOKIE_SECURE";
    public const string WebSmtpHost = "SMTP_HOST";
    public const string WebSmtpPort = "SMTP_PORT";
    public const string WebSmtpSecure = "SMTP_SECURE";
    public const string WebSmtpUser = "SMTP_USER";
    public const string WebSmtpPassword = "SMTP_PASSWORD";
    public const string WebSmtpFrom = "SMTP_FROM";
    public const string WebContactRecipient = "CONTACT_RECIPIENT";
    public const string WebLogLevel = "LOG_LEVEL";
    public const string WebPbDataDir = "PB_DATA_DIR";
    public const string WebPbHttp = "PB_HTTP";
    public const string WebPbMigrationsDir = "PB_MIGRATIONS_DIR";
    public const string WebPbHooksDir = "PB_HOOKS_DIR";
    public const string WebE2eBaseUrl = "E2E_BASE_URL";
    public const string WebNodeEnv = "NODE_ENV";

    // Shared .NET tier
    public const string SharedTestDataRoot = "MOSTAQLK_TEST_DATA_ROOT";
    public const string SharedDbLatency = "MOSTAQLK_DB_LATENCY";
    public const string SharedCookieInline = "MOSTAQLK_COOKIE_";
    public const string SharedElharefaApiBaseUrl = "MOSTAQLK_ELHAREFA_API_BASE_URL";

    /// <summary>Suffix marking the cookie-file variant of a <see cref="SharedCookieInline"/> name.</summary>
    public const string SharedCookieFileSuffix = "_FILE";
    public const string SharedTraceFeed = "MOSTAQLK_TRACE_FEED";
    public const string SharedDiagCom = "MOSTAQLK_DIAG_COM";
    public const string SharedDiagNet = "MOSTAQLK_DIAG_NET";
    public const string SharedNoSettle = "MOSTAQLK_NO_SETTLE";
    public const string SharedTestRadarFault = "MOSTAQLK_TEST_RADAR_FAULT";
    public const string SharedNoWatchdog = "MOSTAQLK_NO_WATCHDOG";
    public const string SharedMemoryLimitBytes = "MOSTAQLK_MEMORY_LIMIT_BYTES";
    public const string SharedLiveIngestion = "MOSTAQLK_LIVE_INGESTION";
    public const string SharedLive = "MOSTAQLK_LIVE";
    public const string SharedE2eAllowFixture = "MOSTAQLK_E2E_ALLOW_FIXTURE";
    public const string SharedE2eFixturePath = "MOSTAQLK_E2E_FIXTURE_PATH";
    public const string SharedE2eCaptureBaselines = "MOSTAQLK_E2E_CAPTURE_BASELINES";

    // Feature flags — the single literal home for the MOSTAQLK_FF_ prefix;
    // FeatureFlags.ToEnvironmentVariableName consumes this constant.
    public const string FeatureFlagPrefix = "MOSTAQLK_FF_";

    // Admin E2E harness
    public const string E2eAdminUrl = "ADMIN_E2E_URL";
    public const string E2eAdminEmail = "ADMIN_E2E_EMAIL";
    public const string E2eAdminPassword = "ADMIN_E2E_PASSWORD";
    public const string E2eEvidenceDir = "EVIDENCE_DIR";
    public const string E2eAdminAssemblyDir = "ADMIN_E2E_ASSEMBLY_DIR";
    public const string E2eAdminDataRoot = "ADMIN_E2E_DATA_ROOT";

    // System / toolchain
    public const string DotNetBundleExtractBaseDir = "DOTNET_BUNDLE_EXTRACT_BASE_DIR";
    public const string Ci = "CI";
    public const string Port = "PORT";
    public const string Path = "PATH";
}

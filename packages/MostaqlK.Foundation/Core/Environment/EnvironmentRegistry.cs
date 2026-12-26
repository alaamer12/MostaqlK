namespace MostaqlK.Core.Environment;

/// <summary>Who may read a variable and through which loading channel.</summary>
public enum EnvironmentExposure
{
    /// <summary>Secrets and private server config; never client-exposed, never logged.</summary>
    ServerSecret,

    /// <summary>Non-secret server configuration.</summary>
    ServerConfig,

    /// <summary>Values safe to serialize into a client/browser bundle (public prefix required).</summary>
    ClientPublic,

    /// <summary>Build-time only; frozen into an artifact.</summary>
    BuildOnly,

    /// <summary>Owned by the OS/toolchain/runtime; read-only, never repurposed.</summary>
    SystemReadOnly,
}

/// <summary>When the value is loaded relative to the artifact lifecycle.</summary>
public enum EnvironmentLoadingPhase
{
    RuntimeServer,
    SsrHydrated,
    BuildTimeStatic,
    EdgePerRequest,
}

/// <summary>
/// One declaration per environment variable — the single registry every
/// surface, template, drift gate and validator derives from. Fields mirror
/// the descriptor contract: owner surfaces, exposure, phase, schema hint,
/// accepted/rejected examples, per-mode requirement, secret flag, and the
/// only place a default may live.
/// </summary>
public sealed record EnvironmentVariableDescriptor(
    string Key,
    EnvironmentExposure Exposure,
    EnvironmentLoadingPhase Phase,
    string OwnerSurfaces,
    string Description,
    string ValueType,
    IReadOnlyList<EnvironmentMode> RequiredIn,
    bool Secret,
    string? Default = null,
    string? AcceptedExamples = null,
    string? RejectedExamples = null)
{
    /// <summary>True when the variable must be present (non-empty) in <paramref name="mode"/>.</summary>
    public bool IsRequiredIn(EnvironmentMode mode) => RequiredIn.Contains(mode);
}

/// <summary>
/// The canonical registry of every environment variable the repository
/// reads. Names marked <see cref="EnvironmentExposure.SystemReadOnly"/> are
/// toolchain-owned and never repurposed; names with a wildcard suffix
/// (<c>*</c>) declare a family (e.g. <c>MOSTAQLK_FF_*</c>).
/// </summary>
public static class EnvironmentRegistry
{
    /// <summary>All declared variables. Keep in sync with .env templates, astro schema, and code.</summary>
    public static IReadOnlyList<EnvironmentVariableDescriptor> All { get; } = new EnvironmentVariableDescriptor[]
    {
        // ---- Canonical mode ----
        new(
            EnvironmentVariableNames.Mode,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "all",
            "Canonical deployment mode: dev | test | staging | production. Surfaces map it to their toolchain var; missing in deployed contexts fails boot.",
            "enum: dev|test|staging|production (+aliases dev/development/local, test, staging/stage/stg, prod/production)",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: null,
            AcceptedExamples: "dev, test, staging, production",
            RejectedExamples: "anything else -> ENV-003 invalid mode"),

        // ---- Admin host (apps/admin) ----
        new(
            EnvironmentVariableNames.Channel,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin/telegram/web",
            "Release channel stamp for non-MAUI hosts: stable | canary. MAUI hosts derive the channel from build metadata; this var pins ChannelIdentity on server/headless surfaces so their data roots and identities stay channel-isolated.",
            "stable | canary",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "stable",
            AcceptedExamples: "stable, canary",
            RejectedExamples: "anything else -> treated as stable"),
        new(
            EnvironmentVariableNames.AdminDataRoot,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin",
            "Root directory for admin_live.db and admin artifacts.",
            "absolute or admin-root-relative path",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: ".data (dev) | /data (container/prod)",
            AcceptedExamples: ".data, /data, D:\\data"),
        new(
            EnvironmentVariableNames.AdminDataRootAlias,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin",
            "Flat-name alias for Admin__DataRoot honored by DotEnvLoader.ResolveDataRoot (env-file friendly).",
            "absolute or admin-root-relative path",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.AdminEmail,
            EnvironmentExposure.ServerSecret,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin",
            "Initial admin account email (first-boot provisioning).",
            "email",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: true,
            AcceptedExamples: "admin@example.com"),
        new(
            EnvironmentVariableNames.AdminPassword,
            EnvironmentExposure.ServerSecret,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin",
            "Initial admin account password (first-boot provisioning).",
            "password, min length enforced by identity layer",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: true),
        new(
            EnvironmentVariableNames.RailwayVolumeMountPath,
            EnvironmentExposure.SystemReadOnly,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin",
            "Railway platform volume mount; fallback DataRoot on the Railway surface.",
            "absolute path",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.DotNetRunningInContainer,
            EnvironmentExposure.SystemReadOnly,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin/runtime",
            "Set by the .NET runtime inside containers; gates .env loading and DataRoot defaults.",
            "\"true\" | unset",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),

        // ---- Telegram bot (apps/telegram) ----
        new(
            EnvironmentVariableNames.TelegramBotToken,
            EnvironmentExposure.ServerSecret,
            EnvironmentLoadingPhase.RuntimeServer,
            "telegram",
            "Telegram Bot API token from @BotFather. Required at boot.",
            "bot token",
            RequiredIn: new[] { EnvironmentMode.Development, EnvironmentMode.Test, EnvironmentMode.Staging, EnvironmentMode.Production },
            Secret: true),
        new(
            EnvironmentVariableNames.TelegramBotApiUrl,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "telegram",
            "Optional Bot API base-URL override for a local/private bot API server (E2E emulator). Unset uses api.telegram.org; loopback is forbidden in staging/production.",
            "absolute http(s) URL, no path",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "https://api.telegram.org"),
        new(
            EnvironmentVariableNames.TelegramApiKey,
            EnvironmentExposure.ServerSecret,
            EnvironmentLoadingPhase.RuntimeServer,
            "telegram",
            "Scoped Platform API consumer key (projects:read, sources:read). Required at boot.",
            "mk_... consumer key",
            RequiredIn: new[] { EnvironmentMode.Development, EnvironmentMode.Test, EnvironmentMode.Staging, EnvironmentMode.Production },
            Secret: true),
        new(
            EnvironmentVariableNames.TelegramPlatformApiUrl,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "telegram",
            "Platform API v1 base URL on the admin host. Must be non-loopback in staging/production.",
            "absolute http(s) URL, no trailing slash",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "http://localhost:5000 (dev/test only; forbidden staging/prod)",
            AcceptedExamples: "https://admin.example.com"),
        new(
            EnvironmentVariableNames.TelegramDataRoot,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "telegram",
            "Root directory for telegram.sv{N}.db (channel-isolated).",
            "absolute path",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "<contentRoot>/data"),
        new(
            EnvironmentVariableNames.TelegramPollIntervalSeconds,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "telegram",
            "Telegram long-poll timeout per GetUpdates call.",
            "positive integer seconds",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "30"),
        new(
            EnvironmentVariableNames.TelegramFeedFilter,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "telegram",
            "Optional hermetic feed filter forwarded to GET /api/v1/projects.",
            "hermetic filter expression",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.TelegramMaxQueryFeedsPerCycle,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "telegram",
            "Round-robin cap on per-cycle query-feed fan-out (adversarial-audit bound).",
            "positive integer",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "registry default in TelegramOptions"),

        // ---- Web surface (apps/web, Astro SSR) ----
        new(
            EnvironmentVariableNames.WebAppEnv,
            EnvironmentExposure.ServerSecret,
            EnvironmentLoadingPhase.SsrHydrated,
            "web",
            "Web mode variable: development | test | staging | production (astro:env secret channel; maps MOSTAQLK_ENV).",
            "enum: development|test|staging|production",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "development (local only)",
            AcceptedExamples: "development, test, staging, production",
            RejectedExamples: "unrecognized -> astro:env validation failure"),
        new(
            EnvironmentVariableNames.WebAppChannel,
            EnvironmentExposure.ServerSecret,
            EnvironmentLoadingPhase.SsrHydrated,
            "web",
            "Web release-channel stamp: stable | canary. Canary deployments get a '_canary'-suffixed session cookie so channels never share session state.",
            "stable | canary",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "stable",
            AcceptedExamples: "stable, canary",
            RejectedExamples: "anything else -> treated as stable"),
        new(
            EnvironmentVariableNames.WebSiteUrl,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.SsrHydrated,
            "web",
            "Canonical public origin of the web app (canonical URLs, OG tags).",
            "absolute http(s) origin",
            RequiredIn: new[] { EnvironmentMode.Staging, EnvironmentMode.Production },
            Secret: false,
            Default: "http://127.0.0.1:4321 (dev/test only)",
            AcceptedExamples: "https://mostaqlk.com"),
        new(
            EnvironmentVariableNames.WebPbUrl,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.SsrHydrated,
            "web",
            "PocketBase base URL; loopback forbidden in staging/production.",
            "absolute http(s) URL",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "http://127.0.0.1:8090 (dev/test only)"),
        new(
            EnvironmentVariableNames.WebPbSuperuserEmail,
            EnvironmentExposure.ServerSecret,
            EnvironmentLoadingPhase.RuntimeServer,
            "web",
            "PocketBase superuser email; required only for privileged account deletion.",
            "email",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: true),
        new(
            EnvironmentVariableNames.WebPbSuperuserPassword,
            EnvironmentExposure.ServerSecret,
            EnvironmentLoadingPhase.RuntimeServer,
            "web",
            "PocketBase superuser password.",
            "password",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: true),
        new(
            EnvironmentVariableNames.WebSessionSecret,
            EnvironmentExposure.ServerSecret,
            EnvironmentLoadingPhase.RuntimeServer,
            "web",
            "Session signing secret; required (>=32 chars) in production-behavior modes.",
            "random >=32 chars",
            RequiredIn: new[] { EnvironmentMode.Staging, EnvironmentMode.Production },
            Secret: true),
        new(
            EnvironmentVariableNames.WebSessionCookieName,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.SsrHydrated,
            "web",
            "Session cookie name; production uses __Host- prefix with secure=true.",
            "cookie name",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "mostaqlk_session"),
        new(
            EnvironmentVariableNames.WebSessionCookieSecure,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.SsrHydrated,
            "web",
            "Secure flag for the session cookie; forced true in production-behavior modes.",
            "boolean",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "false (dev/test)"),
        new(
            EnvironmentVariableNames.WebSmtpHost,
            EnvironmentExposure.ServerSecret,
            EnvironmentLoadingPhase.RuntimeServer,
            "web",
            "SMTP relay host for transactional mail; optional locally.",
            "hostname",
            RequiredIn: new[] { EnvironmentMode.Staging, EnvironmentMode.Production },
            Secret: false),
        new(
            EnvironmentVariableNames.WebSmtpPort,
            EnvironmentExposure.ServerSecret,
            EnvironmentLoadingPhase.RuntimeServer,
            "web",
            "SMTP relay port.",
            "integer 1-65535",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "1025"),
        new(
            EnvironmentVariableNames.WebSmtpSecure,
            EnvironmentExposure.ServerSecret,
            EnvironmentLoadingPhase.RuntimeServer,
            "web",
            "SMTP TLS flag.",
            "boolean",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "false"),
        new(
            EnvironmentVariableNames.WebSmtpUser,
            EnvironmentExposure.ServerSecret,
            EnvironmentLoadingPhase.RuntimeServer,
            "web",
            "SMTP username (optional).",
            "string",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: true),
        new(
            EnvironmentVariableNames.WebSmtpPassword,
            EnvironmentExposure.ServerSecret,
            EnvironmentLoadingPhase.RuntimeServer,
            "web",
            "SMTP password (optional).",
            "string",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: true),
        new(
            EnvironmentVariableNames.WebSmtpFrom,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "web",
            "From header for transactional mail; production must use a verified domain address.",
            "RFC 5322 mailbox",
            RequiredIn: new[] { EnvironmentMode.Staging, EnvironmentMode.Production },
            Secret: false,
            Default: "<product display name> <no-reply@localhost> (dev/test only; see apps/web/astro.config.ts)"),
        new(
            EnvironmentVariableNames.WebContactRecipient,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "web",
            "Contact-form recipient mailbox.",
            "email",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.WebLogLevel,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "web",
            "Server log verbosity.",
            "enum: debug|info|warn|error",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "info"),
        new(
            EnvironmentVariableNames.WebPbDataDir,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.BuildTimeStatic,
            "web/scripts",
            "PocketBase data directory for local scripts.",
            "path",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.WebPbHttp,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.BuildTimeStatic,
            "web/scripts",
            "PocketBase bind address for local scripts; loopback only.",
            "host:port",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "127.0.0.1:8090"),
        new(
            EnvironmentVariableNames.WebPbMigrationsDir,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.BuildTimeStatic,
            "web/scripts",
            "PocketBase migrations directory for local scripts.",
            "path",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.WebPbHooksDir,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.BuildTimeStatic,
            "web/scripts",
            "PocketBase JS hooks directory for local scripts.",
            "path",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.WebE2eBaseUrl,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "web/tests",
            "Playwright base URL override for e2e runs.",
            "absolute http(s) URL",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "http://127.0.0.1:4321"),

        // ---- Shared .NET tier (packages/, runtime/, capabilities/, sources/) ----
        new(
            EnvironmentVariableNames.SharedTestDataRoot,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "desktop/mobile tests",
            "ChannelIdentity test hook: redirects the persistent data root in UI tests.",
            "absolute path",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.SharedDbLatency,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "runtime",
            "Debug poison: artificial SQLite latency (ms) for contention testing; honored only when test hooks capability is on.",
            "non-negative integer ms",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.SharedCookieInline,
            EnvironmentExposure.ServerSecret,
            EnvironmentLoadingPhase.RuntimeServer,
            "runtime",
            "MOSTAQLK_COOKIE_<SOURCE> / _FILE: cookie injection seam for source sessions; honored only with test hooks capability.",
            "cookie header value or file path",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: true),
        new(
            EnvironmentVariableNames.SharedElharefaApiBaseUrl,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "sources/MostaqlK.Sources.Elharefa",
            "Optional Elharefa JSON-API base-URL override (emulator/proxy). Unset uses https://api.elharefa.com; must be an absolute http(s) URL.",
            "absolute http(s) URL",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "https://api.elharefa.com"),
        new(
            EnvironmentVariableNames.SharedTraceFeed,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "runtime",
            "Feed pipeline trace toggle (MOSTAQLK_TRACE_FEED=0|1); dev/test diagnostics.",
            "0 | 1",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.SharedDiagCom,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "maui.shared",
            "COM exception diagnostics toggle; dev/test only.",
            "0 | 1",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.SharedDiagNet,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "maui.shared",
            "Network interaction diagnostics toggle; dev/test only.",
            "0 | 1",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.SharedNoSettle,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "maui.shared",
            "Disables content-settle waits for UI tests; test capability only.",
            "0 | 1",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.SharedTestRadarFault,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "maui.shared",
            "Injects a radar pipeline fault for UI tests; test capability only.",
            "0 | 1",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.SharedNoWatchdog,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "desktop",
            "Disables the Windows app watchdog; dev/test only.",
            "0 | 1",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.SharedMemoryLimitBytes,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin",
            "Container memory limit override for the cgroup reader; platform-injected.",
            "positive integer bytes",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.SharedLiveIngestion,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin/tests",
            "Opt-in live-ingestion lane marker for tests; never set in deployed contexts.",
            "\"1\" to enable",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.SharedLive,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin/tests",
            "Live-lane opt-in marker (companion to MOSTAQLK_LIVE_INGESTION).",
            "\"1\" to enable",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.SharedE2eAllowFixture,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin",
            "Explicit opt-in required before MOSTAQLK_E2E_FIXTURE_PATH is honored; production-behavior modes refuse.",
            "\"1\" to enable",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.SharedE2eFixturePath,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin",
            "Offline dashboard fixture path; honored only with MOSTAQLK_E2E_ALLOW_FIXTURE=1 and never in production.",
            "absolute file path",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.SharedE2eCaptureBaselines,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin/tests",
            "E2E baseline-capture toggle.",
            "\"1\" to enable",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),

        // ---- Feature flags (owned by RuntimeFeatureFlagEvaluator) ----
        new(
            EnvironmentVariableNames.FeatureFlagPrefix + "*",
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "all .NET surfaces",
            $"{EnvironmentVariableNames.FeatureFlagPrefix}<FLAG_KEY> env overrides for feature flags; read only by RuntimeFeatureFlagEvaluator.",
            "true|false|1|0|on|off",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),

        // ---- System / toolchain (read-only) ----
        new(
            EnvironmentVariableNames.DotNetBundleExtractBaseDir,
            EnvironmentExposure.SystemReadOnly,
            EnvironmentLoadingPhase.RuntimeServer,
            "desktop/windows",
            ".NET single-file bundle extraction override; platform plumbing.",
            "absolute path",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.Ci,
            EnvironmentExposure.SystemReadOnly,
            EnvironmentLoadingPhase.RuntimeServer,
            "ci",
            "CI provider marker.",
            "non-empty",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.Port,
            EnvironmentExposure.SystemReadOnly,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin/containers",
            "Container HTTP listen port (platform-injected).",
            "integer 1-65535",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.Path,
            EnvironmentExposure.SystemReadOnly,
            EnvironmentLoadingPhase.RuntimeServer,
            "desktop/windows",
            "OS PATH; platform plumbing, never repurposed.",
            "path list",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.AdminAspNetCoreEnvironment,
            EnvironmentExposure.SystemReadOnly,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin",
            "ASP.NET host environment name; toolchain-owned, MOSTAQLK_ENV maps onto it.",
            "Development|Staging|Production",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.WebNodeEnv,
            EnvironmentExposure.SystemReadOnly,
            EnvironmentLoadingPhase.RuntimeServer,
            "web",
            "Node toolchain env name; astro:env APP_ENV is the project mode var.",
            "development|test|production",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.E2eAdminUrl,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin/tests",
            "Admin E2E base URL override.",
            "absolute http(s) URL",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false,
            Default: "http://127.0.0.1:5099"),
        new(
            EnvironmentVariableNames.E2eAdminEmail,
            EnvironmentExposure.ServerSecret,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin/tests",
            "Admin E2E login email override.",
            "email",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: true,
            Default: "admin@example.test"),
        new(
            EnvironmentVariableNames.E2eAdminPassword,
            EnvironmentExposure.ServerSecret,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin/tests",
            "Admin E2E login password override.",
            "password",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: true,
            Default: "SyntheticOnly123!"),
        new(
            EnvironmentVariableNames.E2eEvidenceDir,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin/tests",
            "E2E evidence output directory override.",
            "path",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.E2eAdminAssemblyDir,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin/tests",
            "E2E assembly directory override for DuckDB reader.",
            "path",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
        new(
            EnvironmentVariableNames.E2eAdminDataRoot,
            EnvironmentExposure.ServerConfig,
            EnvironmentLoadingPhase.RuntimeServer,
            "admin/tests",
            "E2E isolated data root override.",
            "path",
            RequiredIn: Array.Empty<EnvironmentMode>(),
            Secret: false),
    };

    /// <summary>Finds the descriptor for <paramref name="key"/>, or null when undeclared.</summary>
    public static EnvironmentVariableDescriptor? Find(string key)
    {
        foreach (var descriptor in All)
        {
            if (string.Equals(descriptor.Key, key, StringComparison.Ordinal))
            {
                return descriptor;
            }

            if (descriptor.Key.EndsWith('*')
                && key.StartsWith(descriptor.Key[..^1], StringComparison.Ordinal))
            {
                return descriptor;
            }
        }

        return null;
    }
}

using System.Net;
using MostaqlK.Core.FlowControl;
using MostaqlK.Core.Platform;

namespace MostaqlK.Admin.Configuration;

public sealed class AdminOptions
{
    public const string SectionName = "Admin";

    public string DataRoot { get; set; } = "/data";
    public string? AdminEmail { get; set; }
    public string? AdminPassword { get; set; }
    public int HangfireWorkerCount { get; set; } = SurfaceFlowEnvelope.AdminWeb.DefaultHangfireWorkers!.Value.Primitive.Value;
    /// <summary>
    /// Decoupled HTTP ingestion I/O concurrency (1..16, default 8; ADR-0024 Q2), bounded by
    /// <see cref="SurfaceFlowEnvelope.AdminWeb"/> and Loop B memory pressure.
    /// </summary>
    public int IngestionIoConcurrency { get; set; } = SurfaceFlowEnvelope.AdminWeb.DefaultGlobalInFlightIo.Primitive.Value;
    public long MaxAttachmentBytes { get; set; } = 25L * 1024 * 1024;
    public string[] TrustedProxyCidrs { get; set; } = (string[])DefaultTrustedProxyCidrs.Clone();

    /// <summary>Default cadence for the saved-search query poller (per-query floor is 5 min).</summary>
    public const string DefaultQueryPollCron = "*/5 * * * *";

    /// <summary>
    /// Cron for the saved-search query poller (<c>mostaqlk-admin-query-discovery</c>). Per-query
    /// spacing is enforced by <c>last_polled_at_utc</c>, so this only bounds scheduler granularity;
    /// tests/dev can tighten it (e.g. <c>* * * * *</c>) without touching the 5-minute poll floor.
    /// </summary>
    public string QueryPollCron { get; set; } = DefaultQueryPollCron;

    /// <summary>
    /// Channel file suffix derived from <see cref="ChannelIdentity"/>: stable artifacts keep their
    /// historical names; canary artifacts carry <c>.canary</c> so both channels can share one
    /// <see cref="DataRoot"/> without ever opening the same database or settings file.
    /// </summary>
    private static string ChannelFileSuffix => ChannelIdentity.IsCanary ? ".canary" : string.Empty;

    public string LiveDatabasePath => Path.Combine(DataRoot, $"admin_live{ChannelFileSuffix}.db");
    public string IdentityDatabasePath => Path.Combine(DataRoot, $"identity{ChannelFileSuffix}.db");
    public string HangfireDatabasePath => Path.Combine(DataRoot, $"hangfire{ChannelFileSuffix}.db");
    public string AnalyticsDatabasePath => Path.Combine(DataRoot, $"analytics{ChannelFileSuffix}.duckdb");
    public string ArchiveDirectory => Path.Combine(DataRoot, $"archive{ChannelFileSuffix}");
    public string KeysDirectory => Path.Combine(DataRoot, $"keys{ChannelFileSuffix}");
    public string SettingsPath => Path.Combine(DataRoot, $"settings{ChannelFileSuffix}.json");
    public string AttachmentsDirectory => Path.Combine(DataRoot, $"attachments{ChannelFileSuffix}");

    /// <summary>
    /// True when the trusted-proxy list is still the shipped default. Those ranges cover every private
    /// and CGNAT network, which is convenient on a self-hosted LAN but lets any peer on a platform mesh
    /// forge <c>X-Forwarded-For</c> and slip past the per-IP login throttle. A hosted deployment should
    /// pin the gateway address; the startup warning says so instead of silently trusting the world.
    /// </summary>
    public bool UsesDefaultWideProxyRanges => TrustedProxyCidrs.Length == DefaultTrustedProxyCidrs.Length
        && TrustedProxyCidrs.SequenceEqual(DefaultTrustedProxyCidrs, StringComparer.Ordinal);

    private static readonly string[] DefaultTrustedProxyCidrs =
    [
        "127.0.0.1/32", "::1/128", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "100.64.0.0/10", "fc00::/7",
    ];

    public void Validate()
    {
        if (!Path.IsPathFullyQualified(DataRoot))
        {
            throw new InvalidOperationException("Admin:DataRoot must be an absolute path.");
        }

        var envelope = SurfaceFlowEnvelope.AdminWeb;
        HangfireWorkerCount = Math.Clamp(
            HangfireWorkerCount,
            envelope.MinHangfireWorkers!.Value.Primitive.Value,
            envelope.MaxHangfireWorkers!.Value.Primitive.Value);
        IngestionIoConcurrency = Math.Clamp(
            IngestionIoConcurrency,
            envelope.MinGlobalInFlightIo.Primitive.Value,
            envelope.MaxGlobalInFlightIoCeiling.Primitive.Value);
        if (string.IsNullOrWhiteSpace(QueryPollCron))
        {
            QueryPollCron = DefaultQueryPollCron;
        }
        if (MaxAttachmentBytes <= 0)
        {
            throw new InvalidOperationException("Admin:MaxAttachmentBytes must be positive.");
        }

        if (TrustedProxyCidrs is null || TrustedProxyCidrs.Length == 0)
        {
            throw new InvalidOperationException("Admin:TrustedProxyCidrs must contain at least one trusted proxy range.");
        }

        foreach (var cidr in TrustedProxyCidrs)
        {
            _ = IPNetwork.Parse(cidr);
        }
    }
}

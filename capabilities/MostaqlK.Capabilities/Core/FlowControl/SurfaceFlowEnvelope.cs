using MostaqlK.Core.ConfigBounds;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FlowControl;

/// <summary>
/// Declarative per-surface flow-control envelope defining concurrency bounds,
/// Flink-style credit pools, SQLite write-barrier micro-batch limits, and allowed
/// transport tiers (ADR-0024 v2.1 §2.5, Q1–Q2).
/// Mobile splits orthogonally into <see cref="MobileLocalStandalone"/> and <see cref="MobileCloudPush"/>.
/// </summary>
public sealed record SurfaceFlowEnvelope(
    ConfigEnvelopeId Id,
    FeatureSurface Surface,
    MobileSyncMode? SyncMode,
    ConcurrencyPermitCount MinGlobalInFlightIo,
    ConcurrencyPermitCount DefaultGlobalInFlightIo,
    ConcurrencyPermitCount MaxGlobalInFlightIoCeiling,
    NonNegativeInt MaxScrapingConcurrency,
    NonNegativeInt MaxQuerySyncConcurrency,
    ConcurrencyPermitCount? MinHangfireWorkers,
    ConcurrencyPermitCount? DefaultHangfireWorkers,
    ConcurrencyPermitCount? MaxHangfireWorkers,
    FlowCreditCount ExclusiveCreditsPerSource,
    FlowCreditCount FloatingCredits,
    PositiveInt MaxSinkBatchSize,
    SpacingMilliseconds SinkFlushWindowMs,
    IReadOnlySet<NonEmptyString> AllowedTransportTiers)
{
    /// <summary>True when this surface/mode is permitted to perform direct external scraping.</summary>
    public PlainBool IsScrapingAllowed => PlainBool.From(MaxScrapingConcurrency.Value > 0);

    /// <summary>Returns whether <paramref name="tier"/> is permitted by this surface envelope.</summary>
    public PlainBool AllowsTransportTier(TransportTier tier) =>
        PlainBool.From(AllowedTransportTiers.Contains(tier.ToWire().AsNonEmpty()));

    /// <summary>Admin server host envelope (512 MB swapless container; Hangfire 1..4 decoupled from I/O 1..16 per Q2).</summary>
    public static SurfaceFlowEnvelope AdminWeb { get; } = new(
        Id: ConfigEnvelopeId.From(PlainString.From("flow_admin_web")),
        Surface: FeatureSurface.AdminWeb,
        SyncMode: null,
        MinGlobalInFlightIo: Permit(1),
        DefaultGlobalInFlightIo: Permit(8),
        MaxGlobalInFlightIoCeiling: Permit(16),
        MaxScrapingConcurrency: NN(16),
        MaxQuerySyncConcurrency: NN(0),
        MinHangfireWorkers: Permit(1),
        DefaultHangfireWorkers: Permit(2),
        MaxHangfireWorkers: Permit(4),
        ExclusiveCreditsPerSource: Credits(2),
        FloatingCredits: Credits(16),
        MaxSinkBatchSize: Pos(64),
        SinkFlushWindowMs: Ms(35),
        AllowedTransportTiers: TransportTierNames.All);

    /// <summary>Desktop MAUI host envelope (interactive UI responsiveness priority).</summary>
    public static SurfaceFlowEnvelope MauiDesktop { get; } = new(
        Id: ConfigEnvelopeId.From(PlainString.From("flow_maui_desktop")),
        Surface: FeatureSurface.MauiDesktop,
        SyncMode: null,
        MinGlobalInFlightIo: Permit(1),
        DefaultGlobalInFlightIo: Permit(4),
        MaxGlobalInFlightIoCeiling: Permit(8),
        MaxScrapingConcurrency: NN(8),
        MaxQuerySyncConcurrency: NN(0),
        MinHangfireWorkers: null,
        DefaultHangfireWorkers: null,
        MaxHangfireWorkers: null,
        ExclusiveCreditsPerSource: Credits(2),
        FloatingCredits: Credits(8),
        MaxSinkBatchSize: Pos(32),
        SinkFlushWindowMs: Ms(25),
        AllowedTransportTiers: TransportTierNames.All);

    /// <summary>Mobile <c>LocalStandalone</c> mode: direct on-device scraping within OS caps using native TLS handlers (Q1).</summary>
    public static SurfaceFlowEnvelope MobileLocalStandalone { get; } = new(
        Id: ConfigEnvelopeId.From(PlainString.From("flow_mobile_local_standalone")),
        Surface: FeatureSurface.MauiAndroid,
        SyncMode: MobileSyncMode.LocalStandalone,
        MinGlobalInFlightIo: Permit(1),
        DefaultGlobalInFlightIo: Permit(2),
        MaxGlobalInFlightIoCeiling: Permit(4),
        MaxScrapingConcurrency: NN(4),
        MaxQuerySyncConcurrency: NN(0),
        MinHangfireWorkers: null,
        DefaultHangfireWorkers: null,
        MaxHangfireWorkers: null,
        ExclusiveCreditsPerSource: Credits(1),
        FloatingCredits: Credits(4),
        MaxSinkBatchSize: Pos(16),
        SinkFlushWindowMs: Ms(25),
        AllowedTransportTiers: TransportTierNames.RequestsAndAuto);

    /// <summary>Mobile <c>CloudPush</c> mode: 0 RPM local scraping; delta sync concurrency 1..2 over Platform API HTTPS (Q1).</summary>
    public static SurfaceFlowEnvelope MobileCloudPush { get; } = new(
        Id: ConfigEnvelopeId.From(PlainString.From("flow_mobile_cloud_push")),
        Surface: FeatureSurface.MauiAndroid,
        SyncMode: MobileSyncMode.CloudPush,
        MinGlobalInFlightIo: Permit(1),
        DefaultGlobalInFlightIo: Permit(2),
        MaxGlobalInFlightIoCeiling: Permit(2),
        MaxScrapingConcurrency: NN(0),
        MaxQuerySyncConcurrency: NN(0),
        MinHangfireWorkers: null,
        DefaultHangfireWorkers: null,
        MaxHangfireWorkers: null,
        ExclusiveCreditsPerSource: Credits(1),
        FloatingCredits: Credits(2),
        MaxSinkBatchSize: Pos(32),
        SinkFlushWindowMs: Ms(25),
        AllowedTransportTiers: TransportTierNames.None);

    /// <summary>Telegram bot host envelope: 0 RPM direct scraping; Platform API query sync concurrency 4.</summary>
    public static SurfaceFlowEnvelope TelegramBot { get; } = new(
        Id: ConfigEnvelopeId.From(PlainString.From("flow_telegram_bot")),
        Surface: FeatureSurface.TelegramBot,
        SyncMode: null,
        MinGlobalInFlightIo: Permit(1),
        DefaultGlobalInFlightIo: Permit(4),
        MaxGlobalInFlightIoCeiling: Permit(4),
        MaxScrapingConcurrency: NN(0),
        MaxQuerySyncConcurrency: NN(4),
        MinHangfireWorkers: null,
        DefaultHangfireWorkers: null,
        MaxHangfireWorkers: null,
        ExclusiveCreditsPerSource: Credits(1),
        FloatingCredits: Credits(8),
        MaxSinkBatchSize: Pos(50),
        SinkFlushWindowMs: Ms(25),
        AllowedTransportTiers: TransportTierNames.None);

    /// <summary>All canonical surface flow envelopes.</summary>
    public static IReadOnlyList<SurfaceFlowEnvelope> All { get; } =
    [
        AdminWeb,
        MauiDesktop,
        MobileLocalStandalone,
        MobileCloudPush,
        TelegramBot,
    ];

    /// <summary>Resolves the canonical flow envelope for <paramref name="surface"/> and optional <paramref name="mobileSyncMode"/>.</summary>
    public static SurfaceFlowEnvelope ForSurface(
        FeatureSurface surface,
        MobileSyncMode mobileSyncMode = MobileSyncMode.LocalStandalone) =>
        surface switch
        {
            FeatureSurface.AdminWeb => AdminWeb,
            FeatureSurface.MauiDesktop => MauiDesktop,
            FeatureSurface.MauiAndroid or FeatureSurface.MauiIos =>
                mobileSyncMode == MobileSyncMode.CloudPush
                    ? MobileCloudPush with { Surface = surface }
                    : MobileLocalStandalone with { Surface = surface },
            FeatureSurface.TelegramBot => TelegramBot,
            _ => throw FlowControlErrors.InvalidBound(NonEmptyString.From(PlainString.From(nameof(surface))), PlainString.From(surface.ToString())),
        };

    private static ConcurrencyPermitCount Permit(int value) => ConcurrencyPermitCount.From(PlainInt.From(value));
    private static FlowCreditCount Credits(int value) => FlowCreditCount.From(PlainInt.From(value));
    private static PositiveInt Pos(int value) => PositiveInt.From(PlainInt.From(value));
    private static NonNegativeInt NN(int value) => NonNegativeInt.From(PlainInt.From(value));
    private static SpacingMilliseconds Ms(int value) => SpacingMilliseconds.From(PlainInt.From(value));
}

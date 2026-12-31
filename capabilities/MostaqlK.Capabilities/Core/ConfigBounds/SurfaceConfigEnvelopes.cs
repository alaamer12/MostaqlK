using MostaqlK.Core.Configuration;
using MostaqlK.Core.Environment;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.ConfigBounds;

/// <summary>
/// Canonical surface envelopes (spec §2.5). Each declares the host's numeric
/// ceilings as data — enforcement resolves them through
/// <see cref="EffectiveConfigResolver"/>, never through hardcoded clamps.
/// Telegram consumes the Platform API only and never scrapes: its rate bound
/// is fixed at 0.
/// </summary>
public static class SurfaceConfigEnvelopes
{
    private static ConfigBoundConstraint Row(
        SettingKey key, int min, int max, string reason) =>
        new(BoundLimitingLayer.Surface, key,
            new NumericBound(PlainInt.From(min), PlainInt.From(max)),
            BoundReasonCode.From(PlainString.From(reason)));

    /// <summary>Admin surface: RPM 1..120, detail fetches 1..8, Hangfire workers 1..8, ingestion I/O concurrency 1..16.</summary>
    public static ISurfaceConfigEnvelope Admin { get; } = new SurfaceConfigEnvelope(
        ConfigEnvelopeId.From(PlainString.From("admin")),
        FeatureSurface.AdminWeb,
        [
            Row(SettingsKeys.MaxRequestsPerMinute, 1, 120, "surface_envelope"),
            Row(SettingsKeys.MaxConcurrentDetailFetches, 1, 8, "surface_envelope"),
            Row(AdminWorkerCountKey, 1, 8, "surface_envelope"),
            Row(AdminIngestionConcurrencyKey, 1, 16, "surface_envelope"),
        ],
        TransportTierNames.All);

    /// <summary>Desktop surface: RPM 1..24, detail fetches 1..4.</summary>
    public static ISurfaceConfigEnvelope Desktop { get; } = new SurfaceConfigEnvelope(
        ConfigEnvelopeId.From(PlainString.From("desktop")),
        FeatureSurface.MauiDesktop,
        [
            Row(SettingsKeys.MaxRequestsPerMinute, 1, 24, "surface_envelope"),
            Row(SettingsKeys.MaxConcurrentDetailFetches, 1, 4, "surface_envelope"),
        ],
        TransportTierNames.All);

    private static readonly IReadOnlyList<ConfigBoundConstraint> MobileBounds =
    [
        Row(SettingsKeys.MaxRequestsPerMinute, 1, 10, "surface_envelope"),
        Row(SettingsKeys.MaxConcurrentDetailFetches, 1, 2, "surface_envelope"),
    ];

    /// <summary>Mobile-Android surface: RPM 1..10, detail fetches 1..2; permits Requests + Auto via native OS TLS handlers (Q1).</summary>
    public static ISurfaceConfigEnvelope MobileAndroid { get; } = new SurfaceConfigEnvelope(
        ConfigEnvelopeId.From(PlainString.From("mobile_android")),
        FeatureSurface.MauiAndroid,
        MobileBounds,
        TransportTierNames.RequestsAndAuto);

    /// <summary>Mobile-iOS surface: identical bounds to Android (shared mobile policy); permits Requests + Auto via native OS TLS handlers (Q1).</summary>
    public static ISurfaceConfigEnvelope MobileIos { get; } = new SurfaceConfigEnvelope(
        ConfigEnvelopeId.From(PlainString.From("mobile_ios")),
        FeatureSurface.MauiIos,
        MobileBounds,
        TransportTierNames.RequestsAndAuto);

    /// <summary>Telegram surface: consumes the Platform API only — zero direct scraping.</summary>
    public static ISurfaceConfigEnvelope Telegram { get; } = new SurfaceConfigEnvelope(
        ConfigEnvelopeId.From(PlainString.From("telegram")),
        FeatureSurface.TelegramBot,
        [
            Row(SettingsKeys.MaxRequestsPerMinute, 0, 0, "surface_envelope"),
            Row(SettingsKeys.MaxConcurrentDetailFetches, 0, 0, "surface_envelope"),
        ],
        TransportTierNames.None);

    /// <summary>Every registered envelope.</summary>
    public static IReadOnlyList<ISurfaceConfigEnvelope> All { get; } = [Admin, Desktop, MobileAndroid, MobileIos, Telegram];

    /// <summary>Setting key for the Admin Hangfire worker count bound row.</summary>
    public static SettingKey AdminWorkerCountKey { get; } =
        SettingKey.From(PlainString.From("settings_admin_worker_count"));

    /// <summary>Setting key for the decoupled Admin ingestion I/O concurrency bound row (1..16, default 8; ADR-0024 Q2).</summary>
    public static SettingKey AdminIngestionConcurrencyKey => SettingsKeys.AdminIngestionIoConcurrency;
}

/// <summary>
/// Transport-tier wire-name sets used by surface envelopes. Derived from
/// <see cref="TransportTier.ToWire"/> — the transport ADR owns the vocabulary;
/// envelopes never restate the literals.
/// </summary>
public static class TransportTierNames
{
    /// <summary>All four ladder tiers.</summary>
    public static IReadOnlySet<NonEmptyString> All { get; } = new[]
    {
        TransportTier.Requests, TransportTier.Cffi, TransportTier.Custom, TransportTier.Auto,
    }.Select(t => t.ToWire().AsNonEmpty()).ToHashSet();

    /// <summary>Plain HTTP tier only (mobile data frugality).</summary>
    public static IReadOnlySet<NonEmptyString> RequestsOnly { get; } =
        new HashSet<NonEmptyString> { TransportTier.Requests.ToWire().AsNonEmpty() };

    /// <summary>Managed HTTP and adaptive Auto tiers (Mobile LocalStandalone via native OS TLS handlers, zero Loxifi).</summary>
    public static IReadOnlySet<NonEmptyString> RequestsAndAuto { get; } = new[]
    {
        TransportTier.Requests, TransportTier.Auto,
    }.Select(t => t.ToWire().AsNonEmpty()).ToHashSet();

    /// <summary>No direct transport (API-consuming surfaces).</summary>
    public static IReadOnlySet<NonEmptyString> None { get; } = new HashSet<NonEmptyString>();
}

/// <summary>
/// Layer-1 contributor: global safety guardrails every surface inherits.
/// These are the outermost fail-safe numbers — per-source and per-surface
/// bounds only ever narrow them.
/// </summary>
public sealed class SystemConfigBoundsContributor : IConfigBoundsContributor
{
    private static readonly IReadOnlyDictionary<SettingKey, NumericBound> SafetyBounds =
        new Dictionary<SettingKey, NumericBound>
        {
            [SettingsKeys.MaxRequestsPerMinute] = new(PlainInt.From(1), PlainInt.From(300)),
            [SettingsKeys.PollIntervalSeconds] = new(PlainInt.From(10), PlainInt.From(3600)),
            [SettingsKeys.MaxConcurrentDetailFetches] = new(PlainInt.From(1), PlainInt.From(16)),
            [SurfaceConfigEnvelopes.AdminWorkerCountKey] = new(PlainInt.From(1), PlainInt.From(16)),
            [SurfaceConfigEnvelopes.AdminIngestionConcurrencyKey] = new(PlainInt.From(1), PlainInt.From(16)),
        };

    /// <inheritdoc />
    public BoundLimitingLayer Layer => BoundLimitingLayer.System;

    /// <inheritdoc />
    public IReadOnlyList<ConfigBoundConstraint> GetConstraints(ConfigResolutionRequest request) =>
        SafetyBounds.TryGetValue(request.Key, out var bound)
            ? [new ConfigBoundConstraint(
                BoundLimitingLayer.System, request.Key, bound,
                BoundReasonCode.From(PlainString.From("system_safety")))]
            : [];
}

/// <summary>
/// Layer-2 contributor: per-source remote tolerance ceilings declared on
/// <see cref="ISourceDescriptor"/> (<c>MaxRequestsPerMinute</c>,
/// <c>MinSafePollIntervalSeconds</c>/<c>MaxPollIntervalSeconds</c>). A source
/// with no declared ceiling contributes nothing — the descriptor contract
/// already defaults <c>MaxRequestsPerMinute</c>.
/// </summary>
public sealed class SourceConfigBoundsContributor : IConfigBoundsContributor
{
    private readonly Func<SourceId, ISourceDescriptor?> _descriptorFor;

    /// <summary>Creates the contributor.</summary>
    /// <param name="descriptorFor">Resolves a source id to its descriptor (registry lookup); null = unknown source.</param>
    public SourceConfigBoundsContributor(Func<SourceId, ISourceDescriptor?> descriptorFor) =>
        _descriptorFor = descriptorFor ?? throw new ArgumentNullException(nameof(descriptorFor));

    /// <inheritdoc />
    public BoundLimitingLayer Layer => BoundLimitingLayer.Source;

    /// <inheritdoc />
    public IReadOnlyList<ConfigBoundConstraint> GetConstraints(ConfigResolutionRequest request)
    {
        if (request.Source is not { } sourceId || _descriptorFor(sourceId) is not { } descriptor)
        {
            return [];
        }

        var rows = new List<ConfigBoundConstraint>();
        var reason = BoundReasonCode.From(PlainString.From("source_tolerance"));

        if (request.Key == SettingsKeys.MaxRequestsPerMinute)
        {
            rows.Add(new ConfigBoundConstraint(
                BoundLimitingLayer.Source, request.Key,
                new NumericBound(null, PlainInt.From(descriptor.MaxRequestsPerMinute.Primitive.Value)),
                reason));
        }
        else if (request.Key == SettingsKeys.PollIntervalSeconds)
        {
            rows.Add(new ConfigBoundConstraint(
                BoundLimitingLayer.Source, request.Key,
                new NumericBound(
                    PlainInt.From(descriptor.MinSafePollIntervalSeconds.Primitive.Value),
                    PlainInt.From(SourceCadence.MaxPollIntervalSeconds.Primitive.Value)),
                reason));
        }

        return rows;
    }
}

/// <summary>
/// Layer-4 contributor: Channel × Environment overrides. Hosts register
/// explicit rows per (setting, channel, environment); absent rows contribute
/// nothing. Keeps env-specific widening/narrowing as data, never code branches.
/// </summary>
public sealed class ChannelEnvironmentConfigBoundsContributor : IConfigBoundsContributor
{
    private readonly IReadOnlyDictionary<(SettingKey Key, ReleaseChannel Channel, EnvironmentMode Environment), NumericBound> _rows;

    /// <summary>Creates the contributor from explicit override rows.</summary>
    public ChannelEnvironmentConfigBoundsContributor(
        IReadOnlyDictionary<(SettingKey, ReleaseChannel, EnvironmentMode), NumericBound>? rows = null) =>
        _rows = rows ?? new Dictionary<(SettingKey, ReleaseChannel, EnvironmentMode), NumericBound>();

    /// <inheritdoc />
    public BoundLimitingLayer Layer => BoundLimitingLayer.ChannelEnvironment;

    /// <inheritdoc />
    public IReadOnlyList<ConfigBoundConstraint> GetConstraints(ConfigResolutionRequest request) =>
        _rows.TryGetValue((request.Key, request.Channel, request.Environment), out var bound)
            ? [new ConfigBoundConstraint(
                BoundLimitingLayer.ChannelEnvironment, request.Key, bound,
                BoundReasonCode.From(PlainString.From("channel_environment")))]
            : [];
}

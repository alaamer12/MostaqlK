using System.Text.Json;
using System.Text.Json.Serialization;
using MostaqlK.Core.Access;
using MostaqlK.Core.Authority;
using MostaqlK.Core.Configuration;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Runtime.Features.Access;

/// <summary>
/// Offline-resilience + lock-free read cache for the Tier-50/Tier-60 snapshot
/// authorities (<see cref="IEntitlementSnapshotSource"/> /
/// <see cref="IQuotaSnapshotSource"/>). Mirrors
/// <see cref="MostaqlK.Runtime.Features.Flags.LocalFlagSnapshotCache"/>: fresh
/// snapshots persist atomically (temp file + replace); on source failure the
/// last good snapshot is served inside a stale-grace window; corrupt files are
/// preserved for forensics and report no usable cache.
/// <para>
/// Reads (<see cref="CurrentEntitlement"/>, <see cref="CurrentQuota"/>,
/// <see cref="CurrentPlanBounds"/>) are lock-free — they observe the last
/// published immutable pair and never touch disk or the network. Refreshes go
/// through <see cref="RefreshAsync"/> only, keeping billing I/O off hot paths.
/// </para>
/// </summary>
public sealed class LocalEntitlementSnapshotCache
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly IEntitlementSnapshotSource? _entitlements;
    private readonly IQuotaSnapshotSource? _quotas;
    private readonly FilePathBrand _filePath;
    private readonly IAuthorityBus? _authorityBus;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _staleGrace;
    private readonly SemaphoreSlim _gate = new(1, 1);

    // Immutable pair published atomically; readers never lock.
    private volatile SnapshotPair? _current;

    /// <summary>
    /// Initializes the cache. <paramref name="filePath"/> must already be
    /// channel-isolated by the host (e.g. <c>Settings/access[.canary].snapshot.json</c>).
    /// Either source may be null — that half of the pair is simply never refreshed.
    /// </summary>
    public LocalEntitlementSnapshotCache(
        IEntitlementSnapshotSource? entitlements,
        IQuotaSnapshotSource? quotas,
        FilePathBrand filePath,
        IAuthorityBus? authorityBus = null,
        TimeProvider? clock = null,
        TimeSpan? staleGrace = null)
    {
        _entitlements = entitlements;
        _quotas = quotas;
        _filePath = filePath;
        _authorityBus = authorityBus;
        _clock = clock ?? TimeProvider.System;
        _staleGrace = staleGrace ?? TimeSpan.FromHours(24);
        if (_staleGrace < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(staleGrace), _staleGrace, "Stale grace window must be non-negative.");
        }
    }

    /// <summary>The persisted snapshot path (diagnostics).</summary>
    public FilePathBrand FilePath => _filePath;

    /// <summary>Lock-free read of the last published entitlement snapshot for <paramref name="subject"/>.</summary>
    public EntitlementSnapshot? CurrentEntitlement(BucketSubjectKey subject) =>
        _current?.Entitlement is { } entitlement && entitlement.Subject == subject ? entitlement : null;

    /// <summary>Lock-free read of the last published quota snapshot for <paramref name="subject"/>.</summary>
    public QuotaSnapshot? CurrentQuota(BucketSubjectKey subject) =>
        _current?.Quota is { } quota && quota.Subject == subject ? quota : null;

    /// <summary>Lock-free read of the plan-layer config bounds for <paramref name="subject"/> (empty when none).</summary>
    public IReadOnlyDictionary<SettingKey, NumericBound> CurrentPlanBounds(BucketSubjectKey subject) =>
        CurrentEntitlement(subject)?.ConfigBounds
        ?? (IReadOnlyDictionary<SettingKey, NumericBound>)new Dictionary<SettingKey, NumericBound>();

    /// <summary>
    /// Refreshes both snapshots for <paramref name="subject"/>: fresh results are
    /// served immediately and persisted atomically; source failures fall back to
    /// the persisted snapshot inside the stale-grace window. Publishes
    /// <see cref="AccessSnapshotUpdated"/> when the pair changed.
    /// </summary>
    public async Task RefreshAsync(BucketSubjectKey subject, CancellationToken cancellationToken = default)
    {
        var readCorrupt = false;
        SnapshotPair? pair = _current;
        if (pair is null)
        {
            var read = await TryReadAsync(cancellationToken).ConfigureAwait(false);
            pair = read.Pair;
            readCorrupt = read.Corrupt;
        }

        // Filter to the requested subject BEFORE any grace fallback — prevents cross-subject leakage.
        EntitlementSnapshot? priorEntitlement = pair?.Entitlement?.Subject == subject ? pair.Entitlement : null;
        QuotaSnapshot? priorQuota = pair?.Quota?.Subject == subject ? pair.Quota : null;
        EntitlementSnapshot? entitlement = priorEntitlement;
        QuotaSnapshot? quota = priorQuota;
        var anyFreshSuccess = false;
        var anyChange = false;

        if (_entitlements is not null)
        {
            var fresh = _entitlements.GetSnapshot(subject);
            if (fresh.IsOk.Value)
            {
                entitlement = fresh.Value;
                anyFreshSuccess = true;
                anyChange |= !Equals(priorEntitlement, entitlement);
            }
            else
            {
                entitlement = WithinGrace(pair, priorEntitlement);
                if (entitlement is not null)
                {
                    InteractionLogger.Mark(
                        PlainString.From("LocalEntitlementSnapshotCache.StaleEntitlementFallback"),
                        PlainString.From("Warning"),
                        new { subject = subject.ToString(), error = fresh.Error.Code.Value });
                }
                else
                {
                    InteractionLogger.Failure(
                        PlainString.From("LocalEntitlementSnapshotCache.EntitlementRefresh"),
                        AccessErrors.SnapshotStale(fresh.Error.Cause),
                        new { subject = subject.ToString(), innerError = fresh.Error.Code.Value });
                    anyChange |= priorEntitlement is not null;
                }
            }
        }

        if (_quotas is not null)
        {
            var fresh = _quotas.GetSnapshot(subject);
            if (fresh.IsOk.Value)
            {
                quota = fresh.Value;
                anyFreshSuccess = true;
                anyChange |= !Equals(priorQuota, quota);
            }
            else
            {
                quota = WithinGrace(pair, priorQuota);
                if (quota is not null)
                {
                    InteractionLogger.Mark(
                        PlainString.From("LocalEntitlementSnapshotCache.StaleQuotaFallback"),
                        PlainString.From("Warning"),
                        new { subject = subject.ToString(), error = fresh.Error.Code.Value });
                }
                else
                {
                    InteractionLogger.Failure(
                        PlainString.From("LocalEntitlementSnapshotCache.QuotaRefresh"),
                        AccessErrors.SnapshotStale(fresh.Error.Cause),
                        new { subject = subject.ToString(), innerError = fresh.Error.Code.Value });
                    anyChange |= priorQuota is not null;
                }
            }
        }

        var refreshedAt = anyFreshSuccess
            ? UtcInstant.Now(_clock)
            : pair?.RefreshedAtUtc ?? UtcInstant.Now(_clock);
        var next = new SnapshotPair(entitlement, quota, refreshedAt);
        _current = next;

        // Preserve corrupt snapshot files untouched for forensics when no fresh snapshot arrived.
        if (anyFreshSuccess || (!readCorrupt && (entitlement is not null || quota is not null)))
        {
            await PersistAsync(next, cancellationToken).ConfigureAwait(false);
        }

        if (anyChange)
        {
            _authorityBus?.Publish(new AccessSnapshotUpdated(
                subject,
                PlainBool.From(entitlement is not null),
                PlainBool.From(quota is not null)));
        }
    }

    private TSnapshot? WithinGrace<TSnapshot>(SnapshotPair? pair, TSnapshot? cached)
        where TSnapshot : class
    {
        if (cached is null || pair is null)
        {
            return null;
        }

        return UtcInstant.Now(_clock).Value - pair.RefreshedAtUtc.Value <= _staleGrace ? cached : null;
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Ignored, Label = "cache persistence is best-effort; a read-only profile must not break access evaluation")]
    private async Task PersistAsync(SnapshotPair pair, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var path = _filePath.Primitive.Value;
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tmp = path + ".tmp";
            var json = JsonSerializer.Serialize(SnapshotFileDto.From(pair), JsonOptions);
            await File.WriteAllTextAsync(tmp, json, cancellationToken).ConfigureAwait(false);
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Cache persistence is best-effort; a read-only profile must not
            // break access evaluation.
            EngineCrashReporter.Report(PlainString.From("LocalEntitlementSnapshotCache.Persist"), ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Ignored, Label = "corrupt snapshot file is preserved for forensics and treated as absent cache")]
    private async Task<(SnapshotPair? Pair, bool Corrupt)> TryReadAsync(CancellationToken cancellationToken)
    {
        var path = _filePath.Primitive.Value;
        if (!File.Exists(path))
        {
            return (null, false);
        }

        try
        {
            var json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            var dto = JsonSerializer.Deserialize<SnapshotFileDto>(json, JsonOptions);
            var pair = dto?.ToPair(UtcInstant.Now(_clock));
            if (pair is null)
            {
                InteractionLogger.Failure(
                    PlainString.From("LocalEntitlementSnapshotCache.CorruptSnapshot"),
                    AccessErrors.SnapshotCorrupt(),
                    new { path });
                return (null, true);
            }

            return (pair, false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Corrupt snapshot: preserve the file for forensics and report no
            // usable cache — souls treat absent snapshots as ungated/unmetered.
            InteractionLogger.Failure(
                PlainString.From("LocalEntitlementSnapshotCache.CorruptSnapshot"),
                AccessErrors.SnapshotCorrupt(ex),
                new { path });
            return (null, true);
        }
    }

    private sealed record SnapshotPair(EntitlementSnapshot? Entitlement, QuotaSnapshot? Quota, UtcInstant RefreshedAtUtc);

    private sealed record EntitlementDto(
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("plan")] string Plan,
        [property: JsonPropertyName("featureGrants")] List<string> FeatureGrants,
        [property: JsonPropertyName("configBounds")] List<BoundDto> ConfigBounds,
        [property: JsonPropertyName("capturedAtUtc")] string CapturedAtUtc)
    {
        public static EntitlementDto From(EntitlementSnapshot s) => new(
            s.Subject.ToString(),
            s.Plan.ToString(),
            s.FeatureGrants.Select(f => f.ToString()).ToList(),
            s.ConfigBounds.Select(pair => new BoundDto(pair.Key.ToString(), pair.Value.Min?.Value, pair.Value.Max?.Value, pair.Value.Default?.Value)).ToList(),
            s.CapturedAtUtc.Primitive.ToIsoString());

        public EntitlementSnapshot? ToSnapshot()
        {
            if (!BucketSubjectKey.TryFrom(PlainString.From(Subject), out var subject)
                || !PlanTierId.TryFrom(PlainString.From(Plan), out var plan)
                || !UtcInstant.TryParse(PlainString.From(CapturedAtUtc), out var captured))
            {
                return null;
            }

            var grants = new HashSet<FeatureId>();
            foreach (var grant in FeatureGrants)
            {
                if (FeatureId.TryFrom(PlainString.From(grant), out var feature))
                {
                    grants.Add(feature);
                }
            }

            var bounds = new Dictionary<SettingKey, NumericBound>();
            foreach (var bound in ConfigBounds)
            {
                if (SettingKey.TryFrom(PlainString.From(bound.Key), out var key))
                {
                    bounds[key] = new NumericBound(
                        bound.Min is { } min ? PlainInt.From(min) : null,
                        bound.Max is { } max ? PlainInt.From(max) : null,
                        bound.Default is { } def ? PlainInt.From(def) : null);
                }
            }

            return new EntitlementSnapshot(subject, plan, grants, bounds, UtcTimestamp.From(captured));
        }
    }

    private sealed record QuotaDto(
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("windowStartUtc")] string WindowStartUtc,
        [property: JsonPropertyName("resetAtUtc")] string ResetAtUtc,
        [property: JsonPropertyName("usage")] List<MetricValueDto> Usage,
        [property: JsonPropertyName("limits")] List<MetricValueDto> Limits)
    {
        public static QuotaDto From(QuotaSnapshot s) => new(
            s.Subject.ToString(),
            s.WindowStartUtc.Primitive.ToIsoString(),
            s.ResetAtUtc.Primitive.ToIsoString(),
            s.Usage.Select(pair => new MetricValueDto(pair.Key.ToString(), pair.Value.Value)).ToList(),
            s.Limits.Select(pair => new MetricValueDto(pair.Key.ToString(), pair.Value.Value)).ToList());

        public QuotaSnapshot? ToSnapshot()
        {
            if (!BucketSubjectKey.TryFrom(PlainString.From(Subject), out var subject)
                || !UtcInstant.TryParse(PlainString.From(WindowStartUtc), out var windowStart)
                || !UtcInstant.TryParse(PlainString.From(ResetAtUtc), out var resetAt))
            {
                return null;
            }

            var usage = ReadMetrics(Usage);
            var limits = ReadMetrics(Limits);
            return usage is null || limits is null
                ? null
                : new QuotaSnapshot(subject, UtcTimestamp.From(windowStart), UtcTimestamp.From(resetAt), usage, limits);
        }

        private static Dictionary<QuotaMetricId, NonNegativeInt>? ReadMetrics(List<MetricValueDto> rows)
        {
            var map = new Dictionary<QuotaMetricId, NonNegativeInt>();
            foreach (var row in rows)
            {
                if (!QuotaMetricId.TryFrom(PlainString.From(row.Key), out var metric)
                    || !NonNegativeInt.TryFrom(PlainInt.From(row.Value), out var value))
                {
                    return null;
                }

                map[metric] = value;
            }

            return map;
        }
    }

    private sealed record BoundDto(string Key, int? Min, int? Max, int? Default);

    private sealed record MetricValueDto(string Key, int Value);

    private sealed record SnapshotFileDto(
        [property: JsonPropertyName("entitlement")] EntitlementDto? Entitlement,
        [property: JsonPropertyName("quota")] QuotaDto? Quota,
        [property: JsonPropertyName("refreshedAtUtc")] string? RefreshedAtUtc = null)
    {
        public static SnapshotFileDto From(SnapshotPair pair) => new(
            pair.Entitlement is { } e ? EntitlementDto.From(e) : null,
            pair.Quota is { } q ? QuotaDto.From(q) : null,
            pair.RefreshedAtUtc.ToIsoString());

        public SnapshotPair? ToPair(UtcInstant fallbackRefreshedAtUtc)
        {
            // A file that fails either half is treated as wholly unusable —
            // half-trusted billing state is worse than none.
            var entitlement = Entitlement?.ToSnapshot();
            if (Entitlement is not null && entitlement is null)
            {
                return null;
            }

            var quota = Quota?.ToSnapshot();
            if (Quota is not null && quota is null)
            {
                return null;
            }

            var refreshedAt = RefreshedAtUtc is { } raw
                && UtcInstant.TryParse(PlainString.From(raw), out var parsed)
                ? parsed
                : fallbackRefreshedAtUtc;

            return new SnapshotPair(entitlement, quota, refreshedAt);
        }
    }
}

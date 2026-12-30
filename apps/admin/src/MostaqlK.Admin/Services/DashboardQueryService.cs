using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Services;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using static MostaqlK.Admin.Analytics.TypedArgs;

namespace MostaqlK.Admin.Services;

public sealed class DashboardQueryService(
    IAnalyticsProjection projection,
    SourceRegistry registry,
    AnalyticsResourceProbe resources,
    AnalyticsOperationLog operationLog,
    TimeProvider? timeProvider = null) : IDashboardQueryService
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    [ErrorOutcome(ErrorOutcome.Handled, Label = "dashboard query failures are recorded in the operation log and returned as AnalyticsErrors")]
    public async Task<Result<QueryEnvelope<DashboardPayload>>> QueryAsync(
        DashboardQuery query,
        CancellationToken cancellationToken = default)
    {
        var startedAtRaw = _timeProvider.GetUtcNow();
        var startedAt = UtcTimestamp.From(UtcInstant.From(startedAtRaw));
        OperationId? operationId = null;
        try
        {
            operationId = OperationId.From(PlainString.From(Guid.NewGuid().ToString("N")));
            var now = UtcTimestamp.From(UtcInstant.From(_timeProvider.GetUtcNow()));
            var scopeResult = AnalyticsQueryValidator.Validate(query, registry, now);
            if (scopeResult.IsError.Value)
            {
                return Result<QueryEnvelope<DashboardPayload>>.Err(scopeResult.Error);
            }

            var scope = scopeResult.Value;
            var leaseResult = await projection.AcquireReadLeaseAsync(cancellationToken).ConfigureAwait(false);
            if (leaseResult.IsError.Value)
            {
                return Result<QueryEnvelope<DashboardPayload>>.Err(leaseResult.Error);
            }

            using var readLease = leaseResult.Value;
            var statusResult = await projection.EnsureFreshAsync(TimeSpan.FromMinutes(5), cancellationToken, readLease).ConfigureAwait(false);
            if (statusResult.IsError.Value)
            {
                return Result<QueryEnvelope<DashboardPayload>>.Err(statusResult.Error);
            }

            var status = statusResult.Value;
            var resourceSnapshot = resources.Snapshot();
            var (sampleCount, sources) = await ReadSampleAsync(scope, cancellationToken, readLease).ConfigureAwait(false);
            var typedSampleCount = NonNegativeInt.From(PlainInt.From(Math.Max(0, sampleCount)));
            var pageResult = await new DashboardPageReader(projection, readLease).ReadAsync(
                scope, typedSampleCount, status, registry, resourceSnapshot, cancellationToken).ConfigureAwait(false);
            if (pageResult.IsError.Value)
            {
                return Result<QueryEnvelope<DashboardPayload>>.Err(pageResult.Error);
            }

            var sourceLineage = await ReadSourceLineageAsync(scope, cancellationToken, readLease).ConfigureAwait(false);
            var page = pageResult.Value;
            var warnings = new List<NonEmptyString>();
            if (scope.Page != AdminPageKey.Settings)
            {
                warnings.Add(NonEmptyString.From(PlainString.From("Date filters use discovered_at (first observation), not exact source publication time.")));
                warnings.Add(NonEmptyString.From(PlainString.From("Long projected text fields are bounded; source content hashes still cover the complete authoritative row.")));
                if (scope.Cohort != AnalyticsCohort.All)
                {
                    warnings.Add(NonEmptyString.From(PlainString.From($"Cohort '{scope.Cohort.ToWire()}' filters first-observed age.")));
                }
            }

            var currencies = sources.Select(source => Currency(source)).Distinct(StringComparer.Ordinal).ToArray();
            if (scope.Source is null && currencies.Length > 1)
            {
                warnings.Add(NonEmptyString.From(PlainString.From("Multiple source currencies are present. Financial values remain separated by source; no FX conversion or cross-currency total is computed.")));
            }

            var lag = status.Lag(now);
            if (lag > TimeSpan.FromMinutes(AnalyticsLimits.StaleProjectionMinutes))
            {
                warnings.Add(NonEmptyString.From(PlainString.From("The projection is stale; the last successful refresh exceeded the staleness threshold.")));
            }

            if (status.LastErrorCode is not null)
            {
                warnings.Add(NonEmptyString.From(PlainString.From($"Projection warning code: {status.LastErrorCode}.")));
            }

            warnings.AddRange(page.Warnings);
            var envelopeStatus = scope.Page.ToString() switch
            {
                "freelancers" => page.IsUnavailable.Value ? EnvelopeStatus.Unavailable : (page.IsPartial.Value ? EnvelopeStatus.Partial : EnvelopeStatus.Ok),
                "settings" => resourceSnapshot.HardMemoryPressure.Value || resourceSnapshot.CriticalDiskPressure.Value ? EnvelopeStatus.Degraded : EnvelopeStatus.Ok,
                "telemetry" => status.ProjectedProjects.Value > 0 || sampleCount > 0 ? EnvelopeStatus.Ok : EnvelopeStatus.Empty,
                _ when sampleCount == 0 => EnvelopeStatus.Empty,
                _ when lag > TimeSpan.FromMinutes(AnalyticsLimits.StaleProjectionMinutes) => EnvelopeStatus.Stale,
                _ when page.IsPartial.Value => EnvelopeStatus.Partial,
                _ => EnvelopeStatus.Ok,
            };
            var statusText = envelopeStatus.ToWire().Value;
            var currency = scope.Source is not null
                ? Currency(scope.SourceValue.Value)
                : currencies.Length == 1 ? currencies[0] : currencies.Length == 0 ? "n/a" : "mixed";
            var definition = page.Definition.Value
                + $" Scope: source={scope.SourceValue}; from={scope.FromUtc.Primitive.Value:O}; to={scope.ToUtc.Primitive.Value:O} exclusive; cohort={scope.Cohort.ToWire()}; sample={sampleCount}."
                + $" Minimum project sample={AnalyticsLimits.MinimumProjectSample}; minimum bid sample={AnalyticsLimits.MinimumBidSample}.";
            var envelope = new QueryEnvelope<DashboardPayload>(
                page.Payload,
                scope.SourceValue,
                NonEmptyString.From(PlainString.From(currency)),
                status.LastSuccessUtc ?? now,
                lag < TimeSpan.Zero ? TimeSpan.Zero : lag,
                typedSampleCount,
                scope.Cohort,
                NonEmptyString.From(PlainString.From(definition)),
                warnings.Distinct().ToArray(),
                envelopeStatus,
                sourceLineage);
            var finishedAtRaw = _timeProvider.GetUtcNow();
            await operationLog.WriteAsync(new AnalyticsOperationRecord(
                operationId.Value,
                NonEmptyString.From(PlainString.From("dashboard-query")),
                scope.Page,
                null,
                scope.SourceValue,
                scope.FromUtc,
                scope.ToUtc,
                scope.Cohort,
                NonNegativeLong.From(PlainLong.From(Math.Max(0, sampleCount))),
                NonNegativeLong.Zero,
                NonEmptyString.From(PlainString.From(statusText)),
                status.LastErrorCode,
                startedAt,
                UtcTimestamp.From(UtcInstant.From(finishedAtRaw)),
                NonNegativeLong.From(PlainLong.From(Math.Max(0L, (long)(finishedAtRaw - startedAtRaw).TotalMilliseconds)))),
                cancellationToken).ConfigureAwait(false);
            return Result<QueryEnvelope<DashboardPayload>>.Ok(envelope);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            if (operationId is { } opId)
            {
                var finishedAtRaw = _timeProvider.GetUtcNow();
                await operationLog.WriteAsync(new AnalyticsOperationRecord(
                    opId,
                    NonEmptyString.From(PlainString.From("dashboard-query")),
                    null,
                    null,
                    null,
                    null,
                    null,
                    AnalyticsCohort.All,
                    NonNegativeLong.Zero,
                    NonNegativeLong.Zero,
                    NonEmptyString.From(PlainString.From("error")),
                    FailureCode.From(PlainString.From("QUERY_FAILED")),
                    startedAt,
                    UtcTimestamp.From(UtcInstant.From(finishedAtRaw)),
                    NonNegativeLong.From(PlainLong.From(Math.Max(0L, (long)(finishedAtRaw - startedAtRaw).TotalMilliseconds)))),
                    CancellationToken.None).ConfigureAwait(false);
            }

            return Result<QueryEnvelope<DashboardPayload>>.Err(AnalyticsErrors.ProjectionUnavailable(
                NonEmptyString.From(PlainString.From("Dashboard query")),
                exception));
        }
    }

    private async Task<(int SampleCount, IReadOnlyList<string> Sources)> ReadSampleAsync(
        AnalyticsScope scope,
        CancellationToken cancellationToken,
        AnalyticsReadLease readLease)
    {
        if (scope.Page == AdminPageKey.Settings)
        {
            return (0, []);
        }

        if (scope.Page == AdminPageKey.Freelancers)
        {
            var bidPredicate = scope.ProjectPredicate(PS("p"));
            var bidResult = await projection.QueryRowsAsync(NES($"""
                SELECT b.source_id, CAST(COUNT(*) AS BIGINT) AS sample_count
                FROM projection_bids b
                JOIN projection_projects p ON p.source_id = b.source_id AND p.site_project_id = b.site_project_id
                WHERE {bidPredicate}
                GROUP BY b.source_id ORDER BY b.source_id;
                """), scope.Parameters(), PositiveInt.From(PlainInt.From(AnalyticsLimits.MaxDashboardSamples)), cancellationToken, readLease).ConfigureAwait(false);
            if (bidResult.IsError.Value)
            {
                throw new InvalidOperationException(bidResult.Error.Code.Value);
            }

            var bidCount = bidResult.Value.Sum(r => r.Int(K("sample_count")).Value);
            return (bidCount, bidResult.Value.Select(r => r.Text(K("source_id")).Value).ToArray());
        }

        var predicate = scope.ProjectPredicate(PS(scope.Page == AdminPageKey.Lifecycle ? "o" : "p"));
        var result = await projection.QueryRowsAsync(NES(scope.Page.ToString() switch
        {
            "lifecycle" => $"""
                SELECT o.source_id, CAST(COUNT(DISTINCT o.project_key) AS BIGINT) AS sample_count
                FROM analytics_observations o
                WHERE {predicate}
                GROUP BY o.source_id ORDER BY o.source_id;
                """,
            "telemetry" => $"""
                SELECT b.source_id, CAST(COUNT(*) AS BIGINT) AS sample_count
                FROM projection_backlog b
                WHERE {scope.BacklogPredicate(PS("b"))}
                GROUP BY b.source_id ORDER BY b.source_id;
                """,
            _ => $"""
                SELECT p.source_id, CAST(COUNT(*) AS BIGINT) AS sample_count
                FROM projection_projects p
                WHERE {predicate}
                GROUP BY p.source_id ORDER BY p.source_id;
                """,
        }), scope.Parameters(), PositiveInt.From(PlainInt.From(AnalyticsLimits.MaxDashboardSamples)), cancellationToken, readLease).ConfigureAwait(false);
        if (result.IsError.Value)
        {
            throw new InvalidOperationException(result.Error.Code.Value);
        }

        var rows = result.Value;
        var sampleCount = 0;
        foreach (var row in rows)
        {
            sampleCount = checked(sampleCount + row.Int(K("sample_count")).Value);
        }

        return (sampleCount, rows.Select(row => row.Text(K("source_id")).Value).ToArray());
    }

    private async Task<IReadOnlyList<SourceLineageSummary>> ReadSourceLineageAsync(
        AnalyticsScope scope,
        CancellationToken cancellationToken,
        AnalyticsReadLease readLease)
    {
        string sql = scope.Page == AdminPageKey.Settings
            ? """
                SELECT p.source_id,
                       COALESCE(p.budget_quality_status, 'valid') AS quality_status,
                       CAST(COUNT(*) AS BIGINT) AS row_count
                FROM projection_projects p
                GROUP BY p.source_id, quality_status
                ORDER BY p.source_id;
                """
            : $"""
                SELECT p.source_id,
                       COALESCE(p.budget_quality_status, 'valid') AS quality_status,
                       CAST(COUNT(*) AS BIGINT) AS row_count
                FROM projection_projects p
                WHERE {scope.ProjectPredicate(PS("p"))}
                GROUP BY p.source_id, quality_status
                ORDER BY p.source_id;
                """;
        IReadOnlyList<AnalyticsParameter> parameters = scope.Page == AdminPageKey.Settings ? [] : scope.Parameters();
        var result = await projection.QueryRowsAsync(NES(sql),
            parameters,
            PositiveInt.From(PlainInt.From(AnalyticsLimits.MaxDashboardSamples)),
            cancellationToken,
            readLease).ConfigureAwait(false);
        if (result.IsError.Value)
        {
            throw new InvalidOperationException(result.Error.Code.Value);
        }

        var countsBySource = new Dictionary<string, (long Valid, long InferredDrift, long Unrecoverable)>(StringComparer.Ordinal);
        foreach (var row in result.Value)
        {
            string sourceId = row.Text(K("source_id")).Value;
            var status = CanonicalLineageMapping.NormalizeQualityStatusCode(
                PlainString.From(row.NullableText(K("quality_status"))?.Value ?? string.Empty));
            long count = row.Long(K("row_count")).Value;
            countsBySource.TryGetValue(sourceId, out var current);
            if (status == CanonicalLineageMapping.InferredDrift)
            {
                countsBySource[sourceId] = (current.Valid, current.InferredDrift + count, current.Unrecoverable);
            }
            else if (status == CanonicalLineageMapping.Unrecoverable)
            {
                countsBySource[sourceId] = (current.Valid, current.InferredDrift, current.Unrecoverable + count);
            }
            else if (status == CanonicalLineageMapping.Valid)
            {
                countsBySource[sourceId] = (current.Valid + count, current.InferredDrift, current.Unrecoverable);
            }
        }

        IReadOnlyList<SourceId> activeSources = scope.Sources.Count > 0
            ? scope.Sources
            : registry.All.Select(descriptor => descriptor.Id)
                .OrderBy(id => id.ToString(), StringComparer.Ordinal)
                .ToArray();

        var summaries = new List<SourceLineageSummary>(activeSources.Count);
        foreach (SourceId sourceId in activeSources)
        {
            ISourceDescriptor descriptor = registry.Get(sourceId);
            countsBySource.TryGetValue(sourceId.ToString(), out var counts);
            summaries.Add(new SourceLineageSummary(
                sourceId,
                descriptor.Currency,
                NonNegativeLong.From(PlainLong.From(Math.Max(0L, counts.Valid))),
                NonNegativeLong.From(PlainLong.From(Math.Max(0L, counts.InferredDrift))),
                NonNegativeLong.From(PlainLong.From(Math.Max(0L, counts.Unrecoverable))),
                descriptor.MinSafePollIntervalSeconds,
                descriptor.MaxRequestsPerMinute));
        }

        return summaries;
    }

    private string Currency(string source) =>
        SourceId.TryFrom(PlainString.From(source), out var id) && registry.TryGet(id, out var descriptor).Value
            ? descriptor.CurrencySuffix.Value
            : "source currency";
}

using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Services;
using MostaqlK.Core;
using MostaqlK.Core.Sources;

namespace MostaqlK.Admin.Services;

public sealed class DashboardQueryService(
    IAnalyticsProjection projection,
    SourceRegistry registry,
    AnalyticsResourceProbe resources,
    AnalyticsOperationLog operationLog,
    TimeProvider? timeProvider = null) : IDashboardQueryService
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<Result<QueryEnvelope<DashboardPayload>>> QueryAsync(
        DashboardQuery query,
        CancellationToken cancellationToken = default)
    {
        var startedAt = _timeProvider.GetUtcNow();
        string? operationId = null;
        try
        {
            operationId = Guid.NewGuid().ToString("N");
            var now = _timeProvider.GetUtcNow();
            var scopeResult = AnalyticsQueryValidator.Validate(query, registry, now);
            if (scopeResult.IsError)
            {
                return Result<QueryEnvelope<DashboardPayload>>.Err(scopeResult.Error);
            }

            var scope = scopeResult.Value;
            var leaseResult = await projection.AcquireReadLeaseAsync(cancellationToken).ConfigureAwait(false);
            if (leaseResult.IsError)
            {
                return Result<QueryEnvelope<DashboardPayload>>.Err(leaseResult.Error);
            }

            using var readLease = leaseResult.Value;
            var statusResult = await projection.EnsureFreshAsync(TimeSpan.FromMinutes(5), cancellationToken, readLease).ConfigureAwait(false);
            if (statusResult.IsError)
            {
                return Result<QueryEnvelope<DashboardPayload>>.Err(statusResult.Error);
            }

            var status = statusResult.Value;
            var resourceSnapshot = resources.Snapshot();
            var (sampleCount, sources) = await ReadSampleAsync(scope, cancellationToken, readLease).ConfigureAwait(false);
            var pageResult = await new DashboardPageReader(projection, readLease).ReadAsync(
                scope, sampleCount, status, registry, resourceSnapshot, cancellationToken).ConfigureAwait(false);
            if (pageResult.IsError)
            {
                return Result<QueryEnvelope<DashboardPayload>>.Err(pageResult.Error);
            }

            var page = pageResult.Value;
            var warnings = new List<string>();
            if (scope.Page != "settings")
            {
                warnings.Add("Date filters use discovered_at (first observation), not exact source publication time.");
                warnings.Add("Long projected text fields are bounded; source content hashes still cover the complete authoritative row.");
                warnings.Add(scope.Cohort == "all"
                    ? "Cohort 'all' applies no age cutoff; publication-age fill and ghost cohorts are unavailable."
                    : $"Cohort '{scope.Cohort}' filters first-observed age only; it is not a publication-age maturity cohort.");
            }

            var currencies = sources.Select(source => Currency(source)).Distinct(StringComparer.Ordinal).ToArray();
            if (scope.Source is null && currencies.Length > 1)
            {
                warnings.Add("Multiple source currencies are present. Financial values remain separated by source; no FX conversion or cross-currency total is computed.");
            }

            var lag = status.Lag(now);
            if (lag > TimeSpan.FromMinutes(AnalyticsLimits.StaleProjectionMinutes))
            {
                warnings.Add("The projection is stale; the last successful refresh exceeded the staleness threshold.");
            }

            if (status.LastErrorCode is not null)
            {
                warnings.Add($"Projection warning code: {status.LastErrorCode}.");
            }

            warnings.AddRange(page.Warnings);
            var statusText = scope.Page switch
            {
                "freelancers" => "unavailable",
                "settings" => resourceSnapshot.HardMemoryPressure || resourceSnapshot.CriticalDiskPressure ? "degraded" : "ok",
                "telemetry" => status.ProjectedProjects > 0 || sampleCount > 0 ? "ok" : "empty",
                _ when sampleCount == 0 => "empty",
                _ when lag > TimeSpan.FromMinutes(AnalyticsLimits.StaleProjectionMinutes) => "stale",
                "overview" or "lifecycle" or "scoring" => "partial",
                _ => "ok",
            };
            var currency = scope.Source is not null
                ? Currency(scope.SourceValue)
                : currencies.Length == 1 ? currencies[0] : currencies.Length == 0 ? "n/a" : "mixed";
            var definition = page.Definition
                + $" Scope: source={scope.SourceValue}; from={scope.FromUtc:O}; to={scope.ToUtc:O} exclusive; cohort={scope.Cohort}; sample={sampleCount}."
                + $" Minimum project sample={AnalyticsLimits.MinimumProjectSample}; minimum bid sample={AnalyticsLimits.MinimumBidSample}.";
            var envelope = new QueryEnvelope<DashboardPayload>(
                page.Payload,
                scope.SourceValue,
                currency,
                status.LastSuccessUtc ?? now,
                lag < TimeSpan.Zero ? TimeSpan.Zero : lag,
                sampleCount,
                scope.Cohort,
                definition,
                warnings.Distinct(StringComparer.Ordinal).ToArray(),
                statusText);
            await operationLog.WriteAsync(new AnalyticsOperationRecord(
                operationId, "dashboard-query", scope.Page, null, scope.SourceValue,
                scope.FromUtc, scope.ToUtc, scope.Cohort, sampleCount, 0, statusText, status.LastErrorCode,
                startedAt, _timeProvider.GetUtcNow(), (long)(_timeProvider.GetUtcNow() - startedAt).TotalMilliseconds),
                cancellationToken).ConfigureAwait(false);
            return Result<QueryEnvelope<DashboardPayload>>.Ok(envelope);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            if (operationId is not null)
            {
                await operationLog.WriteAsync(new AnalyticsOperationRecord(
                    operationId, "dashboard-query", null, null, null, null, null, "all",
                    0, 0, "error", "query_failed", startedAt, _timeProvider.GetUtcNow(),
                    (long)(_timeProvider.GetUtcNow() - startedAt).TotalMilliseconds), CancellationToken.None).ConfigureAwait(false);
            }

            return Result<QueryEnvelope<DashboardPayload>>.Err(AnalyticsErrors.ProjectionUnavailable("Dashboard query", exception));
        }
    }

    private async Task<(int SampleCount, IReadOnlyList<string> Sources)> ReadSampleAsync(
        AnalyticsScope scope,
        CancellationToken cancellationToken,
        AnalyticsReadLease readLease)
    {
        if (scope.Page is "settings" or "freelancers")
        {
            return (0, []);
        }

        var predicate = scope.ProjectPredicate(scope.Page == "lifecycle" ? "o" : "p");
        var result = await projection.QueryRowsAsync(scope.Page switch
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
                WHERE {scope.BacklogPredicate("b")}
                GROUP BY b.source_id ORDER BY b.source_id;
                """,
            _ => $"""
                SELECT p.source_id, CAST(COUNT(*) AS BIGINT) AS sample_count
                FROM projection_projects p
                WHERE {predicate}
                GROUP BY p.source_id ORDER BY p.source_id;
                """,
        }, scope.Parameters(), AnalyticsLimits.MaxDashboardSamples, cancellationToken, readLease).ConfigureAwait(false);
        if (result.IsError)
        {
            throw new InvalidOperationException(result.Error.Code);
        }

        var rows = result.Value;
        var sampleCount = 0;
        foreach (var row in rows)
        {
            sampleCount = checked(sampleCount + row.Int("sample_count"));
        }

        return (sampleCount, rows.Select(row => row.Text("source_id")).ToArray());
    }

    private string Currency(string source) =>
        SourceId.TryFrom(source, out var id) && registry.TryGet(id, out var descriptor)
            ? descriptor.CurrencySuffix
            : "source currency";
}

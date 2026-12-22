using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MostaqlK.Admin.Configuration;
using MostaqlK.Core.Primitives;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Health;

/// <summary>
/// Surfaces a stuck enrichment backlog: 'pending'/'retryable' work items older than
/// <see cref="StaleAfter"/> mean the dispatcher is not draining them (the failure mode that
/// left every Mostaql project unenriched for days behind INGEST-SESSION-001/HTTP-003).
/// 'failed' items are terminal by design, but a systemic parse/store failure turns every
/// enrichment into one — so a 24h window where failures outnumber completions degrades too.
/// </summary>
public sealed class EnrichmentBacklogHealthCheck(AdminOptions options) : IHealthCheck
{
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan FailureWindow = TimeSpan.FromHours(24);

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(options.LiveDatabasePath))
        {
            return HealthCheckResult.Degraded("The Admin live store is missing; backlog state is unknown.");
        }

        try
        {
            using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = options.LiveDatabasePath,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
                DefaultTimeout = 1,
            }.ToString());
            await connection.OpenAsync(cancellationToken);

            var cutoff = DateTimeOffset.UtcNow - StaleAfter;
            var windowStart = DateTimeOffset.UtcNow - FailureWindow;
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT
                    SUM(CASE WHEN status IN ('pending', 'retryable') AND created_at_utc < @cutoff THEN 1 ELSE 0 END),
                    SUM(CASE WHEN status = 'failed' THEN 1 ELSE 0 END),
                    SUM(CASE WHEN status IN ('pending', 'retryable', 'processing') THEN 1 ELSE 0 END),
                    SUM(CASE WHEN status = 'failed' AND completed_at_utc >= @windowStart THEN 1 ELSE 0 END),
                    SUM(CASE WHEN status = 'completed' AND completed_at_utc >= @windowStart THEN 1 ELSE 0 END)
                FROM admin_work_items
                WHERE kind = 'enrichment';
                """;
            command.Parameters.AddWithValue("@cutoff", CanonicalTimestamp.FormatUtc(UtcInstant.From(cutoff)));
            command.Parameters.AddWithValue("@windowStart", CanonicalTimestamp.FormatUtc(UtcInstant.From(windowStart)));

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return HealthCheckResult.Degraded("The enrichment work-item table is unreadable.");
            }

            var stale = await reader.IsDBNullAsync(0, cancellationToken) ? 0 : await reader.GetFieldValueAsync<long>(0, cancellationToken);
            var failed = await reader.IsDBNullAsync(1, cancellationToken) ? 0 : await reader.GetFieldValueAsync<long>(1, cancellationToken);
            var open = await reader.IsDBNullAsync(2, cancellationToken) ? 0 : await reader.GetFieldValueAsync<long>(2, cancellationToken);
            var failed24h = await reader.IsDBNullAsync(3, cancellationToken) ? 0 : await reader.GetFieldValueAsync<long>(3, cancellationToken);
            var completed24h = await reader.IsDBNullAsync(4, cancellationToken) ? 0 : await reader.GetFieldValueAsync<long>(4, cancellationToken);

            // Systemic failure signature: in 24h more enrichments failed than completed and
            // the absolute count is non-trivial — one broken parser produces exactly this.
            var failureStorm = failed24h > 10 && failed24h > completed24h;

            var description = $"enrichment backlog: {open} open, {stale} stale (>{StaleAfter.TotalMinutes:0}m), {failed} failed ({failed24h} in 24h vs {completed24h} completed).";
            return stale > 0 || failureStorm
                ? HealthCheckResult.Degraded(description)
                : HealthCheckResult.Healthy(description);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return HealthCheckResult.Degraded($"Enrichment backlog probe failed: {ex.GetType().Name}.");
        }
    }
}

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MostaqlK.Admin.Configuration;
using MostaqlK.Core.Primitives;

namespace MostaqlK.Admin.Health;

/// <summary>
/// Surfaces a stuck enrichment backlog: 'pending'/'retryable' work items older than
/// <see cref="StaleAfter"/> mean the dispatcher is not draining them (the failure mode that
/// left every Mostaql project unenriched for days behind INGEST-SESSION-001/HTTP-003).
/// 'failed' items are counted for visibility but do not degrade — a terminal failure on a
/// single project is expected occasionally; a growing stale queue is not.
/// </summary>
public sealed class EnrichmentBacklogHealthCheck(AdminOptions options) : IHealthCheck
{
    private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(30);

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
            using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT
                    SUM(CASE WHEN status IN ('pending', 'retryable') AND created_at_utc < @cutoff THEN 1 ELSE 0 END),
                    SUM(CASE WHEN status = 'failed' THEN 1 ELSE 0 END),
                    SUM(CASE WHEN status IN ('pending', 'retryable', 'processing') THEN 1 ELSE 0 END)
                FROM admin_work_items
                WHERE kind = 'enrichment';
                """;
            command.Parameters.AddWithValue("@cutoff", CanonicalTimestamp.FormatUtc(cutoff.UtcDateTime));

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return HealthCheckResult.Degraded("The enrichment work-item table is unreadable.");
            }

            var stale = await reader.IsDBNullAsync(0, cancellationToken).ConfigureAwait(false) ? 0 : reader.GetInt64(0);
            var failed = await reader.IsDBNullAsync(1, cancellationToken).ConfigureAwait(false) ? 0 : reader.GetInt64(1);
            var open = await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false) ? 0 : reader.GetInt64(2);

            var description = $"enrichment backlog: {open} open, {stale} stale (>{StaleAfter.TotalMinutes:0}m), {failed} failed.";
            return stale > 0
                ? HealthCheckResult.Degraded(description)
                : HealthCheckResult.Healthy(description);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return HealthCheckResult.Degraded($"Enrichment backlog probe failed: {ex.GetType().Name}.");
        }
    }
}

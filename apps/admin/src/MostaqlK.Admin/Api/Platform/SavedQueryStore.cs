using Microsoft.Data.Sqlite;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Read/write store for <c>api_saved_queries</c> — the deduped registry of consumer-pasted
/// saved-search queries. One row per (source, canonical query); cosmetic variants collapse
/// through <see cref="SavedQueryCanonicalizer.ComputeHash"/> before they ever reach this store.
/// </summary>
public sealed class SavedQueryStore(SqliteConnectionFactory connectionFactory)
{
    /// <summary>Persisted shape of one saved query (timestamps are canonical UTC text).</summary>
    public sealed record SavedQueryRow(
        string QueryId,
        string SourceId,
        string QueryText,
        string Status,
        int ProjectCount,
        int SubscriberCount,
        int ConsecutiveFailures);

    /// <summary>Looks up a query by its dedup hash within one source.</summary>
    public async Task<SavedQueryRow?> FindByHashAsync(
        SourceId source,
        string queryHash,
        CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT query_id, source_id, query_text, status, project_count, subscriber_count, consecutive_failures
            FROM api_saved_queries
            WHERE source_id = $sourceId AND query_hash = $hash;
            """;
        command.Parameters.AddWithValue("$sourceId", source.AsPlain().ToString());
        command.Parameters.AddWithValue("$hash", queryHash);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadRow(reader)
            : null;
    }

    /// <summary>Fetches one query by its wire id (Crockford-encoded internal row id).</summary>
    public async Task<SavedQueryRow?> FindByIdAsync(
        string queryId,
        CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT query_id, source_id, query_text, status, project_count, subscriber_count, consecutive_failures
            FROM api_saved_queries
            WHERE query_id = $queryId;
            """;
        command.Parameters.AddWithValue("$queryId", queryId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
            ? ReadRow(reader)
            : null;
    }

    /// <summary>
    /// Inserts or refreshes the dedup row for a canonical query and returns its wire id.
    /// <paramref name="validated"/> records the outcome of the live ping: success stores
    /// <c>active</c> with the observed project count; failure stores <c>disabled</c> and bumps
    /// the failure counter so the scheduler can quarantine a permanently broken query.
    /// </summary>
    public async Task<string> UpsertAsync(
        SavedQueryInput query,
        PlainBool validated,
        NonNegativeInt projectCount,
        CancellationToken cancellationToken = default)
    {
        var now = CanonicalTimestamp.NowUtcIso();
        var queryId = await NextQueryIdAsync(cancellationToken).ConfigureAwait(false);
        var status = validated.Value ? "active" : "disabled";
        var failures = validated.Value ? 0 : 1;

        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO api_saved_queries (
                query_id, source_id, query_text, query_hash, status,
                project_count, subscriber_count, last_validated_at_utc,
                consecutive_failures, created_at_utc, updated_at_utc)
            VALUES ($queryId, $sourceId, $queryText, $hash, $status,
                $projectCount, 0, $now, $failures, $now, $now)
            ON CONFLICT(source_id, query_hash) DO UPDATE SET
                query_text = excluded.query_text,
                status = excluded.status,
                project_count = excluded.project_count,
                last_validated_at_utc = excluded.last_validated_at_utc,
                consecutive_failures = CASE
                    WHEN excluded.status = 'active' THEN 0
                    ELSE api_saved_queries.consecutive_failures + 1
                END,
                updated_at_utc = excluded.updated_at_utc
            RETURNING query_id;
            """;
        command.Parameters.AddWithValue("$queryId", queryId);
        command.Parameters.AddWithValue("$sourceId", query.Source.AsPlain().ToString());
        command.Parameters.AddWithValue("$queryText", query.CanonicalQuery);
        command.Parameters.AddWithValue("$hash", query.QueryHash);
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$projectCount", projectCount.Value);
        command.Parameters.AddWithValue("$now", now);
        command.Parameters.AddWithValue("$failures", failures);

        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is string id ? id : queryId;
    }

    /// <summary>
    /// Applies a subscriber-count delta, clamped at zero, and returns the new count.
    /// Returns <see langword="null"/> when the query id is unknown.
    /// </summary>
    public async Task<int?> AdjustSubscribersAsync(
        string queryId,
        int delta,
        CancellationToken cancellationToken = default)
    {
        var now = CanonicalTimestamp.NowUtcIso();
        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE api_saved_queries
            SET subscriber_count = MAX(0, subscriber_count + $delta),
                updated_at_utc = $now
            WHERE query_id = $queryId
            RETURNING subscriber_count;
            """;
        command.Parameters.AddWithValue("$queryId", queryId);
        command.Parameters.AddWithValue("$delta", delta);
        command.Parameters.AddWithValue("$now", now);
        var result = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return result is long count ? (int)count : null;
    }

    /// <summary>Generates the next Crockford wire id for a query row.</summary>
    private async Task<string> NextQueryIdAsync(CancellationToken cancellationToken)
    {
        // Query ids share the Crockford wire space but live in their own table; a random
        // 60-bit payload keeps them unguessable and collision-free in practice, with the
        // PRIMARY KEY as the hard backstop.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var candidate = CrockfordBase32Id.Encode(Random.Shared.NextInt64(0, CrockfordBase32Id.MaxValue));
            if (await FindByIdAsync(candidate, cancellationToken).ConfigureAwait(false) is null)
            {
                return candidate;
            }
        }

        return CrockfordBase32Id.Encode(Random.Shared.NextInt64(0, CrockfordBase32Id.MaxValue));
    }

    private static SavedQueryRow ReadRow(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.GetInt32(4),
        reader.GetInt32(5),
        reader.GetInt32(6));
}

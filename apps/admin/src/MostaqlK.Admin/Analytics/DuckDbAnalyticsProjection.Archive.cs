using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using DuckDB.NET.Data;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Primitives;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using static MostaqlK.Admin.Analytics.TypedArgs;

namespace MostaqlK.Admin.Analytics;

internal sealed record ArchiveManifest(NonNegativeInt SchemaVersion, IReadOnlyList<ArchivePartition> Partitions);

internal sealed record ArchivePartition(
    NonEmptyString PartitionId,
    NonEmptyString FileName,
    UtcTimestamp FromUtc,
    UtcTimestamp ToUtc,
    NonNegativeLong RowCount,
    NonNegativeInt SourceCount,
    NonNegativeLong ProjectCount,
    Sha256Hex Sha256,
    UtcTimestamp CreatedAtUtc,
    PlainBool Verified)
{
    public NonNegativeLong HighWaterSnapshotId { get; init; }
    public PlainBool Authoritative { get; init; }
}

public sealed partial class DuckDbAnalyticsProjection
{
    private ArchiveManifest _archiveManifest = new(NonNegativeInt.From(PlainInt.From(2)), []);
    private string ManifestPath => Path.Combine(_options.ArchiveDirectory, "manifest.json");

    private const string ArchiveColumns = """
        event_id, source_id, site_project_id, project_key, observed_at, content_hash,
        discovered_at, enriched_at, project_status, proposal_count,
        budget_min, budget_max, budget_mid, budget_band, delivery_days,
        enrichment_status, owner_key, skill_count, asset_count,
        description_word_count, has_list_markers,
        budget_shape, budget_currency_iso, budget_billing_unit, budget_quality_status,
        title, url, client_name, description, owner_id, skills_text, assets_text,
        snapshot_id, authoritative
        """;

    private static readonly IReadOnlyDictionary<string, string> OptionalArchiveColumns =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["budget_shape"] = "VARCHAR",
            ["budget_currency_iso"] = "VARCHAR",
            ["budget_billing_unit"] = "VARCHAR",
            ["budget_quality_status"] = "VARCHAR",
        };

    private static readonly IReadOnlyDictionary<string, string> FullArchiveColumns =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["title"] = "VARCHAR",
            ["url"] = "VARCHAR",
            ["client_name"] = "VARCHAR",
            ["description"] = "VARCHAR",
            ["owner_id"] = "BIGINT",
            ["skills_text"] = "VARCHAR",
            ["assets_text"] = "VARCHAR",
            ["snapshot_id"] = "BIGINT",
            ["authoritative"] = "BOOLEAN",
        };

    private static readonly IReadOnlyDictionary<string, string> RequiredArchiveColumns =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["event_id"] = "VARCHAR",
            ["source_id"] = "VARCHAR",
            ["site_project_id"] = "BIGINT",
            ["project_key"] = "VARCHAR",
            ["observed_at"] = "TIMESTAMP",
            ["content_hash"] = "VARCHAR",
            ["discovered_at"] = "TIMESTAMP",
            ["enriched_at"] = "TIMESTAMP",
            ["project_status"] = "VARCHAR",
            ["proposal_count"] = "INTEGER",
            ["budget_min"] = "DECIMAL(18,2)",
            ["budget_max"] = "DECIMAL(18,2)",
            ["budget_mid"] = "DECIMAL(18,2)",
            ["budget_band"] = "VARCHAR",
            ["delivery_days"] = "INTEGER",
            ["enrichment_status"] = "VARCHAR",
            ["owner_key"] = "VARCHAR",
            ["skill_count"] = "BIGINT",
            ["asset_count"] = "BIGINT",
            ["description_word_count"] = "INTEGER",
            ["has_list_markers"] = "BOOLEAN",
        };

    private static readonly IReadOnlyDictionary<string, string> AllArchiveColumnTypes =
        RequiredArchiveColumns
            .Concat(OptionalArchiveColumns)
            .Concat(FullArchiveColumns)
            .ToDictionary(
                item => item.Key,
                item => item.Value,
                StringComparer.Ordinal);

    public async Task<Result<PlainBool>> ArchiveAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var startedAt = _timeProvider.GetUtcNow();
        long archivedRows = 0;
        try
        {
            ThrowIfDisposed();
            await EnsureInitializedLocked().ConfigureAwait(false);
            if (_archiveErrorCode is not null)
            {
                return Result<PlainBool>.Err(new DomainError(
                    NonEmptyString.From(PlainString.From("analytics.archive_manifest_invalid")),
                    NonEmptyString.From(PlainString.From("Archive manifest could not be verified.")),
                    NonEmptyString.From(PlainString.From("Archiving is blocked until the archive manifest is repaired. No source rows were deleted."))));
            }

            var resources = _resources.Snapshot();
            if (resources.CriticalDiskPressure.Value)
            {
                return Result<PlainBool>.Err(AnalyticsErrors.DiskPressure());
            }

            await RecoverArchivedRangesLocked(cancellationToken).ConfigureAwait(false);
            var cutoff = startedAt.AddDays(-AnalyticsLimits.ArchiveRetentionDays);
            var months = new List<(string MonthKey, long HighWaterSnapshotId)>();
            using (var sqlite = _sqliteFactory.CreateConnection())
            {
                using var command = sqlite.CreateCommand();
                command.CommandText = """
                    SELECT strftime('%Y-%m', observed_at_utc) AS month_key,
                           CAST(MAX(snapshot_id) AS BIGINT) AS high_water_snapshot_id
                    FROM project_snapshots
                    WHERE observed_at_utc < $cutoff
                    GROUP BY month_key
                    ORDER BY month_key
                    LIMIT $partition_limit;
                    """;
                command.Parameters.AddWithValue("$cutoff", CanonicalTimestamp.FormatUtc(UtcInstant.From(cutoff)));
                command.Parameters.AddWithValue("$partition_limit", AnalyticsLimits.ArchivePartitionsPerRun);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    months.Add((reader.GetString(0), reader.GetInt64(1)));
                }
            }

            foreach (var (monthKey, highWaterSnapshotId) in months)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!DateTime.TryParseExact(monthKey + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal, out var monthStart))
                {
                    continue;
                }

                var from = DateTime.SpecifyKind(monthStart, DateTimeKind.Utc);
                var to = from.AddMonths(1);
                var partitionId = "observations_" + from.ToString("yyyy_MM", CultureInfo.InvariantCulture);
                var existing = _archiveManifest.Partitions.FirstOrDefault(partition => string.Equals(partition.PartitionId.Value, partitionId, StringComparison.Ordinal));
                archivedRows += await ArchiveMonthLocked(
                    partitionId, from, to, existing, highWaterSnapshotId, startedAt, cancellationToken).ConfigureAwait(false);
            }

            await _archiveCatalog.SyncAsync(_archiveManifest.Partitions, cancellationToken).ConfigureAwait(false);
            var finishedAt = _timeProvider.GetUtcNow();
            await _operationLog.WriteAsync(new AnalyticsOperationRecord(
                OperationId.From(PlainString.From(Guid.NewGuid().ToString("N"))),
                NonEmptyString.From(PlainString.From("parquet-archive")),
                null,
                ExportFormat.Parquet,
                null,
                null,
                null,
                AnalyticsCohort.All,
                NonNegativeLong.From(PlainLong.From(Math.Max(0L, archivedRows))),
                NonNegativeLong.Zero,
                NonEmptyString.From(PlainString.From("ok")),
                null,
                UtcTimestamp.From(UtcInstant.From(startedAt)),
                UtcTimestamp.From(UtcInstant.From(finishedAt)),
                NonNegativeLong.From(PlainLong.From(Math.Max(0L, (long)(finishedAt - startedAt).TotalMilliseconds)))), cancellationToken).ConfigureAwait(false);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            var finishedAt = _timeProvider.GetUtcNow();
            await _operationLog.WriteAsync(new AnalyticsOperationRecord(
                OperationId.From(PlainString.From(Guid.NewGuid().ToString("N"))),
                NonEmptyString.From(PlainString.From("parquet-archive")),
                null,
                ExportFormat.Parquet,
                null,
                null,
                null,
                AnalyticsCohort.All,
                NonNegativeLong.From(PlainLong.From(Math.Max(0L, archivedRows))),
                NonNegativeLong.Zero,
                NonEmptyString.From(PlainString.From("error")),
                FailureCode.From(PlainString.From("ARCHIVE_FAILED")),
                UtcTimestamp.From(UtcInstant.From(startedAt)),
                UtcTimestamp.From(UtcInstant.From(finishedAt)),
                NonNegativeLong.From(PlainLong.From(Math.Max(0L, (long)(finishedAt - startedAt).TotalMilliseconds)))), CancellationToken.None).ConfigureAwait(false);
            return Result<PlainBool>.Err(AnalyticsErrors.ArchiveFailed(
                NonEmptyString.From(PlainString.From("Parquet archive")), exception));
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<long> ArchiveMonthLocked(
        string partitionId,
        DateTime from,
        DateTime to,
        ArchivePartition? existing,
        long highWaterSnapshotId,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        await ExecuteNonQueryLocked("""
            DROP TABLE IF EXISTS incoming_archive;
            CREATE TEMP TABLE incoming_archive (
                event_id VARCHAR,
                source_id VARCHAR,
                site_project_id BIGINT,
                project_key VARCHAR,
                observed_at TIMESTAMP,
                content_hash VARCHAR,
                discovered_at TIMESTAMP,
                enriched_at TIMESTAMP,
                project_status VARCHAR,
                proposal_count INTEGER,
                budget_min DECIMAL(18,2),
                budget_max DECIMAL(18,2),
                budget_mid DECIMAL(18,2),
                budget_band VARCHAR,
                delivery_days INTEGER,
                enrichment_status VARCHAR,
                owner_key VARCHAR,
                skill_count BIGINT,
                asset_count BIGINT,
                description_word_count INTEGER,
                has_list_markers BOOLEAN,
                budget_shape VARCHAR,
                budget_currency_iso VARCHAR,
                budget_billing_unit VARCHAR,
                budget_quality_status VARCHAR,
                title VARCHAR,
                url VARCHAR,
                client_name VARCHAR,
                description VARCHAR,
                owner_id BIGINT,
                skills_text VARCHAR,
                assets_text VARCHAR,
                snapshot_id BIGINT,
                authoritative BOOLEAN
            );
            """).ConfigureAwait(false);

        using (var sqlite = _sqliteFactory.CreateConnection())
        {
            var lastSnapshotId = long.MinValue;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var command = sqlite.CreateCommand();
#pragma warning disable S2077 // SQL interpolation splices only generated placeholders, column lists, or constant identifiers; every value stays a bound parameter.
                command.CommandText = $"""
                    SELECT {SnapshotProjectionColumns},
                           p.budget_shape, p.budget_min, p.budget_max, p.budget_currency,
                           'snapshot:' || CAST(s.snapshot_id AS TEXT), s.observed_at_utc, s.content_hash,
                           s.snapshot_id,
                           s.budget_shape, s.budget_currency_iso, s.budget_billing_unit, s.budget_quality_status
                    FROM project_snapshots s
                    JOIN projects p ON p.project_id = s.project_id
                    {ReadStateJoin}
                    WHERE s.observed_at_utc >= $from AND s.observed_at_utc < $to
                      AND s.snapshot_id > $lastId
                    ORDER BY s.snapshot_id
                    LIMIT $batchSize;
                    """;
#pragma warning restore S2077
                command.Parameters.AddWithValue("$from", CanonicalTimestamp.FormatUtc(UtcInstant.From(new DateTimeOffset(from, TimeSpan.Zero))));
                command.Parameters.AddWithValue("$to", CanonicalTimestamp.FormatUtc(UtcInstant.From(new DateTimeOffset(to, TimeSpan.Zero))));
                command.Parameters.AddWithValue("$lastId", lastSnapshotId);
                command.Parameters.AddWithValue("$batchSize", AnalyticsLimits.ProjectionBatchSize);
                var facts = new List<ProjectionFact>(AnalyticsLimits.ProjectionBatchSize);
                await using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        facts.Add(ProjectionFactMapper.MapSnapshot(reader, _registry));
                    }
                }

                if (facts.Count == 0)
                {
                    break;
                }

                using (var appender = _connection!.CreateAppender("incoming_archive"))
                {
                    foreach (var fact in facts)
                    {
                        appender.AppendRow(fact, static (row, value) =>
                        {
                            row.AppendValue(value.EventId.Value)
                                .AppendValue(value.SourceId.Value)
                                .AppendValue(value.SiteProjectId.Primitive.Value)
                                .AppendValue(value.ProjectKey.Primitive.Value)
                                .AppendValue(value.ObservedAtUtc.Value.UtcDateTime)
                                .AppendValue(value.ContentHash.Value)
                                .AppendValue(value.DiscoveredAtUtc?.Value.UtcDateTime)
                                .AppendValue(value.EnrichedAtUtc?.Value.UtcDateTime)
                                .AppendValue(value.ProjectStatus?.Value)
                                .AppendValue(value.ProposalCount.Value)
                                .AppendValue(value.BudgetMin?.Value)
                                .AppendValue(value.BudgetMax?.Value)
                                .AppendValue(value.BudgetMid?.Value)
                                .AppendValue(value.BudgetBand?.Primitive.Value)
                                .AppendValue(value.DeliveryDays?.Value)
                                .AppendValue(value.EnrichmentStatus.Value)
                                .AppendValue(value.OwnerKey?.Primitive.Value)
                                .AppendValue(value.SkillCount.Value)
                                .AppendValue(value.AssetCount.Value)
                                .AppendValue(value.DescriptionWordCount?.Value)
                                .AppendValue(value.HasListMarkers.Value)
                                .AppendValue(value.BudgetShape.Value)
                                .AppendValue(value.BudgetCurrencyIso?.Value)
                                .AppendValue(value.BudgetBillingUnit.Value)
                                .AppendValue(value.BudgetQualityStatus.Value)
                                .AppendValue(value.Title.Value)
                                .AppendValue(value.Url.Value)
                                .AppendValue(value.ClientName?.Value)
                                .AppendValue(value.Description?.Value)
                                .AppendValue(value.OwnerId?.Primitive.Value)
                                .AppendValue(value.SkillsText.Value)
                                .AppendValue(value.AssetsText.Value)
                                .AppendValue(value.SourceEventId.Value)
                                .AppendValue(true);
                        });
                    }
                }

                lastSnapshotId = facts[^1].SourceEventId.Value;
                if (facts.Count < AnalyticsLimits.ProjectionBatchSize)
                {
                    break;
                }
            }
        }

        if (existing is not null)
        {
            var existingPath = Path.Combine(_options.ArchiveDirectory, existing.FileName.Value);
            await ExecuteNonQueryLocked("""
                DELETE FROM incoming_archive i
                WHERE EXISTS (
                    SELECT 1 FROM read_parquet($path) p
                    WHERE p.source_id = i.source_id AND p.site_project_id = i.site_project_id
                      AND p.observed_at = i.observed_at AND p.content_hash = i.content_hash
                );
                """, [new(NonEmptyString.From(PlainString.From("$path")), existingPath)]).ConfigureAwait(false);
        }

        await ExecuteNonQueryLocked("""
            DELETE FROM incoming_archive
            WHERE snapshot_id IN (
                SELECT snapshot_id FROM (
                    SELECT snapshot_id,
                           ROW_NUMBER() OVER (
                               PARTITION BY source_id, site_project_id, observed_at, content_hash
                               ORDER BY snapshot_id
                           ) AS row_number
                    FROM incoming_archive
                ) ranked
                WHERE ranked.row_number > 1
            );
            """).ConfigureAwait(false);

        var newRows = await QueryRowsAsyncLocked(
            "SELECT CAST(COUNT(*) AS BIGINT) AS row_count, CAST(COALESCE(MAX(snapshot_id), 0) AS BIGINT) AS high_water FROM incoming_archive;",
            [], 1).ConfigureAwait(false);
        var addedRows = newRows[0].Long(K("row_count"));
        if (existing is null && addedRows.Value == 0)
        {
            return 0;
        }

        if (existing is not null && addedRows.Value == 0)
        {
            await RecoverPartitionLocked(existing, cancellationToken).ConfigureAwait(false);
            await PruneArchivedSnapshotsAsync(existing, from, to, cancellationToken).ConfigureAwait(false);
            return 0;
        }

        var expectedRows = (existing?.RowCount.Value ?? 0L) + addedRows.Value;
        var finalFileName = existing is null
            ? partitionId + ".parquet"
            : partitionId + "." + Guid.NewGuid().ToString("N")[..16] + ".parquet";
        var finalPath = Path.Combine(_options.ArchiveDirectory, finalFileName);
        var tempPath = Path.Combine(_options.ArchiveDirectory, "." + finalFileName + "." + Guid.NewGuid().ToString("N") + ".tmp");
        string checksum;
        try
        {
            using (var command = _connection!.CreateCommand())
            {
                var sourceSql = $"SELECT {ArchiveColumns} FROM incoming_archive";
                if (existing is not null)
                {
                    var existingPath = Path.Combine(_options.ArchiveDirectory, existing.FileName.Value);
                    var existingSchema = await ReadParquetSchemaAsync(existingPath).ConfigureAwait(false);
                    var existingColumns = ArchiveColumns.Split(',').Select(column => column.Trim())
                        .Select(column => existingSchema.Contains(column)
                            ? column
                            : $"CAST(NULL AS {AllArchiveColumnTypes[column]}) AS {column}");
                    sourceSql = $"""
                        SELECT {string.Join(", ", existingColumns)} FROM read_parquet($existingPath)
                        UNION ALL
                        SELECT {ArchiveColumns} FROM incoming_archive
                        """;
                }
#pragma warning disable S2077 // SQL interpolation splices only generated placeholders, column lists, or constant identifiers; every value stays a bound parameter.
                command.CommandText = $"""
                    COPY ({sourceSql}) TO $destination
                    (FORMAT PARQUET, COMPRESSION ZSTD, ROW_GROUP_SIZE 10000)
                    """;
#pragma warning restore S2077
                if (existing is not null)
                {
                    command.Parameters.Add(new DuckDBParameter("existingPath", Path.Combine(_options.ArchiveDirectory, existing.FileName.Value)));
                }

                command.Parameters.Add(new DuckDBParameter("destination", tempPath));
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await VerifyParquetPartitionAsync(tempPath, expectedRows, cancellationToken, requireFullFacts: true).ConfigureAwait(false);
            checksum = await HashFileAsync(tempPath, cancellationToken).ConfigureAwait(false);
            if (File.Exists(finalPath))
            {
                var existingChecksum = await HashFileAsync(finalPath, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(existingChecksum, checksum, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("The destination Parquet partition already exists with different content.");
                }

                TryDelete(tempPath);
            }
            else
            {
                File.Move(tempPath, finalPath);
            }
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }

        var counts = await QueryRowsAsyncLocked("""
            SELECT CAST(COUNT(DISTINCT source_id) AS BIGINT) AS source_count,
                   CAST(COUNT(DISTINCT project_key) AS BIGINT) AS project_count
            FROM read_parquet($path);
            """, [new(NonEmptyString.From(PlainString.From("$path")), finalPath)], 1).ConfigureAwait(false);
        var partition = new ArchivePartition(
            NonEmptyString.From(PlainString.From(partitionId)),
            NonEmptyString.From(PlainString.From(finalFileName)),
            UtcTimestamp.From(UtcInstant.From(new DateTimeOffset(from, TimeSpan.Zero))),
            UtcTimestamp.From(UtcInstant.From(new DateTimeOffset(to, TimeSpan.Zero))),
            NonNegativeLong.From(PlainLong.From(Math.Max(0L, expectedRows))),
            NonNegativeInt.From(PlainInt.From(Math.Max(0, counts[0].Int(K("source_count")).Value))),
            NonNegativeLong.From(PlainLong.From(Math.Max(0L, counts[0].Long(K("project_count")).Value))),
            Sha256Hex.From(PlainString.From(checksum)),
            UtcTimestamp.From(UtcInstant.From(startedAt)),
            PlainBool.True)
        {
            HighWaterSnapshotId = NonNegativeLong.From(PlainLong.From(Math.Max(existing?.HighWaterSnapshotId.Value ?? 0L, Math.Max(highWaterSnapshotId, newRows[0].Long(K("high_water")).Value)))),
            Authoritative = PlainBool.True,
        };
        _archiveManifest = _archiveManifest with
        {
            SchemaVersion = NonNegativeInt.From(PlainInt.From(2)),
            Partitions = _archiveManifest.Partitions.Where(value => !string.Equals(value.PartitionId.Value, partitionId, StringComparison.Ordinal)).Append(partition)
                .OrderBy(value => value.PartitionId.Value, StringComparer.Ordinal).ToArray(),
        };
        await WriteManifestAtomicAsync(cancellationToken).ConfigureAwait(false);
        await _archiveCatalog.SyncAsync(_archiveManifest.Partitions, cancellationToken).ConfigureAwait(false);
        await RecoverPartitionLocked(partition, cancellationToken).ConfigureAwait(false);
        await SyncArchiveStateLocked(cancellationToken).ConfigureAwait(false);
        await PruneArchivedSnapshotsAsync(partition, from, to, cancellationToken).ConfigureAwait(false);

        if (existing is not null && !string.Equals(existing.FileName.Value, finalFileName, StringComparison.Ordinal))
        {
            TryDelete(Path.Combine(_options.ArchiveDirectory, existing.FileName.Value));
        }

        return addedRows.Value;
    }

    private async Task PruneArchivedSnapshotsAsync(
        ArchivePartition partition,
        DateTime from,
        DateTime to,
        CancellationToken cancellationToken)
    {
        if (!partition.Authoritative.Value)
        {
            return;
        }

        var path = Path.Combine(_options.ArchiveDirectory, partition.FileName.Value);
        var lastSnapshotId = long.MinValue;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidates = new List<ArchivedSnapshotCandidate>(AnalyticsLimits.ProjectionBatchSize);
            using (var sqlite = _sqliteFactory.CreateConnection())
            {
                using var command = sqlite.CreateCommand();
                command.CommandText = """
                    SELECT snapshot_id, source_id, site_project_id, observed_at_utc, content_hash
                    FROM project_snapshots
                    WHERE observed_at_utc >= $from AND observed_at_utc < $to
                      AND snapshot_id > $lastId
                    ORDER BY snapshot_id
                    LIMIT $batchSize;
                    """;
                command.Parameters.AddWithValue("$from", CanonicalTimestamp.FormatUtc(UtcInstant.From(new DateTimeOffset(from, TimeSpan.Zero))));
                command.Parameters.AddWithValue("$to", CanonicalTimestamp.FormatUtc(UtcInstant.From(new DateTimeOffset(to, TimeSpan.Zero))));
                command.Parameters.AddWithValue("$lastId", lastSnapshotId);
                command.Parameters.AddWithValue("$batchSize", AnalyticsLimits.ProjectionBatchSize);
                await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    candidates.Add(new ArchivedSnapshotCandidate(
                        reader.GetInt64(0),
                        reader.GetString(1),
                        reader.GetInt64(2),
                        ProjectionFactMapper.ParseUtc(PlainString.From(reader.GetString(3)))?.Value.UtcDateTime
                            ?? throw new InvalidDataException("A snapshot has an invalid observed_at_utc value."),
                        reader.GetString(4)));
                }
            }

            if (candidates.Count == 0)
            {
                break;
            }

            await ExecuteNonQueryLocked("""
                DROP TABLE IF EXISTS prune_candidates;
                CREATE TEMP TABLE prune_candidates (
                    snapshot_id BIGINT,
                    source_id VARCHAR,
                    site_project_id BIGINT,
                    observed_at TIMESTAMP,
                    content_hash VARCHAR
                );
                """).ConfigureAwait(false);
            using (var appender = _connection!.CreateAppender("prune_candidates"))
            {
                foreach (var candidate in candidates)
                {
                    appender.AppendRow(candidate, static (row, value) =>
                    {
                        row.AppendValue(value.SnapshotId)
                            .AppendValue(value.SourceId)
                            .AppendValue(value.SiteProjectId)
                            .AppendValue(value.ObservedAtUtc)
                            .AppendValue(value.ContentHash);
                    });
                }
            }

            var archived = await QueryRowsAsyncLocked("""
                SELECT CAST(c.snapshot_id AS BIGINT) AS snapshot_id
                FROM prune_candidates c
                WHERE EXISTS (
                    SELECT 1 FROM read_parquet($path) p
                    WHERE p.source_id = c.source_id AND p.site_project_id = c.site_project_id
                      AND p.observed_at = c.observed_at AND p.content_hash = c.content_hash
                )
                ORDER BY c.snapshot_id;
                """, [new(NonEmptyString.From(PlainString.From("$path")), path)], AnalyticsLimits.ProjectionBatchSize).ConfigureAwait(false);
            if (archived.Count > 0)
            {
                using var sqlite = _sqliteFactory.CreateConnection();
                using var transaction = (SqliteTransaction)await sqlite.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                using var delete = sqlite.CreateCommand();
                delete.Transaction = transaction;
                var parameters = new List<string>(archived.Count);
                for (var index = 0; index < archived.Count; index++)
                {
                    var name = "$snapshot" + index;
                    parameters.Add(name);
                    delete.Parameters.AddWithValue(name, archived[index].Long(K("snapshot_id")).Value);
                }

#pragma warning disable S2077 // SQL interpolation splices only generated placeholders, column lists, or constant identifiers; every value stays a bound parameter.
                delete.CommandText = $"DELETE FROM project_snapshots WHERE snapshot_id IN ({string.Join(',', parameters)});";
#pragma warning restore S2077
                await delete.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            lastSnapshotId = candidates[^1].SnapshotId;
            if (candidates.Count < AnalyticsLimits.ProjectionBatchSize)
            {
                break;
            }
        }
    }

    private void ReloadArchiveManifestLocked()
    {
        _archiveErrorCode = null;
        if (!File.Exists(ManifestPath))
        {
            _archiveManifest = new ArchiveManifest(NonNegativeInt.From(PlainInt.From(2)), []);
            _archivePartitions = 0;
            return;
        }

        try
        {
            var manifest = JsonSerializer.Deserialize<ArchiveManifest>(File.ReadAllText(ManifestPath));
            if (manifest is null || manifest.Partitions is null || manifest.SchemaVersion.Value is not (1 or 2))
            {
                throw new InvalidDataException("Archive manifest schema is unsupported.");
            }

            var partitionIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var partition in manifest.Partitions)
            {
                if (partition is null
                    || partition.PartitionId == default
                    || partition.PartitionId.Value.Length > 128
                    || !partition.PartitionId.Value.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-')
                    || !IsSafeArchiveFileName(partition)
                    || partition.FromUtc.Primitive.Value >= partition.ToUtc.Primitive.Value
                    || partition.Sha256 == default
                    || !partition.Verified.Value
                    || !partitionIds.Add(partition.PartitionId.Value))
                {
                    throw new InvalidDataException("Archive partition metadata is invalid.");
                }

                var path = Path.Combine(_options.ArchiveDirectory, partition.FileName.Value);
                if (!File.Exists(path))
                {
                    throw new FileNotFoundException("A manifested Parquet partition is missing.", path);
                }
            }

            _archiveManifest = manifest with { SchemaVersion = NonNegativeInt.From(PlainInt.From(2)) };
            _archivePartitions = manifest.Partitions.Count;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException or NullReferenceException)
        {
            _archiveManifest = new ArchiveManifest(NonNegativeInt.From(PlainInt.From(2)), []);
            _archivePartitions = 0;
            _archiveErrorCode = "archive_manifest_invalid";
        }
    }

    private async Task RecoverArchivedRangesLocked(CancellationToken cancellationToken = default)
    {
        if (!await VerifyArchiveManifestLockedAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidDataException("The archive manifest failed verification. No live projection rows were deleted.");
        }

        await SyncArchiveStateLocked(cancellationToken).ConfigureAwait(false);
        await _archiveCatalog.SyncAsync(_archiveManifest.Partitions, cancellationToken).ConfigureAwait(false);
    }

    private async Task RecoverPartitionLocked(ArchivePartition partition, CancellationToken cancellationToken)
    {
        var path = Path.Combine(_options.ArchiveDirectory, partition.FileName.Value);
        await VerifyParquetPartitionAsync(path, partition.RowCount.Value, cancellationToken, partition.Authoritative.Value).ConfigureAwait(false);
        var checksum = await HashFileAsync(path, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(checksum, partition.Sha256.ToString(), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("A manifested Parquet partition failed checksum verification.");
        }
    }

    private async Task<bool> VerifyArchiveManifestLockedAsync(CancellationToken cancellationToken)
    {
        if (_archiveErrorCode is not null)
        {
            return false;
        }

        try
        {
            foreach (var partition in _archiveManifest.Partitions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = Path.Combine(_options.ArchiveDirectory, partition.FileName.Value);
                var checksum = await HashFileAsync(path, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(checksum, partition.Sha256.ToString(), StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException($"Archive partition '{partition.PartitionId}' failed checksum verification.");
                }

                await VerifyParquetPartitionAsync(path, partition.RowCount.Value, cancellationToken, partition.Authoritative.Value).ConfigureAwait(false);
            }

            return true;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DuckDBException or InvalidDataException)
        {
            _archiveManifest = new ArchiveManifest(NonNegativeInt.From(PlainInt.From(2)), []);
            _archivePartitions = 0;
            _archiveErrorCode = "archive_manifest_invalid";
            return false;
        }
    }

    private async Task<HashSet<string>> ReadParquetSchemaAsync(string path)
    {
        var described = await QueryRowsAsyncLocked(
            "DESCRIBE SELECT * FROM read_parquet($path);",
            [new(NonEmptyString.From(PlainString.From("$path")), path)],
            64).ConfigureAwait(false);
        return described.Select(column => column.Text(K("column_name")).Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private async Task VerifyParquetPartitionAsync(
        string path,
        long expectedRowCount,
        CancellationToken cancellationToken,
        bool requireFullFacts = false)
    {
        var described = await QueryRowsAsyncLocked(
            "DESCRIBE SELECT * FROM read_parquet($path);",
            [new(NonEmptyString.From(PlainString.From("$path")), path)],
            64).ConfigureAwait(false);
        var schema = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var column in described)
        {
            schema[column.Text(K("column_name")).Value] = column.Text(K("column_type")).Value;
        }

        foreach (var (name, expectedType) in RequiredArchiveColumns)
        {
            if (!schema.TryGetValue(name, out var actualType) || !ArchiveTypeMatches(expectedType, actualType))
            {
                throw new InvalidDataException($"Archive partition '{Path.GetFileName(path)}' has an invalid '{name}' column.");
            }
        }

        if (requireFullFacts)
        {
            foreach (var (name, expectedType) in FullArchiveColumns)
            {
                if (!schema.TryGetValue(name, out var actualType) || !ArchiveTypeMatches(expectedType, actualType))
                {
                    throw new InvalidDataException($"Archive partition '{Path.GetFileName(path)}' has an invalid '{name}' column.");
                }
            }
        }

        using var command = _connection!.CreateCommand();
        command.CommandText = "SELECT CAST(COUNT(*) AS BIGINT) FROM read_parquet($path);";
        command.Parameters.Add(new DuckDBParameter("path", path));
        var rowCount = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
        if (rowCount != expectedRowCount)
        {
            throw new InvalidDataException($"Archive partition '{Path.GetFileName(path)}' failed row-count verification.");
        }
    }

    private static bool ArchiveTypeMatches(string expected, string actual) =>
        string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase);

    private async Task SyncArchiveStateLocked(CancellationToken cancellationToken)
    {
        await ExecuteNonQueryLocked("DELETE FROM projection_archive_ranges;").ConfigureAwait(false);
        await ExecuteNonQueryLocked("DELETE FROM projection_archived_keys;").ConfigureAwait(false);
        foreach (var partition in _archiveManifest.Partitions)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await ExecuteNonQueryLocked("""
                INSERT INTO projection_archive_ranges (partition_id, from_utc, to_utc, created_at_utc)
                VALUES ($id, $from, $to, $created) ON CONFLICT(partition_id) DO NOTHING;
                """,
            [
                new(NonEmptyString.From(PlainString.From("$id")), partition.PartitionId.Value),
                new(NonEmptyString.From(PlainString.From("$from")), partition.FromUtc.Primitive.Value.UtcDateTime),
                new(NonEmptyString.From(PlainString.From("$to")), partition.ToUtc.Primitive.Value.UtcDateTime),
                new(NonEmptyString.From(PlainString.From("$created")), partition.CreatedAtUtc.Primitive.Value.UtcDateTime),
            ]).ConfigureAwait(false);
            var path = Path.Combine(_options.ArchiveDirectory, partition.FileName.Value);
            await ExecuteNonQueryLocked("""
                INSERT INTO projection_archived_keys
                    (source_id, site_project_id, observed_at, content_hash)
                SELECT source_id, site_project_id, observed_at, content_hash
                FROM read_parquet($path)
                ON CONFLICT DO NOTHING;
                """, [new(NonEmptyString.From(PlainString.From("$path")), path)]).ConfigureAwait(false);
        }

        _archivePartitions = _archiveManifest.Partitions.Count;
        await RebuildObservationViewLocked().ConfigureAwait(false);
        await ExecuteNonQueryLocked("""
            UPDATE projection_meta SET
                projected_rows = (SELECT CAST(COUNT(*) AS BIGINT) FROM projection_projects),
                observation_rows = (SELECT CAST(COUNT(*) AS BIGINT) FROM analytics_observations)
            WHERE id = 1;
            """).ConfigureAwait(false);
    }

    private async Task RebuildObservationViewLocked()
    {
        var partitionPaths = _archiveManifest.Partitions
            .Select(partition => Path.Combine(_options.ArchiveDirectory, partition.FileName.Value))
            .ToArray();
        string archiveSql;
        if (partitionPaths.Length == 0)
        {
            archiveSql = string.Empty;
        }
        else
        {
            string[] observationColumns = ObservationColumns
                .Split(',')
                .Select(column => column.Trim())
                .Where(column => column.Length > 0)
                .ToArray();
            var partitionSelects = new List<string>(partitionPaths.Length);
            foreach (string path in partitionPaths)
            {
                HashSet<string> schema = await ReadParquetSchemaAsync(path).ConfigureAwait(false);
                IEnumerable<string> selectExpressions = observationColumns.Select(column =>
                    schema.Contains(column)
                        ? column
                        : $"CAST(NULL AS {AllArchiveColumnTypes[column]}) AS {column}");
                partitionSelects.Add($"SELECT {string.Join(", ", selectExpressions)} FROM read_parquet({QuoteSqlLiteral(path)})");
            }

            archiveSql = "\nUNION ALL\n" + string.Join("\nUNION ALL\n", partitionSelects);
        }
        await ExecuteNonQueryLocked($"""
            CREATE OR REPLACE VIEW analytics_observations AS
            SELECT {ObservationColumns}
            FROM projection_observations o
            WHERE NOT EXISTS (
                SELECT 1 FROM projection_archived_keys k
                WHERE o.source_id = k.source_id
                  AND o.site_project_id = k.site_project_id
                  AND o.observed_at = k.observed_at
                  AND o.content_hash = k.content_hash
            )
            {archiveSql};
            """).ConfigureAwait(false);
    }

    private async Task WriteManifestAtomicAsync(CancellationToken cancellationToken)
    {
        var tempPath = ManifestPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                64 * 1024, FileOptions.Asynchronous))
            {
                await JsonSerializer.SerializeAsync(stream, _archiveManifest, JsonSerializerOptions.Default, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, ManifestPath, overwrite: true);
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    private async Task<IReadOnlyList<AnalyticsRow>> QueryRowsAsyncLocked(
        string sql,
        IReadOnlyList<AnalyticsParameter> parameters,
        int maximumRows)
    {
        using var command = _connection!.CreateCommand();
        command.CommandText = sql;
        command.UseStreamingMode = true;
        AddParameters(command, parameters);
        using var reader = await command.ExecuteReaderAsync().ConfigureAwait(false);
        var rows = new List<AnalyticsRow>(maximumRows);
        while (rows.Count < maximumRows && await reader.ReadAsync().ConfigureAwait(false))
        {
            var values = new Dictionary<NonEmptyString, object?>(reader.FieldCount, EqualityComparer<NonEmptyString>.Default);
            for (var index = 0; index < reader.FieldCount; index++)
            {
                values[K(reader.GetName(index))] = await reader.IsDBNullAsync(index, CancellationToken.None).ConfigureAwait(false) ? null : reader.GetValue(index);
            }

            rows.Add(new AnalyticsRow(values));
        }

        return rows;
    }

    private static bool IsSafeArchiveFileName(ArchivePartition partition)
    {
        var simpleName = partition.PartitionId.Value + ".parquet";
        if (string.Equals(partition.FileName.Value, simpleName, StringComparison.Ordinal))
        {
            return true;
        }

        var prefix = partition.PartitionId.Value + ".";
        return partition.FileName.Value.StartsWith(prefix, StringComparison.Ordinal)
            && partition.FileName.Value.EndsWith(".parquet", StringComparison.Ordinal)
            && partition.FileName.Value.Length == prefix.Length + 16 + ".parquet".Length
            && partition.FileName.Value.AsSpan(prefix.Length, 16).ToArray().All(character =>
                character is >= '0' and <= '9' or >= 'a' and <= 'f');
    }

    private static async Task<string> HashFileAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var sha = SHA256.Create();
        var hash = await sha.ComputeHashAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    private static string QuoteSqlLiteral(string value) => "'" + value.Replace("'", "''") + "'";

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private sealed record ArchivedSnapshotCandidate(
        long SnapshotId,
        string SourceId,
        long SiteProjectId,
        DateTime ObservedAtUtc,
        string ContentHash);
}

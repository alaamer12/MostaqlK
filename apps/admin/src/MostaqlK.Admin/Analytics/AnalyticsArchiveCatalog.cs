using Microsoft.Data.Sqlite;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Brands;

namespace MostaqlK.Admin.Analytics;

internal interface IAnalyticsArchiveCatalog
{
    internal Task SyncAsync(IReadOnlyList<ArchivePartition> partitions, CancellationToken cancellationToken = default);
}

internal sealed class SqliteAnalyticsArchiveCatalog(SqliteConnectionFactory connectionFactory, FilePathBrand archiveDirectory) : IAnalyticsArchiveCatalog
{
    public async Task SyncAsync(IReadOnlyList<ArchivePartition> partitions, CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO archive_manifest
                (id, partition_name, file_path, row_count, byte_count, checksum, created_at,
                 schema_version, from_utc, to_utc, source_count, project_count,
                 high_water_snapshot_id, authoritative, verified_at_utc)
            VALUES
                ($id, $partition, $path, $rows, $bytes, $checksum, $created,
                 $schema, $from, $to, $sources, $projects, $highWater, $authoritative, $verified)
            ON CONFLICT(id) DO UPDATE SET
                partition_name = excluded.partition_name,
                file_path = excluded.file_path,
                row_count = excluded.row_count,
                byte_count = excluded.byte_count,
                checksum = excluded.checksum,
                created_at = excluded.created_at,
                schema_version = excluded.schema_version,
                from_utc = excluded.from_utc,
                to_utc = excluded.to_utc,
                source_count = excluded.source_count,
                project_count = excluded.project_count,
                high_water_snapshot_id = excluded.high_water_snapshot_id,
                authoritative = excluded.authoritative,
                verified_at_utc = excluded.verified_at_utc;
            """;
        foreach (var partition in partitions)
        {
            command.Parameters.Clear();
            var path = Path.GetFullPath(Path.Combine(archiveDirectory.Primitive.Value, partition.FileName.Value));
            command.Parameters.AddWithValue("$id", partition.PartitionId.Value);
            command.Parameters.AddWithValue("$partition", partition.PartitionId.Value);
            command.Parameters.AddWithValue("$path", partition.FileName.Value);
            command.Parameters.AddWithValue("$rows", partition.RowCount.Value);
            command.Parameters.AddWithValue("$bytes", File.Exists(path) ? new FileInfo(path).Length : 0);
            command.Parameters.AddWithValue("$checksum", partition.Sha256.ToString());
            command.Parameters.AddWithValue("$created", CanonicalTimestamp.FormatUtc(partition.CreatedAtUtc.Primitive));
            command.Parameters.AddWithValue("$schema", 2);
            command.Parameters.AddWithValue("$from", CanonicalTimestamp.FormatUtc(partition.FromUtc.Primitive));
            command.Parameters.AddWithValue("$to", CanonicalTimestamp.FormatUtc(partition.ToUtc.Primitive));
            command.Parameters.AddWithValue("$sources", partition.SourceCount.Value);
            command.Parameters.AddWithValue("$projects", partition.ProjectCount.Value);
            command.Parameters.AddWithValue("$highWater", partition.HighWaterSnapshotId.Value);
            command.Parameters.AddWithValue("$authoritative", partition.Authoritative.Value ? 1 : 0);
            command.Parameters.AddWithValue("$verified", CanonicalTimestamp.NowUtcIso());
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }
}

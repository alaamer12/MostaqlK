using Dapper;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <inheritdoc cref="IAssetRepository"/>
public sealed class AssetRepository : IAssetRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public AssetRepository(SqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result<PlainBool>.Err")]
    public Task<Result<PlainBool>> InsertAsync(Asset asset, CancellationToken cancellationToken = default) =>
        InsertAsync(asset, context: null, cancellationToken);

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> InsertAsync(Asset asset, DbWriteContext? context, CancellationToken cancellationToken = default)
    {
        try
        {
            using SqliteConnection? ownedConnection = context is null ? _connectionFactory.CreateConnection() : null;
            SqliteConnection connection = context?.Connection ?? ownedConnection!;
            using var command = connection.CreateCommand();
            command.Transaction = context?.Transaction;
            // Metadata only - the binary content itself is written to disk by the
            // Enrichment Service; only its path/metadata is ever persisted here.
            command.CommandText = """
                INSERT INTO assets
                    (project_id, file_name, url, raw_url, local_path, size_bytes, extension, requires_auth, size_text)
                VALUES
                    (@project_id, @file_name, @url, @raw_url, @local_path, @size_bytes, @extension, @requires_auth, @size_text);
                """;
            command.Parameters.AddWithValue("@project_id", asset.ProjectId.Primitive.Value);
            command.Parameters.AddWithValue("@file_name", asset.FileName.Value);
            command.Parameters.AddWithValue("@url", asset.Url is null ? DBNull.Value : asset.Url.Value.ToString());
            command.Parameters.AddWithValue("@raw_url", asset.RawUrl is null ? DBNull.Value : asset.RawUrl.Value.Value);
            command.Parameters.AddWithValue("@local_path", asset.LocalPath is null ? DBNull.Value : asset.LocalPath.Value.ToString());
            command.Parameters.AddWithValue("@size_bytes", asset.SizeBytes is null ? DBNull.Value : asset.SizeBytes.Value.Primitive.Value);
            command.Parameters.AddWithValue("@extension", asset.Extension is null ? DBNull.Value : asset.Extension.Value.ToString());
            command.Parameters.AddWithValue("@requires_auth", asset.RequiresAuth.Value ? 1 : 0);
            command.Parameters.AddWithValue("@size_text", asset.SizeText is null ? DBNull.Value : asset.SizeText.Value.Value);

            await command.ExecuteNonQueryAsync(cancellationToken);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(InsertAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<IReadOnlyList<Asset>>> GetByProjectIdAsync(InternalProjectId projectId, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            const string sql = """
                SELECT asset_id, project_id, file_name, url, raw_url, local_path, size_bytes,
                       extension, requires_auth, size_text
                FROM assets
                WHERE project_id = @project_id;
                """;

            var assets = new List<Asset>();
            var rows = await connection.QueryAsync<RowMaps.AssetRow>(
                new CommandDefinition(sql, new { project_id = projectId.Primitive.Value }, cancellationToken: cancellationToken));
            foreach (var row in rows)
            {
                assets.Add(row.ToAsset());
            }

            return Result<IReadOnlyList<Asset>>.Ok(assets);
        }
        catch (SqliteException ex)
        {
            return Result<IReadOnlyList<Asset>>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetByProjectIdAsync)), ex));
        }
    }
}

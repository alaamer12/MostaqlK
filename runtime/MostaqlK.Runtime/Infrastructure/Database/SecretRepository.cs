using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Security;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database;

/// <inheritdoc cref="ISecretRepository"/>
public sealed class SecretRepository : ISecretRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly ISecretProtector _secretProtector;

    public SecretRepository(SqliteConnectionFactory connectionFactory, ISecretProtector secretProtector)
    {
        _connectionFactory = connectionFactory;
        _secretProtector = secretProtector;
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<PlainString?>> GetAsync(SecretKey key, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT value FROM app_secrets WHERE key = @key;";
            command.Parameters.AddWithValue("@key", key.ToString());

            var stored = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            // A blob written by another Windows user (or a corrupted one) decrypts to null; that
            // is "no cookie configured", not an error the pipeline should react to.
            return Result<PlainString?>.Ok(_secretProtector.TryUnprotect(stored is null ? null : PlainString.From(stored)));
        }
        catch (SqliteException ex)
        {
            return Result<PlainString?>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> SetAsync(SecretKey key, NonEmptyString value, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO app_secrets (key, value, updated_at)
                VALUES (@key, @value, @updated_at)
                ON CONFLICT (key) DO UPDATE SET value = excluded.value, updated_at = excluded.updated_at;
                """;
            command.Parameters.AddWithValue("@key", key.ToString());
            command.Parameters.AddWithValue("@value", _secretProtector.Protect(value).Value);
            command.Parameters.AddWithValue("@updated_at", CanonicalTimestamp.NowUtcIso());

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(SetAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result<PlainBool>.Err")]
    public async Task<Result<PlainBool>> DeleteAsync(SecretKey key, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM app_secrets WHERE key = @key;";
            command.Parameters.AddWithValue("@key", key.ToString());

            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (SqliteException ex)
        {
            return Result<PlainBool>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(DeleteAsync)), ex));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "Query failure surfaced as Result.Err")]
    public async Task<Result<UtcTimestamp?>> GetUpdatedAtAsync(SecretKey key, CancellationToken cancellationToken = default)
    {
        try
        {
            using var connection = _connectionFactory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT updated_at FROM app_secrets WHERE key = @key;";
            command.Parameters.AddWithValue("@key", key.ToString());

            var stored = (string?)await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            return Result<UtcTimestamp?>.Ok(
                CanonicalTimestamp.TryParseUtc(stored, out DateTimeOffset parsed)
                    ? UtcTimestamp.From(UtcInstant.From(parsed))
                    : null);
        }
        catch (SqliteException ex)
        {
            return Result<UtcTimestamp?>.Err(DatabaseErrors.QueryFailed(PlainString.From(nameof(GetUpdatedAtAsync)), ex));
        }
    }
}

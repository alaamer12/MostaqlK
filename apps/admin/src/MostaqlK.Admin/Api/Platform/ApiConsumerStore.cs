using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Reads and writes the <c>api_consumers</c> / <c>api_consumer_scopes</c> registry on the admin
/// live database. Key material is never stored: only a domain-separated SHA-256 hash of the
/// plaintext key is persisted, and verification is constant-time.
/// </summary>
public sealed class ApiConsumerStore(SqliteConnectionFactory connectionFactory, TimeProvider? clock = null)
{
    private const int GeneratedSecretLength = 43; // 32 bytes base64url without padding.
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    /// <summary>Domain separator + consumer id salt every key hash (plan: salted SHA-256).</summary>
    private const string HashDomain = "MostaqlK.ApiConsumer.v1";

    /// <summary>Key plaintext format: <c>mk_&lt;consumerId&gt;_&lt;base64url-32B&gt;</c>.</summary>
    public const string KeyPrefix = "mk_";

    /// <summary>Generates a plaintext consumer key. Printed once at provisioning; never persisted.</summary>
    public static string GenerateKey(ApiConsumerId consumerId)
    {
        var secret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace('+', '-').Replace('/', '_').TrimEnd('=');
        return $"{KeyPrefix}{consumerId}_{secret}";
    }

    /// <summary>Computes the persisted hash for a plaintext key (domain + consumer salt).</summary>
    public static string HashKey(ApiConsumerId consumerId, string plaintextKey)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{HashDomain}|{consumerId}|{plaintextKey}"));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    /// <summary>
    /// Resolves a plaintext key to its consumer row + scopes, or <see langword="null"/> when the
    /// key is unknown/revoked. Compares stored vs candidate hash with
    /// <see cref="CryptographicOperations.FixedTimeEquals"/> over equal-length buffers.
    /// </summary>
    public async Task<ApiConsumerContext?> AuthenticateAsync(
        string plaintextKey,
        CancellationToken cancellationToken = default)
    {
        // Fast reject on shape before touching the database. Consumer IDs may contain '_',
        // and generated 32-byte base64url secrets are always 43 chars (which may also contain '_').
        if (!plaintextKey.StartsWith(KeyPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        ApiConsumerId consumerId;
        var separator = plaintextKey.IndexOf('_', KeyPrefix.Length);
        var fixedSecretSeparator = plaintextKey.Length - GeneratedSecretLength - 1;
        if (fixedSecretSeparator > KeyPrefix.Length
            && plaintextKey[fixedSecretSeparator] == '_'
            && ApiConsumerId.TryFrom(PlainString.From(plaintextKey[KeyPrefix.Length..fixedSecretSeparator]), out var generatedId))
        {
            consumerId = generatedId;
        }
        else if (separator > KeyPrefix.Length
            && ApiConsumerId.TryFrom(PlainString.From(plaintextKey[KeyPrefix.Length..separator]), out var legacyId))
        {
            consumerId = legacyId;
        }
        else
        {
            return null;
        }

        var candidateHash = HashKey(consumerId, plaintextKey);
        var candidateBytes = Convert.FromHexString(candidateHash);

        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT name, key_hash, secondary_key_hash, rate_limit_rpm, status
            FROM api_consumers
            WHERE consumer_id = $consumerId;
            """;
        command.Parameters.AddWithValue("$consumerId", consumerId.ToString());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        if (!string.Equals(reader.GetString(4), "active", StringComparison.Ordinal))
        {
            return null;
        }

        var matched = FixedTimeHexEquals(candidateBytes, reader.GetString(1))
            || (!await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false)
                && FixedTimeHexEquals(candidateBytes, reader.GetString(2)));
        if (!matched)
        {
            return null;
        }

        var scopes = new HashSet<string>(StringComparer.Ordinal);
        using (var scopeCommand = connection.CreateCommand())
        {
            scopeCommand.CommandText = "SELECT scope FROM api_consumer_scopes WHERE consumer_id = $consumerId;";
            scopeCommand.Parameters.AddWithValue("$consumerId", consumerId.ToString());
            await using var scopeReader = await scopeCommand.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await scopeReader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                scopes.Add(scopeReader.GetString(0));
            }
        }

        return new ApiConsumerContext(
            consumerId,
            NonEmptyString.From(PlainString.From(reader.GetString(0))),
            scopes,
            PositiveInt.From(PlainInt.From(reader.GetInt32(3))));
    }

    /// <summary>
    /// Provisions (or re-keys) a consumer. Returns the plaintext key <b>once</b> — only its hash
    /// is persisted. When <paramref name="plaintextKey"/> is supplied it is hashed and stored;
    /// otherwise a fresh key is generated.
    /// </summary>
    public async Task<ProvisionedConsumer> ProvisionAsync(
        ApiConsumerId consumerId,
        NonEmptyString name,
        IReadOnlySet<string> scopes,
        PositiveInt rateLimitPerMinute,
        string? plaintextKey,
        CancellationToken cancellationToken = default)
    {
        var key = plaintextKey ?? GenerateKey(consumerId);
        var hash = HashKey(consumerId, key);
        var now = CanonicalTimestampNow();

        using var connection = connectionFactory.CreateConnection();
        await using var transaction = (SqliteTransaction)await connection
            .BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        using (var upsert = connection.CreateCommand())
        {
            upsert.Transaction = transaction;
            upsert.CommandText = """
                INSERT INTO api_consumers
                    (consumer_id, name, key_hash, secondary_key_hash, rate_limit_rpm, status, created_at_utc, revoked_at_utc)
                VALUES
                    ($consumerId, $name, $keyHash, NULL, $rpm, 'active', $created, NULL)
                ON CONFLICT(consumer_id) DO UPDATE SET
                    name = excluded.name,
                    key_hash = excluded.key_hash,
                    secondary_key_hash = NULL,
                    rate_limit_rpm = excluded.rate_limit_rpm,
                    status = 'active',
                    revoked_at_utc = NULL;
                """;
            upsert.Parameters.AddWithValue("$consumerId", consumerId.ToString());
            upsert.Parameters.AddWithValue("$name", name.Value);
            upsert.Parameters.AddWithValue("$keyHash", hash);
            upsert.Parameters.AddWithValue("$rpm", rateLimitPerMinute.Value);
            upsert.Parameters.AddWithValue("$created", now);
            await upsert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        using (var clearScopes = connection.CreateCommand())
        {
            clearScopes.Transaction = transaction;
            clearScopes.CommandText = "DELETE FROM api_consumer_scopes WHERE consumer_id = $consumerId;";
            clearScopes.Parameters.AddWithValue("$consumerId", consumerId.ToString());
            await clearScopes.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (var scope in scopes.OrderBy(s => s, StringComparer.Ordinal))
        {
            using var insertScope = connection.CreateCommand();
            insertScope.Transaction = transaction;
            insertScope.CommandText = """
                INSERT INTO api_consumer_scopes (consumer_id, scope) VALUES ($consumerId, $scope);
                """;
            insertScope.Parameters.AddWithValue("$consumerId", consumerId.ToString());
            insertScope.Parameters.AddWithValue("$scope", scope);
            await insertScope.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new ProvisionedConsumer(consumerId, name, scopes, rateLimitPerMinute, key);
    }

    /// <summary>Rotates the primary key: current hash demotes to secondary, new hash becomes primary.</summary>
    public async Task<string> RotateKeyAsync(
        ApiConsumerId consumerId,
        string? plaintextKey,
        CancellationToken cancellationToken = default)
    {
        var key = plaintextKey ?? GenerateKey(consumerId);
        var hash = HashKey(consumerId, key);

        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE api_consumers
            SET secondary_key_hash = key_hash,
                key_hash = $newHash
            WHERE consumer_id = $consumerId AND status = 'active';
            """;
        command.Parameters.AddWithValue("$newHash", hash);
        command.Parameters.AddWithValue("$consumerId", consumerId.ToString());
        var rows = await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        if (rows != 1)
        {
            throw PlatformApiErrors.ConsumerRotationFailed(consumerId.ToString());
        }

        return key;
    }

    /// <summary>Revokes a consumer: status flips and both key slots are cleared.</summary>
    public async Task RevokeAsync(ApiConsumerId consumerId, CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE api_consumers
            SET status = 'revoked',
                key_hash = '',
                secondary_key_hash = NULL,
                revoked_at_utc = $now
            WHERE consumer_id = $consumerId;
            """;
        command.Parameters.AddWithValue("$now", CanonicalTimestampNow());
        command.Parameters.AddWithValue("$consumerId", consumerId.ToString());
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads a stored idempotency record, or <see langword="null"/> when absent/expired.</summary>
    public async Task<IdempotencyRecord?> GetIdempotencyRecordAsync(
        string callerId,
        string endpoint,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT request_sha256, status, status_code, response_body_json
            FROM api_idempotency_keys
            WHERE caller_id = $callerId AND endpoint = $endpoint AND idempotency_key = $key
              AND expires_at_utc > $now;
            """;
        command.Parameters.AddWithValue("$callerId", callerId);
        command.Parameters.AddWithValue("$endpoint", endpoint);
        command.Parameters.AddWithValue("$key", idempotencyKey);
        command.Parameters.AddWithValue("$now", CanonicalTimestampNow());
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        return new IdempotencyRecord(
            reader.GetString(0),
            reader.GetString(1),
            await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false) ? null : reader.GetInt32(2),
            await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(3));
    }

    /// <summary>
    /// Claims an idempotency key by inserting an <c>in_progress</c> row. Returns
    /// <see langword="false"/> when the key already exists (concurrent or replayed request).
    /// </summary>
    public async Task<bool> TryClaimIdempotencyKeyAsync(
        string callerId,
        string endpoint,
        string idempotencyKey,
        string requestSha256,
        CancellationToken cancellationToken = default)
    {
        var nowInstant = _clock.GetUtcNow();
        var now = CanonicalTimestamp.FormatUtc(UtcInstant.From(nowInstant));
        var expires = CanonicalTimestamp.FormatUtc(UtcInstant.From(nowInstant.AddHours(24)));

        using var connection = connectionFactory.CreateConnection();
        using (var purge = connection.CreateCommand())
        {
            // Clear expired row for this exact key so INSERT OR IGNORE never locks out after TTL.
            purge.CommandText = """
                DELETE FROM api_idempotency_keys
                WHERE caller_id = $callerId AND endpoint = $endpoint AND idempotency_key = $key
                  AND expires_at_utc <= $now;
                """;
            purge.Parameters.AddWithValue("$callerId", callerId);
            purge.Parameters.AddWithValue("$endpoint", endpoint);
            purge.Parameters.AddWithValue("$key", idempotencyKey);
            purge.Parameters.AddWithValue("$now", now);
            await purge.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO api_idempotency_keys
                (caller_id, endpoint, idempotency_key, request_sha256, status,
                 status_code, response_headers_json, response_body_json,
                 created_at_utc, expires_at_utc)
            VALUES
                ($callerId, $endpoint, $key, $sha, 'in_progress',
                 NULL, NULL, NULL,
                 $now, $expires);
            """;
        command.Parameters.AddWithValue("$callerId", callerId);
        command.Parameters.AddWithValue("$endpoint", endpoint);
        command.Parameters.AddWithValue("$key", idempotencyKey);
        command.Parameters.AddWithValue("$sha", requestSha256);
        command.Parameters.AddWithValue("$now", now);
        command.Parameters.AddWithValue("$expires", expires);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) == 1;
    }

    /// <summary>Marks a claimed key completed with the stored response for verbatim replay.</summary>
    public async Task CompleteIdempotencyKeyAsync(
        string callerId,
        string endpoint,
        string idempotencyKey,
        int statusCode,
        string? responseBodyJson,
        CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE api_idempotency_keys
            SET status = 'completed',
                status_code = $statusCode,
                response_body_json = $body
            WHERE caller_id = $callerId AND endpoint = $endpoint AND idempotency_key = $key;
            """;
        command.Parameters.AddWithValue("$statusCode", statusCode);
        command.Parameters.AddWithValue("$body", (object?)responseBodyJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$callerId", callerId);
        command.Parameters.AddWithValue("$endpoint", endpoint);
        command.Parameters.AddWithValue("$key", idempotencyKey);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Drops a claimed key after a non-2xx response so the caller may retry cleanly.</summary>
    public async Task ReleaseIdempotencyKeyAsync(
        string callerId,
        string endpoint,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        using var connection = connectionFactory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            DELETE FROM api_idempotency_keys
            WHERE caller_id = $callerId AND endpoint = $endpoint AND idempotency_key = $key
              AND status = 'in_progress';
            """;
        command.Parameters.AddWithValue("$callerId", callerId);
        command.Parameters.AddWithValue("$endpoint", endpoint);
        command.Parameters.AddWithValue("$key", idempotencyKey);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Ignored, Label = "malformed stored hash is treated as non-match")]
    private static bool FixedTimeHexEquals(byte[] candidateHash, string storedHex)
    {
        byte[] storedHash;
        try
        {
            storedHash = Convert.FromHexString(storedHex);
        }
        catch (FormatException)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(candidateHash, storedHash);
    }

    private string CanonicalTimestampNow() => CanonicalTimestamp.NowUtcIso(_clock);
}

/// <summary>A stored idempotency record read back for replay/conflict decisions.</summary>
public sealed record IdempotencyRecord(
    string RequestSha256,
    string Status,
    int? StatusCode,
    string? ResponseBodyJson);

/// <summary>Result of a provisioning call — carries the one-time plaintext key.</summary>
public sealed record ProvisionedConsumer(
    ApiConsumerId ConsumerId,
    NonEmptyString Name,
    IReadOnlySet<string> Scopes,
    PositiveInt RateLimitPerMinute,
    string PlaintextKey);

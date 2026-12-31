using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Persists device push registrations behind <see cref="SqliteWriteBarrier"/> enforcing unique
/// <c>device_token -&gt; owner_id</c> ownership rebind on login and safe revocation on logout.
/// Raw tokens are hashed for lookups and never emitted in logs.
/// </summary>
public sealed class DevicePushTokenStore(
    SqliteConnectionFactory connectionFactory,
    TimeProvider? clock = null)
{
    private readonly SqliteWriteBarrier _writeBarrier = connectionFactory.GetWriteBarrier();
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>
    /// Atomically binds <paramref name="token"/> to <paramref name="ownerId"/>, rebinding any
    /// prior owner record so shared devices never cross-deliver notifications.
    /// </summary>
    public async Task UpsertBindingAsync(
        string ownerId,
        string platform,
        DevicePushToken token,
        CancellationToken cancellationToken)
    {
        var tokenHash = HashToken(token);
        var nowIso = CanonicalTimestamp.FormatUtc(UtcInstant.From(_clock.GetUtcNow()));
        var protectedValue = token.ExposeSecretForBoundary().Value;

        await _writeBarrier.ExecuteImmediateAsync(async (ctx, ct) =>
        {
            using var cmd = ctx.Connection.CreateCommand();
            cmd.Transaction = ctx.Transaction;
            cmd.CommandText = """
                INSERT INTO api_device_push_tokens
                    (token_sha256, owner_id, platform, token_value, status, updated_at_utc)
                VALUES
                    (@hash, @owner, @platform, @value, 'active', @now)
                ON CONFLICT(token_sha256) DO UPDATE SET
                    owner_id = excluded.owner_id,
                    platform = excluded.platform,
                    token_value = excluded.token_value,
                    status = 'active',
                    updated_at_utc = excluded.updated_at_utc;
                """;
            cmd.Parameters.AddWithValue("@hash", tokenHash);
            cmd.Parameters.AddWithValue("@owner", ownerId);
            cmd.Parameters.AddWithValue("@platform", platform);
            cmd.Parameters.AddWithValue("@value", protectedValue);
            cmd.Parameters.AddWithValue("@now", nowIso);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return 1;
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Revokes <paramref name="token"/> strictly if owned by <paramref name="ownerId"/> (or deletes stale token).</summary>
    public async Task<bool> RevokeAsync(
        string ownerId,
        DevicePushToken token,
        CancellationToken cancellationToken)
    {
        var tokenHash = HashToken(token);
        var deleted = await _writeBarrier.ExecuteImmediateAsync(async (ctx, ct) =>
        {
            using var cmd = ctx.Connection.CreateCommand();
            cmd.Transaction = ctx.Transaction;
            cmd.CommandText = """
                DELETE FROM api_device_push_tokens
                WHERE token_sha256 = @hash AND owner_id = @owner;
                """;
            cmd.Parameters.AddWithValue("@hash", tokenHash);
            cmd.Parameters.AddWithValue("@owner", ownerId);
            return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        return deleted > 0;
    }

    /// <summary>Immediately deletes a stale token reported as UNREGISTERED / 410 Gone.</summary>
    public async Task PruneStaleAsync(DevicePushToken token, CancellationToken cancellationToken)
    {
        var tokenHash = HashToken(token);
        await _writeBarrier.ExecuteImmediateAsync(async (ctx, ct) =>
        {
            using var cmd = ctx.Connection.CreateCommand();
            cmd.Transaction = ctx.Transaction;
            cmd.CommandText = "DELETE FROM api_device_push_tokens WHERE token_sha256 = @hash;";
            cmd.Parameters.AddWithValue("@hash", tokenHash);
            return await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    private static string HashToken(DevicePushToken token) =>
        Convert.ToHexStringLower(SHA256.HashData(
            Encoding.UTF8.GetBytes(token.ExposeSecretForBoundary().Value)));
}

/// <summary>
/// Platform API v1 module mounting <c>POST /api/v1/devices/push-token</c> and
/// <c>DELETE /api/v1/devices/push-token</c> (ADR-0024 §4.3). Enforces unique
/// <c>device_token -&gt; current_user_id</c> ownership rebind and never logs raw tokens.
/// </summary>
public sealed class DevicePushTokensApiModule(
    DevicePushTokenStore store,
    ILogger<DevicePushTokensApiModule> logger) : IPlatformApiModule
{
    private static readonly JsonSerializerOptions BodyJsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed class PushTokenRequestDto
    {
        [JsonPropertyName("platform")]
        public string? Platform { get; set; }

        [JsonPropertyName("token")]
        public string? Token { get; set; }
    }

    /// <inheritdoc />
    public void MapEndpoints(RouteGroupBuilder group)
    {
        group.MapPost(V1ApiRoutes.DevicesPushToken, RegisterAsync).WithName("RegisterDevicePushToken");
        group.MapDelete(V1ApiRoutes.DevicesPushToken, RevokeAsync).WithName("RevokeDevicePushToken");
    }

    private async Task<IResult> RegisterAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (http.Items[ApiConsumerContext.ItemsKey] is not ApiConsumerContext consumer)
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.Unauthenticated()).ConfigureAwait(false);
            return Results.Empty;
        }

        var read = await BoundedBodyReader.ReadAsync(http, cancellationToken).ConfigureAwait(false);
        if (!read.Ok)
        {
            return Results.Empty;
        }

        PushTokenRequestDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<PushTokenRequestDto>(read.Text ?? string.Empty, BodyJsonOptions);
        }
        catch (JsonException)
        {
            await PlatformApiProblemMapper.WriteAsync(
                http,
                PlatformApiErrors.BadRequest("API-004", "Invalid payload", "Request body must contain valid platform and token fields."))
                .ConfigureAwait(false);
            return Results.Empty;
        }

        if (dto is null
            || !TryNormalizePlatform(dto.Platform, out var platform)
            || dto.Token is null
            || !DevicePushToken.TryFrom(PlainString.From(dto.Token), out var token))
        {
            await PlatformApiProblemMapper.WriteAsync(
                http,
                PlatformApiErrors.BadRequest("API-004", "Invalid push token", "A valid platform ('android'|'ios') and push token are required."))
                .ConfigureAwait(false);
            return Results.Empty;
        }

        try
        {
            await store.UpsertBindingAsync(consumer.ConsumerId.ToString(), platform, token, cancellationToken)
                .ConfigureAwait(false);
            // token.ToString() is guaranteed "[REDACTED]" by DevicePushToken.
            logger.LogInformation(
                "Registered device push token {Token} for owner {OwnerId} on {Platform}.",
                token,
                consumer.ConsumerId,
                platform);
            return Results.Ok(new { registered = true, platform, token = token.ToString() });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Device push token registration failed for owner {OwnerId}.", consumer.ConsumerId);
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable()).ConfigureAwait(false);
            return Results.Empty;
        }
    }

    private async Task<IResult> RevokeAsync(HttpContext http, CancellationToken cancellationToken)
    {
        if (http.Items[ApiConsumerContext.ItemsKey] is not ApiConsumerContext consumer)
        {
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.Unauthenticated()).ConfigureAwait(false);
            return Results.Empty;
        }

        var read = await BoundedBodyReader.ReadAsync(http, cancellationToken).ConfigureAwait(false);
        if (!read.Ok)
        {
            return Results.Empty;
        }

        PushTokenRequestDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<PushTokenRequestDto>(read.Text ?? string.Empty, BodyJsonOptions);
        }
        catch (JsonException)
        {
            await PlatformApiProblemMapper.WriteAsync(
                http,
                PlatformApiErrors.BadRequest("API-004", "Invalid payload", "Request body must contain a valid push token."))
                .ConfigureAwait(false);
            return Results.Empty;
        }

        if (dto?.Token is null || !DevicePushToken.TryFrom(PlainString.From(dto.Token), out var token))
        {
            await PlatformApiProblemMapper.WriteAsync(
                http,
                PlatformApiErrors.BadRequest("API-004", "Invalid push token", "A valid push token is required for revocation."))
                .ConfigureAwait(false);
            return Results.Empty;
        }

        try
        {
            var revoked = await store.RevokeAsync(consumer.ConsumerId.ToString(), token, cancellationToken)
                .ConfigureAwait(false);
            logger.LogInformation(
                "Revoked device push token {Token} for owner {OwnerId} (removed={Removed}).",
                token,
                consumer.ConsumerId,
                revoked);
            return Results.Ok(new { revoked });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Device push token revocation failed for owner {OwnerId}.", consumer.ConsumerId);
            await PlatformApiProblemMapper.WriteAsync(http, PlatformApiErrors.StoreUnavailable()).ConfigureAwait(false);
            return Results.Empty;
        }
    }

    private static bool TryNormalizePlatform(string? raw, out string platform)
    {
        var trimmed = raw.AsSpan().Trim();
        if (trimmed.Equals("android", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("fcm", StringComparison.OrdinalIgnoreCase))
        {
            platform = "android";
            return true;
        }

        if (trimmed.Equals("ios", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("apns", StringComparison.OrdinalIgnoreCase))
        {
            platform = "ios";
            return true;
        }

        platform = string.Empty;
        return false;
    }
}

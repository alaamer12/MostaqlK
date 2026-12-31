using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Infrastructure.Buffers;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Idempotency-Key middleware (contract §9): for mutating requests carrying an
/// <c>Idempotency-Key</c> header, the first execution's status code and response body are stored
/// keyed by (consumer, endpoint, key); replays return the stored response verbatim with
/// <c>Idempotent-Replay: true</c>. Key reuse with a different request fingerprint → API-012.
/// Records live in <c>api_idempotency_keys</c> (admin_live.db) and expire after 24h.
/// </summary>
public sealed class IdempotencyMiddleware
{
    private readonly RequestDelegate _next;

    public IdempotencyMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, ApiConsumerStore consumers)
    {
        if (!HttpMethods.IsPost(context.Request.Method) && !HttpMethods.IsPatch(context.Request.Method)
            && !HttpMethods.IsPut(context.Request.Method) && !HttpMethods.IsDelete(context.Request.Method))
        {
            await _next(context);
            return;
        }

        var key = context.Request.Headers["Idempotency-Key"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(key))
        {
            await _next(context);
            return;
        }

        if (key.Length > 255 || key.Any(static c => char.IsControl(c)))
        {
            await PlatformApiProblemMapper.WriteAsync(context, OversizedKeyProblem());
            return;
        }

        if (context.Items[ApiConsumerContext.ItemsKey] is not ApiConsumerContext consumer)
        {
            await _next(context);
            return;
        }

        var endpoint = $"{context.Request.Method} {context.Request.Path.Value}";
        var bodyRead = await BoundedBodyReader.ReadAsync(context, context.RequestAborted);
        if (!bodyRead.Ok)
        {
            return; // 413 already written — oversized bodies never claim a key.
        }

        var fingerprint = ComputeFingerprint(context.Request, bodyRead.Text ?? string.Empty);
        IdempotencyRecord? record;
        try
        {
            record = await consumers.GetIdempotencyRecordAsync(
                consumer.ConsumerId.ToString(), endpoint, key, context.RequestAborted);
        }
        catch (SqliteException)
        {
            await PlatformApiProblemMapper.WriteAsync(context, PlatformApiErrors.StoreUnavailable());
            return;
        }

        if (record is not null)
        {
            if (!string.Equals(record.RequestSha256, fingerprint, StringComparison.Ordinal))
            {
                await PlatformApiProblemMapper.WriteAsync(context, IdempotencyConflictProblem());
                return;
            }

            if (string.Equals(record.Status, "in_progress", StringComparison.Ordinal))
            {
                await PlatformApiProblemMapper.WriteAsync(context,
                    PlatformApiErrors.IdempotencyConflict("A request with this Idempotency-Key is still in flight."));
                return;
            }

            context.Response.StatusCode = record.StatusCode ?? 200;
            context.Response.Headers["Idempotent-Replay"] = "true";
            context.Response.ContentType = "application/json";
            if (record.ResponseBodyJson is not null)
            {
                await context.Response.WriteAsync(record.ResponseBodyJson, context.RequestAborted);
            }

            return;
        }

        // Claim the key before executing so a concurrent duplicate fails fast.
        bool claimed;
        try
        {
            claimed = await consumers.TryClaimIdempotencyKeyAsync(
                consumer.ConsumerId.ToString(), endpoint, key, fingerprint, context.RequestAborted);
        }
        catch (SqliteException)
        {
            await PlatformApiProblemMapper.WriteAsync(context, PlatformApiErrors.StoreUnavailable());
            return;
        }

        if (!claimed)
        {
            await PlatformApiProblemMapper.WriteAsync(context,
                PlatformApiErrors.IdempotencyConflict("A request with this Idempotency-Key is still in flight."));
            return;
        }

        var originalBody = context.Response.Body;
        await using var buffer = PooledStreamFactory.GetStream("idempotency-response");
        context.Response.Body = buffer;
        try
        {
            await _next(context);
        }
        catch
        {
            // Release in_progress claim so a transient unhandled exception does not lock the key for 24h.
            await SafeReleaseAsync(consumers, consumer.ConsumerId.ToString(), endpoint, key);
            throw;
        }
        finally
        {
            context.Response.Body = originalBody;
        }

        buffer.Position = 0;
        var responseBytes = buffer.ToArray();
        var statusCode = context.Response.StatusCode;

        if (statusCode is >= 200 and < 300)
        {
            // Store the response body verbatim — replay must be byte-faithful, not reserialized.
            var responseJson = Encoding.UTF8.GetString(responseBytes);
            await consumers.CompleteIdempotencyKeyAsync(
                consumer.ConsumerId.ToString(), endpoint, key, statusCode, responseJson,
                context.RequestAborted);
        }
        else
        {
            await consumers.ReleaseIdempotencyKeyAsync(
                consumer.ConsumerId.ToString(), endpoint, key, context.RequestAborted);
        }

        context.Response.StatusCode = statusCode;
        await context.Response.Body.WriteAsync(responseBytes, context.RequestAborted);
    }

    [ErrorOutcome(ErrorOutcome.Ignored, Label = "best-effort idempotency claim release during exception unwind")]
    private static async Task SafeReleaseAsync(ApiConsumerStore consumers, string callerId, string endpoint, string key)
    {
        try
        {
            await consumers.ReleaseIdempotencyKeyAsync(callerId, endpoint, key, CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (SqliteException)
        {
            // Original exception takes precedence; TTL expiration remains the backstop.
        }
    }

    private static string ComputeFingerprint(HttpRequest request, string body)
    {
        var canonicalQuery = string.Join('&',
            request.Query.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .SelectMany(kv => kv.Value.OrderBy(v => v, StringComparer.Ordinal)
                    .Select(v => $"{kv.Key}={v}")));
        var basis = $"{request.Method} {request.Path}{(canonicalQuery.Length > 0 ? $"?{canonicalQuery}" : string.Empty)}\n{body}";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(basis)));
    }
    private static PlatformApiProblem IdempotencyConflictProblem() =>
        PlatformApiErrors.IdempotencyConflict(
            "The Idempotency-Key was already used with a different request.");

    private static PlatformApiProblem OversizedKeyProblem() =>
        PlatformApiErrors.BadRequest("API-004", "Invalid request",
            "Idempotency-Key may not exceed 255 characters.");
}

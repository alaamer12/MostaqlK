using System.Security.Cryptography;
using System.Text;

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

        if (key.Length > 255)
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
        var fingerprint = await ComputeFingerprintAsync(context.Request, context.RequestAborted);
        var record = await consumers.GetIdempotencyRecordAsync(
            consumer.ConsumerId.ToString(), endpoint, key, context.RequestAborted);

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
        var claimed = await consumers.TryClaimIdempotencyKeyAsync(
            consumer.ConsumerId.ToString(), endpoint, key, fingerprint, context.RequestAborted);
        if (!claimed)
        {
            await PlatformApiProblemMapper.WriteAsync(context,
                PlatformApiErrors.IdempotencyConflict("A request with this Idempotency-Key is still in flight."));
            return;
        }

        var originalBody = context.Response.Body;
        await using var buffer = new MemoryStream();
        context.Response.Body = buffer;
        try
        {
            await _next(context);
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

    private static async Task<string> ComputeFingerprintAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        request.EnableBuffering();
        using var reader = new StreamReader(request.Body, Encoding.UTF8, leaveOpen: true);
        var body = await reader.ReadToEndAsync(cancellationToken);
        request.Body.Position = 0;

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

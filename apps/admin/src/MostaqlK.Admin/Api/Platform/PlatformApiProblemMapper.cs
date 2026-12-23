using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Single writer for Platform API v1 RFC 9457 problem responses. Serializes
/// <see cref="PlatformApiProblem"/> with the stable machine <c>code</c>, the
/// <c>errors[]</c> structured channel, and <c>instance</c>/<c>requestId</c> traceability.
/// Never leaks exception text — callers pass sanitized details only.
/// </summary>
public static class PlatformApiProblemMapper
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Writes the problem as an RFC 9457 <c>application/problem+json</c> response.</summary>
    public static async Task WriteAsync(HttpContext context, PlatformApiProblem problem)
    {
        context.Response.StatusCode = problem.Status;
        context.Response.ContentType = "application/problem+json";

        // traceId prefers the W3C traceparent trace-id, then the correlation id the request
        // filter stamped (or a fresh one for failures before that filter ran).
        var traceId = context.Request.Headers["traceparent"].FirstOrDefault() is { Length: > 0 } tp
            ? tp.Split('-').ElementAtOrDefault(1)
            : null;
        traceId ??= context.Response.Headers[V1ApiRoutes.Headers.RequestId].FirstOrDefault()
            ?? context.Request.Headers[V1ApiRoutes.Headers.RequestId].FirstOrDefault()
            ?? Guid.NewGuid().ToString("N");

        var payload = new ProblemPayload(
            "https://mostaqlk.dev/problems/" + problem.Code.ToLowerInvariant(),
            problem.Status,
            problem.Title,
            problem.Detail,
            problem.Instance ?? context.Request.Path.Value,
            problem.Code,
            traceId,
            problem.Errors?.Select(e => new ErrorPayload(e.Field, e.Offset, e.Token, e.Reason, e.Suggestion, e.Detail)).ToArray());

        // WriteAsJsonAsync would overwrite ContentType with application/json — serialize
        // manually so RFC 9457 responses keep application/problem+json.
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);
        context.Response.ContentLength = bytes.Length;
        await context.Response.Body.WriteAsync(bytes, context.RequestAborted).ConfigureAwait(false);
    }

    /// <summary>Maps an unhandled exception to API-015 — detail is never echoed.</summary>
    public static Task WriteInternalAsync(HttpContext context, Exception exception, ILogger logger)
    {
        logger.LogError(exception, "Platform API unhandled error on {Path}", context.Request.Path.Value);
        return WriteAsync(context, PlatformApiErrors.Internal());
    }

    private sealed record ProblemPayload(
        string Type,
        int Status,
        string Title,
        string? Detail,
        string? Instance,
        string Code,
        string TraceId,
        ErrorPayload[]? Errors);

    private sealed record ErrorPayload(
        string? Field,
        int? Offset,
        string? Token,
        string? Reason,
        string? Suggestion,
        string? Detail);
}

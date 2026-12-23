using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Structured JSON writer for the admin health endpoints (contract §5.2): machine-readable
/// <c>{ status, totalDurationMs, entries }</c> instead of plain text, so probes and the bot's
/// staging checks parse one shape. <c>/health/live</c> stays DB-free by predicate, not by writer.
/// </summary>
public static class StructuredHealthResponseWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task WriteAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json";
        var payload = new
        {
            status = report.Status.ToString(),
            totalDurationMs = report.TotalDuration.TotalMilliseconds,
            entries = report.Entries.ToDictionary(
                kv => kv.Key,
                kv => new
                {
                    status = kv.Value.Status.ToString(),
                    durationMs = kv.Value.Duration.TotalMilliseconds,
                    description = kv.Value.Description,
                    error = kv.Value.Exception?.Message,
                    data = kv.Value.Data.Count > 0 ? kv.Value.Data : null,
                },
                StringComparer.Ordinal),
        };
        await context.Response.WriteAsJsonAsync(payload, JsonOptions, context.RequestAborted).ConfigureAwait(false);
    }
}

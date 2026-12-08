using System.Buffers;
using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;
using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Security;
using MostaqlK.Admin.Services;
using MostaqlK.Core;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;

namespace MostaqlK.Admin.Api;

public static class DashboardEndpoints
{
    public static IEndpointRouteBuilder MapAdminAnalyticsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var dashboard = endpoints.MapGroup("/api/v1")
            .RequireAuthorization("Administrator");

        dashboard.MapGet("/dashboard/{page}", HandleDashboardAsync);
        dashboard.MapGet("/exports/{page}", HandleExportAsync);
        return endpoints;
    }

    private static async Task<IResult> HandleDashboardAsync(
        string page,
        HttpContext context,
        IDashboardQueryService service,
        CancellationToken cancellationToken)
    {
        var multiple = ValidateSingleParameters(context);
        if (multiple is not null)
        {
            return Problem(multiple);
        }

        var dates = ReadDates(context, out var dateError);
        if (dateError is not null)
        {
            return Problem(dateError);
        }

        var filters = ReadFilters(context, ["format", "rows", "maxBytes"], out var filterError);
        if (filterError is not null)
        {
            return Problem(filterError);
        }

        var query = new DashboardQuery(
            page,
            ReadSingle(context, "source"),
            dates.From,
            dates.To,
            ReadSingle(context, "cohort") ?? "all",
            filters,
            ReadSources(context));
        var result = await service.QueryAsync(query, cancellationToken).ConfigureAwait(false);
        return result.Match<IResult>(value => Results.Ok(value), error => Problem(error));
    }

    private static async Task<IResult> HandleExportAsync(
        string page,
        HttpContext context,
        IExportService service,
        IAdminAuditService audit,
        CancellationToken cancellationToken)
    {
        var multiple = ValidateSingleParameters(context);
        if (multiple is not null)
        {
            return Problem(multiple);
        }

        var format = ReadSingle(context, "format");
        if (string.IsNullOrWhiteSpace(format))
        {
            return Problem(AnalyticsErrors.InvalidFormat(string.Empty));
        }

        var dates = ReadDates(context, out var dateError);
        if (dateError is not null)
        {
            return Problem(dateError);
        }

        var filters = ReadFilters(context, ["format", "rows", "maxBytes"], out var filterError);
        if (filterError is not null)
        {
            return Problem(filterError);
        }

        var request = new ExportRequest(
            page,
            format,
            ReadSingle(context, "source"),
            dates.From,
            dates.To,
            ReadSingle(context, "cohort") ?? "all",
            filters,
            ReadSources(context));
        var rowsText = ReadSingle(context, "rows");
        var bytesText = ReadSingle(context, "maxBytes");
        if ((rowsText is not null && !int.TryParse(rowsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            || (bytesText is not null && !long.TryParse(bytesText, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
        {
            return Problem(AnalyticsErrors.InvalidLimit("Rows and maxBytes must be integers."));
        }

        var rows = ReadInteger(context, "rows", AnalyticsLimits.MaxExportRows);
        var bytes = ReadInt64(context, "maxBytes", AnalyticsLimits.MaxExportBytes);
        var policy = new ExportPolicy(rows, bytes);
        try
        {
            await audit.RecordAsync("analytics.export", page, "attempt", payload: new
            {
                format,
                source = request.Source,
                sources = request.Sources,
                rows,
                bytes,
            }, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return Problem(new DomainError(
                "analytics.audit_failed",
                "The export audit record could not be written.",
                "The export was not started because its required audit record could not be written."));
        }

        if (service is not IStreamingExportService streamingService)
        {
            var boundedResult = await service.ExportAsync(request, cancellationToken).ConfigureAwait(false);
            if (boundedResult.IsError)
            {
                await audit.RecordSystemAsync("analytics.export", page, "failure", boundedResult.Error.Code, cancellationToken: cancellationToken).ConfigureAwait(false);
                return Problem(boundedResult.Error);
            }

            var file = boundedResult.Value;
            await audit.RecordSystemAsync("analytics.export", page, "success", payload: new
            {
                operationId = file.OperationId,
                length = file.Content.LongLength,
            }, cancellationToken: cancellationToken).ConfigureAwait(false);
            context.Response.Headers["X-Operation-Id"] = file.OperationId ?? string.Empty;
            context.Response.Headers.CacheControl = "no-store";
            return Results.File(file.Content, file.ContentType, file.FileName);
        }

        var preparedResult = await streamingService.PrepareAsync(request, policy, cancellationToken).ConfigureAwait(false);
        if (preparedResult.IsError)
        {
            await audit.RecordSystemAsync("analytics.export", page, "failure", preparedResult.Error.Code, cancellationToken: cancellationToken).ConfigureAwait(false);
            return Problem(preparedResult.Error);
        }

        await audit.RecordSystemAsync("analytics.export", page, "prepared", payload: new
        {
            operationId = preparedResult.Value.OperationId,
            length = preparedResult.Value.Length,
        }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return new PreparedExportResult(preparedResult.Value);
    }

    private static (DateTimeOffset? From, DateTimeOffset? To) ReadDates(HttpContext context, out DomainError? error)
    {
        error = null;
        var fromText = ReadSingle(context, "from");
        var toText = ReadSingle(context, "to");
        DateTimeOffset? from = null;
        DateTimeOffset? to = null;
        if (!TryParseDate(fromText, out from) || !TryParseDate(toText, out to))
        {
            error = AnalyticsErrors.InvalidDateRange("Dates must be valid ISO-8601 UTC timestamps.");
        }

        return (from, to);
    }

    private static bool TryParseDate(string? text, out DateTimeOffset? value)
    {
        value = null;
        if (Presence.IsBlank(text))
        {
            return true;
        }

        if (!CanonicalTimestamp.TryParseUtc(text, out var parsed))
        {
            return false;
        }

        value = parsed;
        return true;
    }

    private static DomainError? ValidateSingleParameters(HttpContext context)
    {
        foreach (var key in new[] { "source", "sources", "from", "to", "cohort", "format", "rows", "maxBytes" })
        {
            if (context.Request.Query.TryGetValue(key, out var values) && values.Count != 1)
            {
                return AnalyticsErrors.InvalidFilter($"Query parameter '{key}' must appear exactly once.");
            }
        }

        return null;
    }

    private static IReadOnlyDictionary<string, string>? ReadFilters(
        HttpContext context,
        HashSet<string> excluded,
        out DomainError? error)
    {
        error = null;
        var filters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, values) in context.Request.Query)
        {
            if (excluded.Contains(key) || key is "source" or "sources" or "from" or "to" or "cohort")
            {
                continue;
            }

            if (values.Count != 1 || string.IsNullOrWhiteSpace(values[0]))
            {
                error = AnalyticsErrors.InvalidFilter($"Filter '{key}' must have exactly one non-empty value.");
                return null;
            }

            filters[key] = values[0]!;
        }

        return filters;
    }

    private static IReadOnlyList<string>? ReadSources(HttpContext context)
    {
        var raw = ReadSingle(context, "sources");
        if (Presence.IsBlank(raw))
        {
            return null;
        }

        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static string? ReadSingle(HttpContext context, string key)
    {
        if (!context.Request.Query.TryGetValue(key, out var values) || values.Count != 1)
        {
            return null;
        }

        return values[0];
    }

    private static int ReadInteger(HttpContext context, string key, int fallback)
    {
        var text = ReadSingle(context, key);
        return text is not null && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
    }

    private static long ReadInt64(HttpContext context, string key, long fallback)
    {
        var text = ReadSingle(context, key);
        return text is not null && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
    }

    private static IResult Problem(DomainError error)
    {
        var status = error.Code switch
        {
            "analytics.export_busy" => StatusCodes.Status429TooManyRequests,
            "analytics.memory_pressure" or "analytics.disk_pressure" or "analytics.projection_unavailable" or "analytics.projection_stale" => StatusCodes.Status503ServiceUnavailable,
            "analytics.export_too_large" => StatusCodes.Status413PayloadTooLarge,
            _ when error.Code.StartsWith("analytics.invalid_", StringComparison.Ordinal) => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status500InternalServerError,
        };
        return Results.Problem(statusCode: status, title: "Analytics request failed",
            detail: error.ExternalMessage,
            extensions: new Dictionary<string, object?>
            {
                ["errorCode"] = error.Code,
                ["fixMessage"] = error.FixMessage,
            });
    }
}

public sealed class PreparedExportResult(PreparedExport prepared) : IResult
{
    public async Task ExecuteAsync(HttpContext context)
    {
        try
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = prepared.ContentType;
            context.Response.ContentLength = prepared.Length;
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.Pragma = "no-cache";
            context.Response.Headers["X-Operation-Id"] = prepared.OperationId;
            var disposition = new ContentDispositionHeaderValue("attachment") { FileNameStar = prepared.FileName };
            context.Response.Headers.ContentDisposition = disposition.ToString();
            await using var input = new FileStream(prepared.Path, FileMode.Open, FileAccess.Read, FileShare.Read,
                AnalyticsLimits.CopyBufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var buffer = ArrayPool<byte>.Shared.Rent(AnalyticsLimits.CopyBufferBytes);
            try
            {
                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory(0, AnalyticsLimits.CopyBufferBytes), context.RequestAborted).ConfigureAwait(false)) > 0)
                {
                    await context.Response.Body.WriteAsync(buffer.AsMemory(0, read), context.RequestAborted).ConfigureAwait(false);
                }

                await context.Response.Body.FlushAsync(context.RequestAborted).ConfigureAwait(false);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
        finally
        {
            prepared.Dispose();
        }
    }
}

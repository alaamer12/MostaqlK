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
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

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
        if (!AdminPageKey.TryFrom(PlainString.From(page), out AdminPageKey pageKey))
        {
            return Problem(AnalyticsErrors.InvalidPage(PlainString.From(page)));
        }

        var multiple = ValidateSingleParameters(context);
        if (multiple is not null)
        {
            return Problem(multiple);
        }

        var source = ReadSource(context, out var sourceError);
        if (sourceError is not null)
        {
            return Problem(sourceError);
        }

        var sources = ReadSources(context, out var sourcesError);
        if (sourcesError is not null)
        {
            return Problem(sourcesError);
        }

        var dates = ReadDates(context, out var dateError);
        if (dateError is not null)
        {
            return Problem(dateError);
        }

        var cohort = ReadCohort(context, out var cohortError);
        if (cohortError is not null)
        {
            return Problem(cohortError);
        }

        var filters = ReadFilters(context, new HashSet<string>(StringComparer.Ordinal) { "format", "rows", "maxBytes" }, out var filterError);
        if (filterError is not null)
        {
            return Problem(filterError);
        }

        var query = new DashboardQuery(
            pageKey,
            source,
            dates.From,
            dates.To,
            cohort,
            filters,
            sources);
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
        if (!AdminPageKey.TryFrom(PlainString.From(page), out AdminPageKey pageKey))
        {
            return Problem(AnalyticsErrors.InvalidPage(PlainString.From(page)));
        }

        var multiple = ValidateSingleParameters(context);
        if (multiple is not null)
        {
            return Problem(multiple);
        }

        var rawFormat = ReadSingle(context, "format");
        if (string.IsNullOrWhiteSpace(rawFormat)
            || !ExportFormatExtensions.TryParse(PlainString.From(rawFormat), out ExportFormat format))
        {
            return Problem(AnalyticsErrors.InvalidFormat(PlainString.From(rawFormat ?? string.Empty)));
        }

        var source = ReadSource(context, out var sourceError);
        if (sourceError is not null)
        {
            return Problem(sourceError);
        }

        var sources = ReadSources(context, out var sourcesError);
        if (sourcesError is not null)
        {
            return Problem(sourcesError);
        }

        var dates = ReadDates(context, out var dateError);
        if (dateError is not null)
        {
            return Problem(dateError);
        }

        var cohort = ReadCohort(context, out var cohortError);
        if (cohortError is not null)
        {
            return Problem(cohortError);
        }

        var filters = ReadFilters(context, new HashSet<string>(StringComparer.Ordinal) { "format", "rows", "maxBytes" }, out var filterError);
        if (filterError is not null)
        {
            return Problem(filterError);
        }

        var request = new ExportRequest(
            pageKey,
            format,
            source,
            dates.From,
            dates.To,
            cohort,
            filters,
            sources);
        var rowsText = ReadSingle(context, "rows");
        var bytesText = ReadSingle(context, "maxBytes");
        if ((rowsText is not null && !int.TryParse(rowsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            || (bytesText is not null && !long.TryParse(bytesText, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)))
        {
            return Problem(AnalyticsErrors.InvalidLimit(NonEmptyString.From(PlainString.From("Rows and maxBytes must be integers."))));
        }

        var rowsInt = ReadInteger(context, "rows", AnalyticsLimits.MaxExportRows);
        var bytesLong = ReadInt64(context, "maxBytes", AnalyticsLimits.MaxExportBytes);
        if (!PositiveInt.TryFrom(PlainInt.From(rowsInt), out PositiveInt rows)
            || !PositiveLong.TryFrom(PlainLong.From(bytesLong), out PositiveLong bytes))
        {
            return Problem(AnalyticsErrors.InvalidLimit(NonEmptyString.From(PlainString.From("Rows and maxBytes must be positive integers."))));
        }

        var policy = new ExportPolicy(rows, bytes);
        try
        {
            await audit.RecordAsync("analytics.export", pageKey.ToString(), "attempt", payload: new
            {
                format = format.ToWire().Value,
                source = request.Source?.ToString(),
                sources = request.Sources?.Select(item => item.ToString()).ToArray(),
                rows = rows.Value,
                bytes = bytes.Value,
            }, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Problem(new DomainError(
                NonEmptyString.From(PlainString.From("analytics.audit_failed")),
                NonEmptyString.From(PlainString.From("The export audit record could not be written.")),
                NonEmptyString.From(PlainString.From("The export was not started because its required audit record could not be written."))));
        }

        if (service is not IStreamingExportService streamingService)
        {
            var boundedResult = await service.ExportAsync(request, cancellationToken).ConfigureAwait(false);
            if (boundedResult.IsError.Value)
            {
                await audit.RecordSystemAsync("analytics.export", pageKey.ToString(), "failure", boundedResult.Error.Code.Value, cancellationToken: cancellationToken).ConfigureAwait(false);
                return Problem(boundedResult.Error);
            }

            var file = boundedResult.Value;
            await audit.RecordSystemAsync("analytics.export", pageKey.ToString(), "success", payload: new
            {
                operationId = file.OperationId?.Primitive.Value,
                length = file.Content.LongLength,
            }, cancellationToken: cancellationToken).ConfigureAwait(false);
            context.Response.Headers["X-Operation-Id"] = file.OperationId?.Primitive.Value ?? string.Empty;
            context.Response.Headers.CacheControl = "no-store";
            return Results.File(file.Content, file.ContentType.Value, file.FileName.Value);
        }

        var preparedResult = await streamingService.PrepareAsync(request, policy, cancellationToken).ConfigureAwait(false);
        if (preparedResult.IsError.Value)
        {
            await audit.RecordSystemAsync("analytics.export", pageKey.ToString(), "failure", preparedResult.Error.Code.Value, cancellationToken: cancellationToken).ConfigureAwait(false);
            return Problem(preparedResult.Error);
        }

        await audit.RecordSystemAsync("analytics.export", pageKey.ToString(), "prepared", payload: new
        {
            operationId = preparedResult.Value.OperationId,
            length = preparedResult.Value.Length,
        }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return new PreparedExportResult(preparedResult.Value);
    }

    private static (UtcTimestamp? From, UtcTimestamp? To) ReadDates(HttpContext context, out DomainError? error)
    {
        error = null;
        var fromText = ReadSingle(context, "from");
        var toText = ReadSingle(context, "to");
        UtcTimestamp? from = null;
        UtcTimestamp? to = null;
        if (!TryParseDate(fromText, out from) || !TryParseDate(toText, out to))
        {
            error = AnalyticsErrors.InvalidDateRange(NonEmptyString.From(PlainString.From("Dates must be valid ISO-8601 UTC timestamps.")));
        }

        return (from, to);
    }

    private static bool TryParseDate(string? text, out UtcTimestamp? value)
    {
        value = null;
        if (Presence.IsBlank(PlainString.From(text)).Value)
        {
            return true;
        }

        if (!CanonicalTimestamp.TryParseUtc(text, out var parsed))
        {
            return false;
        }

        value = UtcTimestamp.From(UtcInstant.From(parsed));
        return true;
    }

    private static DomainError? ValidateSingleParameters(HttpContext context)
    {
        foreach (var key in new[] { "source", "sources", "from", "to", "cohort", "format", "rows", "maxBytes" })
        {
            if (context.Request.Query.TryGetValue(key, out var values) && values.Count != 1)
            {
                return AnalyticsErrors.InvalidFilter(NonEmptyString.From(PlainString.From($"Query parameter '{key}' must appear exactly once.")));
            }
        }

        return null;
    }

    private static IReadOnlyDictionary<FilterKey, NonEmptyString>? ReadFilters(
        HttpContext context,
        HashSet<string> excluded,
        out DomainError? error)
    {
        error = null;
        var filters = new Dictionary<FilterKey, NonEmptyString>();
        foreach (var (key, values) in context.Request.Query)
        {
            if (excluded.Contains(key) || key is "source" or "sources" or "from" or "to" or "cohort")
            {
                continue;
            }

            if (!FilterKey.TryFrom(PlainString.From(key), out FilterKey filterKey))
            {
                error = AnalyticsErrors.InvalidFilter(NonEmptyString.From(PlainString.From($"Filter key '{key}' is not allowlisted.")));
                return null;
            }

            if (values.Count != 1 || string.IsNullOrWhiteSpace(values[0]))
            {
                error = AnalyticsErrors.InvalidFilter(NonEmptyString.From(PlainString.From($"Filter '{key}' must have exactly one non-empty value.")));
                return null;
            }

            filters[filterKey] = NonEmptyString.From(PlainString.From(values[0]!));
        }

        return filters;
    }

    private static SourceId? ReadSource(HttpContext context, out DomainError? error)
    {
        error = null;
        var raw = ReadSingle(context, "source");
        if (Presence.IsBlank(PlainString.From(raw)).Value)
        {
            return null;
        }

        if (!SourceId.TryFrom(PlainString.From(raw), out SourceId sourceId))
        {
            error = AnalyticsErrors.InvalidSource(PlainString.From(raw));
            return null;
        }

        return sourceId;
    }

    private static IReadOnlyList<SourceId>? ReadSources(HttpContext context, out DomainError? error)
    {
        error = null;
        var raw = ReadSingle(context, "sources");
        if (Presence.IsBlank(PlainString.From(raw)).Value)
        {
            return null;
        }

        var list = new List<SourceId>();
        foreach (var item in raw!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!SourceId.TryFrom(PlainString.From(item), out SourceId sourceId))
            {
                error = AnalyticsErrors.InvalidSource(PlainString.From(item));
                return null;
            }

            list.Add(sourceId);
        }

        return list;
    }

    private static AnalyticsCohort ReadCohort(HttpContext context, out DomainError? error)
    {
        error = null;
        var raw = ReadSingle(context, "cohort");
        if (raw is null)
        {
            return AnalyticsCohort.All;
        }

        if (Presence.IsBlank(PlainString.From(raw)).Value || char.IsDigit(raw.Trim()[0])
            || !CanonicalEnum.TryParse(PlainString.From(raw), out AnalyticsCohort cohort, ignoreCase: PlainBool.True))
        {
            error = AnalyticsErrors.InvalidCohort(PlainString.From(raw));
            return AnalyticsCohort.All;
        }

        return cohort;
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
        var code = error.Code.Value;
        var status = code switch
        {
            "analytics.export_busy" => StatusCodes.Status429TooManyRequests,
            "analytics.memory_pressure" or "analytics.disk_pressure" or "analytics.projection_unavailable" or "analytics.projection_stale" => StatusCodes.Status503ServiceUnavailable,
            "analytics.export_too_large" => StatusCodes.Status413PayloadTooLarge,
            _ when code.StartsWith("analytics.invalid_", StringComparison.Ordinal) => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status500InternalServerError,
        };
        return Results.Problem(statusCode: status, title: "Analytics request failed",
            detail: error.ExternalMessage.Value,
            extensions: new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["errorCode"] = code,
                ["fixMessage"] = error.FixMessage?.Value,
            });
    }
}

public sealed class PreparedExportResult(PreparedExport prepared) : IResult
{
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        try
        {
            httpContext.Response.StatusCode = StatusCodes.Status200OK;
            httpContext.Response.ContentType = prepared.ContentType.Value;
            httpContext.Response.ContentLength = prepared.Length.Value;
            httpContext.Response.Headers.CacheControl = "no-store";
            httpContext.Response.Headers.Pragma = "no-cache";
            httpContext.Response.Headers["X-Operation-Id"] = prepared.OperationId.Primitive.Value;
            var disposition = new ContentDispositionHeaderValue("attachment") { FileNameStar = prepared.FileName.Value };
            httpContext.Response.Headers.ContentDisposition = disposition.ToString();
#pragma warning disable SCS0018 // prepared.Path is a server-generated GUID temp file under DataRoot/tmp/exports; the user-controlled 'format' query value is enum-validated before it ever reaches the filename.
            await using var input = new FileStream(prepared.Path.Primitive.Value, FileMode.Open, FileAccess.Read, FileShare.Read,
                AnalyticsLimits.CopyBufferBytes, FileOptions.Asynchronous | FileOptions.SequentialScan);
#pragma warning restore SCS0018
            var buffer = ArrayPool<byte>.Shared.Rent(AnalyticsLimits.CopyBufferBytes);
            try
            {
                int read;
                while ((read = await input.ReadAsync(buffer.AsMemory(0, AnalyticsLimits.CopyBufferBytes), httpContext.RequestAborted).ConfigureAwait(false)) > 0)
                {
                    await httpContext.Response.Body.WriteAsync(buffer.AsMemory(0, read), httpContext.RequestAborted).ConfigureAwait(false);
                }

                await httpContext.Response.Body.FlushAsync(httpContext.RequestAborted).ConfigureAwait(false);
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

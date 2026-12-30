using System.Globalization;
using CsvHelper;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Services;
using MostaqlK.Core;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using static MostaqlK.Admin.Analytics.TypedArgs;

namespace MostaqlK.Admin.Analytics;

public interface IStreamingExportService : IExportService
{
    public Task<Result<PreparedExport>> PrepareAsync(
        ExportRequest request,
        ExportPolicy policy,
        CancellationToken cancellationToken = default);
}

public sealed class PreparedExport : IDisposable
{
    private readonly SemaphoreSlim _gate;
    private readonly FilePathBrand _path;
    private readonly IDisposable _activeRegistration;
    private int _disposed;

    internal PreparedExport(
        FilePathBrand path,
        NonNegativeLong length,
        NonNegativeLong rowCount,
        NonEmptyString fileName,
        NonEmptyString contentType,
        OperationId operationId,
        SemaphoreSlim gate,
        IDisposable activeRegistration)
    {
        _path = path;
        _gate = gate;
        _activeRegistration = activeRegistration;
        Length = length;
        RowCount = rowCount;
        FileName = fileName;
        ContentType = contentType;
        OperationId = operationId;
    }

    public FilePathBrand Path => _path;
    public NonNegativeLong Length { get; }
    public NonNegativeLong RowCount { get; }
    public NonEmptyString FileName { get; }
    public NonEmptyString ContentType { get; }
    public OperationId OperationId { get; }

    [ErrorOutcome(ErrorOutcome.Ignored, Label = "best-effort temp export file cleanup during Dispose must not throw")]
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            if (File.Exists(_path.Primitive.Value))
            {
                File.Delete(_path.Primitive.Value);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        finally
        {
            _activeRegistration.Dispose();
            _gate.Release();
        }
    }
}

public sealed class ExportService(
    IAnalyticsProjection projection,
    SourceRegistry registry,
    AdminOptions options,
    AnalyticsResourceProbe resources,
    AnalyticsOperationLog operationLog,
    TimeProvider? timeProvider = null) : IStreamingExportService
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly SemaphoreSlim _exportGate = new(1, 1);
    private readonly string _tempDirectory = Path.Combine(options.DataRoot, "tmp", "exports");

    [ErrorOutcome(ErrorOutcome.Handled, Label = "bounded export read failures are logged via InteractionLogger and returned as AnalyticsErrors")]
    public async Task<Result<ExportFile>> ExportAsync(ExportRequest request, CancellationToken cancellationToken = default)
    {
        var preparedResult = await PrepareAsync(
            request,
            new ExportPolicy(
                PositiveInt.From(PlainInt.From(AnalyticsLimits.MaxExportRows)),
                PositiveLong.From(PlainLong.From(AnalyticsLimits.MaxExportBytes))),
            cancellationToken).ConfigureAwait(false);
        if (preparedResult.IsError.Value)
        {
            return Result<ExportFile>.Err(preparedResult.Error);
        }

        using var prepared = preparedResult.Value;
        try
        {
            var content = await File.ReadAllBytesAsync(prepared.Path.Primitive.Value, cancellationToken).ConfigureAwait(false);
            if (content.LongLength > AnalyticsLimits.MaxExportBytes)
            {
                return Result<ExportFile>.Err(AnalyticsErrors.ExportTooLarge());
            }

            return Result<ExportFile>.Ok(new ExportFile(content, prepared.FileName, prepared.ContentType, prepared.OperationId));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            InteractionLogger.Fault(PlainString.From("ExportService.BoundedExportRead"), exception);
            return Result<ExportFile>.Err(AnalyticsErrors.ProjectionUnavailable(
                NonEmptyString.From(PlainString.From("Bounded export read")),
                exception));
        }
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "export preparation failures are audited, logged via InteractionLogger, and returned as AnalyticsErrors")]
    public async Task<Result<PreparedExport>> PrepareAsync(
        ExportRequest request,
        ExportPolicy policy,
        CancellationToken cancellationToken = default)
    {
        var startedAtRaw = _timeProvider.GetUtcNow();
        var startedAt = UtcTimestamp.From(UtcInstant.From(startedAtRaw));
        var operationId = OperationId.From(PlainString.From(Guid.NewGuid().ToString("N")));
        var acquired = false;
        string? tempPath = null;
        IDisposable? activeRegistration = null;
        var ownershipTransferred = false;
        try
        {
            var scopeResult = AnalyticsQueryValidator.Validate(request, registry, startedAt);
            if (scopeResult.IsError.Value)
            {
                await WriteAuditAsync(
                    operationId,
                    null,
                    null,
                    null,
                    0,
                    0,
                    NonEmptyString.From(PlainString.From("rejected")),
                    FailureCode.TryFrom(PlainString.From(scopeResult.Error.Code.Value), out var validationCode) ? validationCode : null,
                    startedAt,
                    null,
                    CancellationToken.None).ConfigureAwait(false);
                return Result<PreparedExport>.Err(scopeResult.Error);
            }

            var scope = scopeResult.Value;
            var policyResult = AnalyticsQueryValidator.ValidatePolicy(policy);
            if (policyResult.IsError.Value)
            {
                return Result<PreparedExport>.Err(policyResult.Error);
            }

            var resourceSnapshot = resources.Snapshot();
            if (resourceSnapshot.HardMemoryPressure.Value)
            {
                await WriteAuditAsync(
                    operationId,
                    scope.Page,
                    request.Format,
                    scope.SourceValue,
                    0,
                    0,
                    NonEmptyString.From(PlainString.From("rejected")),
                    FailureCode.From(PlainString.From("MEMORY_PRESSURE")),
                    startedAt,
                    scope,
                    CancellationToken.None).ConfigureAwait(false);
                return Result<PreparedExport>.Err(AnalyticsErrors.MemoryPressure());
            }

            if (resourceSnapshot.CriticalDiskPressure.Value)
            {
                await WriteAuditAsync(
                    operationId,
                    scope.Page,
                    request.Format,
                    scope.SourceValue,
                    0,
                    0,
                    NonEmptyString.From(PlainString.From("rejected")),
                    FailureCode.From(PlainString.From("DISK_PRESSURE")),
                    startedAt,
                    scope,
                    CancellationToken.None).ConfigureAwait(false);
                return Result<PreparedExport>.Err(AnalyticsErrors.DiskPressure());
            }

            if (!await _exportGate.WaitAsync(TimeSpan.Zero, cancellationToken).ConfigureAwait(false))
            {
                await WriteAuditAsync(
                    operationId,
                    scope.Page,
                    request.Format,
                    scope.SourceValue,
                    0,
                    0,
                    NonEmptyString.From(PlainString.From("rejected")),
                    FailureCode.From(PlainString.From("EXPORT_BUSY")),
                    startedAt,
                    scope,
                    CancellationToken.None).ConfigureAwait(false);
                return Result<PreparedExport>.Err(AnalyticsErrors.ExportBusy());
            }

            acquired = true;
            var leaseResult = await projection.AcquireReadLeaseAsync(cancellationToken).ConfigureAwait(false);
            if (leaseResult.IsError.Value)
            {
                return Result<PreparedExport>.Err(leaseResult.Error);
            }

            using var readLease = leaseResult.Value;
            var fresh = await projection.EnsureFreshAsync(TimeSpan.FromMinutes(5), cancellationToken, readLease).ConfigureAwait(false);
            if (fresh.IsError.Value)
            {
                return Result<PreparedExport>.Err(fresh.Error);
            }

            if (fresh.Value.Lag(startedAt) > TimeSpan.FromMinutes(AnalyticsLimits.StaleProjectionMinutes))
            {
                await WriteAuditAsync(
                    operationId,
                    scope.Page,
                    request.Format,
                    scope.SourceValue,
                    0,
                    0,
                    NonEmptyString.From(PlainString.From("rejected")),
                    FailureCode.From(PlainString.From("PROJECTION_STALE")),
                    startedAt,
                    scope,
                    CancellationToken.None).ConfigureAwait(false);
                return Result<PreparedExport>.Err(AnalyticsErrors.ProjectionStale());
            }

            var queryResult = ExportQueryCatalog.Build(scope);
            if (queryResult.IsError.Value)
            {
                return Result<PreparedExport>.Err(queryResult.Error);
            }

            var definition = queryResult.Value;
            var parameters = ExportQueryCatalog.AddThresholdParameters(scope, definition);
            var limitedSql = $"SELECT * FROM ({definition.Sql}) AS export_rows LIMIT $export_limit";
            var allParameters = parameters.Append(new AnalyticsParameter(NonEmptyString.From(PlainString.From("$export_limit")), policy.MaximumRows.Value)).ToArray();
            var estimate = await EstimateAsync(limitedSql, allParameters, definition.Columns, cancellationToken, readLease).ConfigureAwait(false);
            if (estimate.IsError.Value)
            {
                return Result<PreparedExport>.Err(estimate.Error);
            }

            if (estimate.Value.Bytes > policy.MaximumBytes.Value)
            {
                return Result<PreparedExport>.Err(AnalyticsErrors.ExportTooLarge());
            }

            Directory.CreateDirectory(_tempDirectory);
            var format = request.Format.ToWire().Value;
            tempPath = Path.Combine(_tempDirectory, $".{Guid.NewGuid():N}.{format}.tmp");
            activeRegistration = AnalyticsTemporaryFiles.Register(FP(tempPath));
            var fileName = ExportQueryCatalog.SafeFileName(scope.Page, scope.SourceValue, request.Format, startedAt);
            var contentType = request.Format == ExportFormat.Parquet ? "application/vnd.apache.parquet" : "text/csv; charset=utf-8";
            if (request.Format == ExportFormat.Parquet)
            {
                var copied = await projection.CopyParquetAsync(NES(limitedSql),
                    allParameters,
                    FilePathBrand.From(PlainString.From(tempPath)),
                    cancellationToken,
                    readLease).ConfigureAwait(false);
                if (copied.IsError.Value)
                {
                    return Result<PreparedExport>.Err(copied.Error);
                }

                var verified = await projection.StreamRowsAsync(NES("SELECT CAST(COUNT(*) AS BIGINT) FROM read_parquet($path);"),
                    [new(NonEmptyString.From(PlainString.From("$path")), tempPath)],
                    (reader, _) =>
                    {
                        if (Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture) != estimate.Value.Rows)
                        {
                            throw new InvalidDataException("Parquet export row-count verification failed.");
                        }

                        return Task.CompletedTask;
                    }, cancellationToken, readLease).ConfigureAwait(false);
                if (verified.IsError.Value)
                {
                    return Result<PreparedExport>.Err(verified.Error);
                }

                if (verified.Value.Value != 1)
                {
                    return Result<PreparedExport>.Err(AnalyticsErrors.ProjectionUnavailable(
                        NonEmptyString.From(PlainString.From("Parquet verification")),
                        new InvalidDataException("Parquet verification did not return exactly one aggregate row.")));
                }
            }
            else
            {
                var written = await WriteCsvAsync(limitedSql, allParameters, definition.Columns, tempPath, cancellationToken, readLease).ConfigureAwait(false);
                if (written.IsError.Value)
                {
                    return Result<PreparedExport>.Err(written.Error);
                }

                if (written.Value != estimate.Value.Rows)
                {
                    return Result<PreparedExport>.Err(AnalyticsErrors.ProjectionUnavailable(
                        NonEmptyString.From(PlainString.From("CSV export verification")),
                        new InvalidDataException("CSV export row count did not match the bounded estimate.")));
                }
            }

            var length = new FileInfo(tempPath).Length;
            if (length > policy.MaximumBytes.Value)
            {
                return Result<PreparedExport>.Err(AnalyticsErrors.ExportTooLarge());
            }

            await WriteAuditAsync(
                operationId,
                scope.Page,
                request.Format,
                scope.SourceValue,
                estimate.Value.Rows,
                length,
                NonEmptyString.From(PlainString.From("prepared")),
                null,
                startedAt,
                scope,
                cancellationToken).ConfigureAwait(false);
            ownershipTransferred = true;
            return Result<PreparedExport>.Ok(new PreparedExport(
                FilePathBrand.From(PlainString.From(tempPath)),
                NonNegativeLong.From(PlainLong.From(length)),
                NonNegativeLong.From(PlainLong.From(estimate.Value.Rows)),
                fileName,
                NonEmptyString.From(PlainString.From(contentType)),
                operationId,
                _exportGate,
                activeRegistration));
        }
        catch (OperationCanceledException)
        {
            if (acquired)
            {
                _exportGate.Release();
                acquired = false;
            }

            throw;
        }
        catch (Exception exception)
        {
            InteractionLogger.Fault(PlainString.From("ExportService.Prepare"), exception);
            await WriteAuditAsync(
                operationId,
                null,
                null,
                null,
                0,
                0,
                NonEmptyString.From(PlainString.From("error")),
                FailureCode.From(PlainString.From("EXPORT_FAILED")),
                startedAt,
                null,
                CancellationToken.None).ConfigureAwait(false);
            return Result<PreparedExport>.Err(AnalyticsErrors.ProjectionUnavailable(
                NonEmptyString.From(PlainString.From("Bounded export")),
                exception));
        }
        finally
        {
            if (!ownershipTransferred)
            {
                activeRegistration?.Dispose();
                TryDelete(tempPath);
                if (acquired)
                {
                    _exportGate.Release();
                }
            }
        }
    }

    [ErrorOutcome(ErrorOutcome.Ignored, Label = "best-effort temp export file cleanup ignores IO/permission errors")]
    private static void TryDelete(string? path)
    {
        try
        {
            if (path is not null && File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private async Task<Result<(long Rows, long Bytes)>> EstimateAsync(
        string limitedSql,
        IReadOnlyList<AnalyticsParameter> parameters,
        IReadOnlyList<ColumnName> columns,
        CancellationToken cancellationToken,
        AnalyticsReadLease readLease)
    {
        var byteExpression = string.Join(" + ", columns.Select(column =>
            $"COALESCE(octet_length(encode(CAST(\"{column.ToString().Replace("\"", "\"\"")}\" AS VARCHAR))), 0)"));
        var sql = $"""
            SELECT CAST(COUNT(*) AS BIGINT) AS row_count,
                   CAST(COALESCE(SUM({byteExpression}), 0) AS BIGINT) AS byte_count
            FROM ({limitedSql}) AS estimate_rows;
            """;
        var result = await projection.QueryRowsAsync(NES(sql), parameters, PositiveInt.From(PlainInt.From(1)), cancellationToken, readLease).ConfigureAwait(false);
        return result.Match(
            rows => Result<(long, long)>.Ok((rows[0].Long(K("row_count")).Value, rows[0].Long(K("byte_count")).Value)),
            error => Result<(long, long)>.Err(error));
    }

    [ErrorOutcome(ErrorOutcome.Handled, Label = "CSV streaming failures are logged via InteractionLogger and returned as AnalyticsErrors")]
    private async Task<Result<long>> WriteCsvAsync(
        string limitedSql,
        IReadOnlyList<AnalyticsParameter> parameters,
        IReadOnlyList<ColumnName> columns,
        string path,
        CancellationToken cancellationToken,
        AnalyticsReadLease readLease)
    {
        try
        {
            await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                AnalyticsLimits.CopyBufferBytes, FileOptions.Asynchronous);
            var csvOptions = new CsvWriterOptions
            {
                Separator = ',',
                NewLine = "\r\n",
                BufferSize = AnalyticsLimits.CopyBufferBytes,
                Injection = CsvInjection.Escape,
            };
            await using var writer = CsvWriter.Create(stream, csvOptions, leaveOpen: false);
            await writer.WriteRecordAsync(columns.Select(static column => column.ToString()).ToArray(), cancellationToken).ConfigureAwait(false);
            long rows = 0;
            var streamed = await projection.StreamRowsAsync(NES(limitedSql), parameters, async (reader, token) =>
            {
                var values = new string?[reader.FieldCount];
                for (var index = 0; index < reader.FieldCount; index++)
                {
                    values[index] = await reader.IsDBNullAsync(index, token).ConfigureAwait(false) ? null : FormatValue(reader.GetValue(index));
                }

                await writer.WriteRecordAsync(values, token).ConfigureAwait(false);
                rows++;
            }, cancellationToken, readLease).ConfigureAwait(false);
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            return streamed.IsError.Value ? Result<long>.Err(streamed.Error) : Result<long>.Ok(rows);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            InteractionLogger.Fault(PlainString.From("ExportService.StreamCsv"), exception);
            return Result<long>.Err(AnalyticsErrors.ProjectionUnavailable(
                NonEmptyString.From(PlainString.From("CSV export")),
                exception));
        }
    }

    private Task WriteAuditAsync(
        OperationId operationId,
        AdminPageKey? page,
        ExportFormat? format,
        NonEmptyString? source,
        long rows,
        long bytes,
        NonEmptyString outcome,
        FailureCode? errorCode,
        UtcTimestamp startedAt,
        AnalyticsScope? scope,
        CancellationToken cancellationToken)
    {
        var finishedAtRaw = _timeProvider.GetUtcNow();
        return operationLog.WriteAsync(new AnalyticsOperationRecord(
            operationId,
            NonEmptyString.From(PlainString.From("export")),
            page,
            format,
            source,
            scope?.FromUtc,
            scope?.ToUtc,
            scope?.Cohort ?? AnalyticsCohort.All,
            NonNegativeLong.From(PlainLong.From(Math.Max(0L, rows))),
            NonNegativeLong.From(PlainLong.From(Math.Max(0L, bytes))),
            outcome,
            errorCode,
            startedAt,
            UtcTimestamp.From(UtcInstant.From(finishedAtRaw)),
            NonNegativeLong.From(PlainLong.From(Math.Max(0L, (long)(finishedAtRaw - startedAt.Primitive.Value).TotalMilliseconds)))),
            cancellationToken);
    }

    private static string FormatValue(object value) => value switch
    {
        DateTime dateTime => CanonicalTimestamp.FormatUtc(dateTime),
        DateTimeOffset dateTimeOffset => CanonicalTimestamp.FormatUtc(UtcInstant.From(dateTimeOffset)),
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        double number => number.ToString("R", CultureInfo.InvariantCulture),
        float number => number.ToString("R", CultureInfo.InvariantCulture),
        Int128 number => number.ToString(CultureInfo.InvariantCulture),
        bool flag => flag ? "true" : "false",
        _ => value.ToString() ?? string.Empty,
    };
}

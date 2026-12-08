using System.Globalization;
using CsvHelper;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Services;
using MostaqlK.Core;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Core.Types.Brands;
using MostaqlK.Services.Diagnostics;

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
    private readonly string _path;
    private readonly IDisposable _activeRegistration;
    private int _disposed;

    internal PreparedExport(
        string path,
        long length,
        long rowCount,
        string fileName,
        string contentType,
        string operationId,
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

    public string Path => _path;
    public long Length { get; }
    public long RowCount { get; }
    public string FileName { get; }
    public string ContentType { get; }
    public string OperationId { get; }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            if (File.Exists(_path))
            {
                File.Delete(_path);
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

    public async Task<Result<ExportFile>> ExportAsync(ExportRequest request, CancellationToken cancellationToken = default)
    {
        var preparedResult = await PrepareAsync(request, new ExportPolicy(AnalyticsLimits.MaxExportRows, AnalyticsLimits.MaxExportBytes), cancellationToken).ConfigureAwait(false);
        if (preparedResult.IsError)
        {
            return Result<ExportFile>.Err(preparedResult.Error);
        }

        using var prepared = preparedResult.Value;
        try
        {
            var content = await File.ReadAllBytesAsync(prepared.Path, cancellationToken).ConfigureAwait(false);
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
            InteractionLogger.Fault("ExportService.BoundedExportRead", exception);
            return Result<ExportFile>.Err(AnalyticsErrors.ProjectionUnavailable("Bounded export read", exception));
        }
    }

    public async Task<Result<PreparedExport>> PrepareAsync(
        ExportRequest request,
        ExportPolicy policy,
        CancellationToken cancellationToken = default)
    {
        var startedAt = _timeProvider.GetUtcNow();
        var operationId = Guid.NewGuid().ToString("N");
        var acquired = false;
        string? tempPath = null;
        IDisposable? activeRegistration = null;
        var ownershipTransferred = false;
        try
        {
            var scopeResult = AnalyticsQueryValidator.Validate(request, registry, startedAt);
            if (scopeResult.IsError)
            {
                await WriteAuditAsync(operationId, null, null, null, 0, 0, "rejected", scopeResult.Error.Code, startedAt, null, CancellationToken.None).ConfigureAwait(false);
                return Result<PreparedExport>.Err(scopeResult.Error);
            }

            var scope = scopeResult.Value;
            var policyResult = AnalyticsQueryValidator.ValidatePolicy(policy);
            if (policyResult.IsError)
            {
                return Result<PreparedExport>.Err(policyResult.Error);
            }

            var resourceSnapshot = resources.Snapshot();
            if (resourceSnapshot.HardMemoryPressure)
            {
                await WriteAuditAsync(operationId, scope.Page, request.Format, scope.SourceValue, 0, 0, "rejected", "memory_pressure", startedAt, scope, CancellationToken.None).ConfigureAwait(false);
                return Result<PreparedExport>.Err(AnalyticsErrors.MemoryPressure());
            }

            if (resourceSnapshot.CriticalDiskPressure)
            {
                await WriteAuditAsync(operationId, scope.Page, request.Format, scope.SourceValue, 0, 0, "rejected", "disk_pressure", startedAt, scope, CancellationToken.None).ConfigureAwait(false);
                return Result<PreparedExport>.Err(AnalyticsErrors.DiskPressure());
            }

            if (!await _exportGate.WaitAsync(TimeSpan.Zero, cancellationToken).ConfigureAwait(false))
            {
                await WriteAuditAsync(operationId, scope.Page, request.Format, scope.SourceValue, 0, 0, "rejected", "export_busy", startedAt, scope, CancellationToken.None).ConfigureAwait(false);
                return Result<PreparedExport>.Err(AnalyticsErrors.ExportBusy());
            }

            acquired = true;
            var leaseResult = await projection.AcquireReadLeaseAsync(cancellationToken).ConfigureAwait(false);
            if (leaseResult.IsError)
            {
                return Result<PreparedExport>.Err(leaseResult.Error);
            }

            using var readLease = leaseResult.Value;
            var fresh = await projection.EnsureFreshAsync(TimeSpan.FromMinutes(5), cancellationToken, readLease).ConfigureAwait(false);
            if (fresh.IsError)
            {
                return Result<PreparedExport>.Err(fresh.Error);
            }

            if (fresh.Value.Lag(startedAt) > TimeSpan.FromMinutes(AnalyticsLimits.StaleProjectionMinutes))
            {
                await WriteAuditAsync(operationId, scope.Page, request.Format, scope.SourceValue, 0, 0, "rejected", "projection_stale", startedAt, scope, CancellationToken.None).ConfigureAwait(false);
                return Result<PreparedExport>.Err(AnalyticsErrors.ProjectionStale());
            }

            var queryResult = ExportQueryCatalog.Build(scope);
            if (queryResult.IsError)
            {
                return Result<PreparedExport>.Err(queryResult.Error);
            }

            var definition = queryResult.Value;
            var parameters = ExportQueryCatalog.AddThresholdParameters(scope, definition);
            var limitedSql = $"SELECT * FROM ({definition.Sql}) AS export_rows LIMIT $export_limit";
            var allParameters = parameters.Append(new AnalyticsParameter("$export_limit", policy.MaximumRows)).ToArray();
            var estimate = await EstimateAsync(limitedSql, allParameters, definition.Columns, cancellationToken, readLease).ConfigureAwait(false);
            if (estimate.IsError)
            {
                return Result<PreparedExport>.Err(estimate.Error);
            }

            if (estimate.Value.Bytes > policy.MaximumBytes)
            {
                return Result<PreparedExport>.Err(AnalyticsErrors.ExportTooLarge());
            }

            Directory.CreateDirectory(_tempDirectory);
            var format = TextNormalization.CanonicalKey(request.Format);
            tempPath = Path.Combine(_tempDirectory, $".{Guid.NewGuid():N}.{format}.tmp");
            activeRegistration = AnalyticsTemporaryFiles.Register(tempPath);
            var fileName = ExportQueryCatalog.SafeFileName(scope.Page, scope.SourceValue, format, startedAt);
            var contentType = format == "parquet" ? "application/vnd.apache.parquet" : "text/csv; charset=utf-8";
            if (format == "parquet")
            {
                var copied = await projection.CopyParquetAsync(limitedSql, allParameters, tempPath, cancellationToken, readLease).ConfigureAwait(false);
                if (copied.IsError)
                {
                    return Result<PreparedExport>.Err(copied.Error);
                }

                var verified = await projection.StreamRowsAsync(
                    "SELECT CAST(COUNT(*) AS BIGINT) FROM read_parquet($path);",
                    [new("$path", tempPath)],
                    (reader, _) =>
                    {
                        if (Convert.ToInt64(reader.GetValue(0), CultureInfo.InvariantCulture) != estimate.Value.Rows)
                        {
                            throw new InvalidDataException("Parquet export row-count verification failed.");
                        }

                        return Task.CompletedTask;
                    }, cancellationToken, readLease).ConfigureAwait(false);
                if (verified.IsError)
                {
                    return Result<PreparedExport>.Err(verified.Error);
                }

                if (verified.Value != 1)
                {
                    return Result<PreparedExport>.Err(AnalyticsErrors.ProjectionUnavailable(
                        "Parquet verification", new InvalidDataException("Parquet verification did not return exactly one aggregate row.")));
                }
            }
            else
            {
                var written = await WriteCsvAsync(limitedSql, allParameters, definition.Columns, tempPath, cancellationToken, readLease).ConfigureAwait(false);
                if (written.IsError)
                {
                    return Result<PreparedExport>.Err(written.Error);
                }

                if (written.Value != estimate.Value.Rows)
                {
                    return Result<PreparedExport>.Err(new DomainError("analytics.export_count_mismatch",
                        "CSV export row count did not match the bounded estimate.", "Export verification failed. No file was returned."));
                }
            }

            var length = new FileInfo(tempPath).Length;
            if (length > policy.MaximumBytes)
            {
                return Result<PreparedExport>.Err(AnalyticsErrors.ExportTooLarge());
            }

            await WriteAuditAsync(operationId, scope.Page, format, scope.SourceValue, estimate.Value.Rows, length, "prepared", null, startedAt, scope, cancellationToken).ConfigureAwait(false);
            ownershipTransferred = true;
            return Result<PreparedExport>.Ok(new PreparedExport(
                tempPath, length, estimate.Value.Rows, fileName, contentType, operationId, _exportGate, activeRegistration!));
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
            InteractionLogger.Fault("ExportService.Prepare", exception);
            await WriteAuditAsync(operationId, null, null, null, 0, 0, "error", "export_failed", startedAt, null, CancellationToken.None).ConfigureAwait(false);
            return Result<PreparedExport>.Err(AnalyticsErrors.ProjectionUnavailable("Bounded export", exception));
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
        IReadOnlyList<string> columns,
        CancellationToken cancellationToken,
        AnalyticsReadLease readLease)
    {
        var byteExpression = string.Join(" + ", columns.Select(column =>
            $"COALESCE(octet_length(encode(CAST(\"{column.Replace("\"", "\"\"")}\" AS VARCHAR))), 0)"));
        var sql = $"""
            SELECT CAST(COUNT(*) AS BIGINT) AS row_count,
                   CAST(COALESCE(SUM({byteExpression}), 0) AS BIGINT) AS byte_count
            FROM ({limitedSql}) AS estimate_rows;
            """;
        var result = await projection.QueryRowsAsync(sql, parameters, 1, cancellationToken, readLease).ConfigureAwait(false);
        return result.Match(
            rows => Result<(long, long)>.Ok((rows[0].Long("row_count"), rows[0].Long("byte_count"))),
            error => Result<(long, long)>.Err(error));
    }

    private async Task<Result<long>> WriteCsvAsync(
        string limitedSql,
        IReadOnlyList<AnalyticsParameter> parameters,
        IReadOnlyList<string> columns,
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
            await writer.WriteRecordAsync(columns.ToArray(), cancellationToken).ConfigureAwait(false);
            long rows = 0;
            var streamed = await projection.StreamRowsAsync(limitedSql, parameters, async (reader, token) =>
            {
                var values = new string?[reader.FieldCount];
                for (var index = 0; index < reader.FieldCount; index++)
                {
                    values[index] = reader.IsDBNull(index) ? null : FormatValue(reader.GetValue(index));
                }

                await writer.WriteRecordAsync(values, token).ConfigureAwait(false);
                rows++;
            }, cancellationToken, readLease).ConfigureAwait(false);
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            return streamed.IsError ? Result<long>.Err(streamed.Error) : Result<long>.Ok(rows);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            InteractionLogger.Fault("ExportService.StreamCsv", exception);
            return Result<long>.Err(AnalyticsErrors.ProjectionUnavailable("CSV export", exception));
        }
    }

    private Task WriteAuditAsync(
        string operationId,
        string? page,
        string? format,
        string? source,
        long rows,
        long bytes,
        string outcome,
        string? errorCode,
        DateTimeOffset startedAt,
        AnalyticsScope? scope,
        CancellationToken cancellationToken) =>
        operationLog.WriteAsync(new AnalyticsOperationRecord(
            operationId, "export", page, format, source, scope?.FromUtc, scope?.ToUtc, scope?.Cohort ?? AnalyticsCohort.All.ToWireString(), rows, bytes,
            outcome, errorCode, startedAt, _timeProvider.GetUtcNow(),
            (long)(_timeProvider.GetUtcNow() - startedAt).TotalMilliseconds), cancellationToken);

    private static string FormatValue(object value) => value switch
    {
        DateTime dateTime => CanonicalTimestamp.FormatUtc(dateTime),
        DateTimeOffset dateTimeOffset => CanonicalTimestamp.FormatUtc(dateTimeOffset),
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        double number => number.ToString("R", CultureInfo.InvariantCulture),
        float number => number.ToString("R", CultureInfo.InvariantCulture),
        Int128 number => number.ToString(CultureInfo.InvariantCulture),
        bool flag => flag ? "true" : "false",
        _ => value.ToString() ?? string.Empty,
    };
}

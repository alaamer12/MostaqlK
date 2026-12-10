using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using DuckDB.NET.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Api;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Security;
using MostaqlK.Admin.Services;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using Xunit;

namespace MostaqlK.Admin.Tests;

public sealed class ExportFaultTests
{
    [Fact]
    public async Task Row_cap_limits_the_streamed_csv_and_releases_the_temp_file()
    {
        using var fixture = new ExportFixture();
        fixture.SeedProject(1, "First synthetic");
        fixture.SeedProject(2, "Second synthetic");
        fixture.SeedProject(3, "Third synthetic");
        var audit = new RecordingAuditService();
        var exports = new CountingExportService(fixture.CreateExport());

        var response = await InvokeExportAsync("economics", "format=csv&source=mostaql&rows=1", exports, audit);

        Assert.Equal((int)HttpStatusCode.OK, response.Response.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(response.Response.Headers["X-Operation-Id"].Single()));
        var csv = Encoding.UTF8.GetString(((MemoryStream)response.Response.Body).ToArray());
        var lines = csv.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Contains("project_key", lines[0], StringComparison.Ordinal);
        Assert.Contains(audit.Outcomes, outcome => outcome == "interactive:attempt:");
        Assert.Contains(audit.Outcomes, outcome => outcome == "system:prepared:");
        fixture.AssertNoTempFiles();
    }

    [Fact]
    public async Task Byte_cap_rejects_the_export_and_the_next_export_recovers()
    {
        using var fixture = new ExportFixture();
        fixture.SeedProject(1, new string('x', 2048));
        var audit = new RecordingAuditService();
        var exports = new CountingExportService(fixture.CreateExport());

        var rejected = await InvokeExportAsync("economics", "format=csv&source=mostaql&maxBytes=1024", exports, audit);

        Assert.Equal((int)HttpStatusCode.RequestEntityTooLarge, rejected.Response.StatusCode);
        Assert.Contains(audit.Outcomes, outcome => outcome == "system:failure:analytics.export_too_large");
        Assert.DoesNotContain(audit.Outcomes, outcome => outcome.Contains("prepared", StringComparison.Ordinal));
        fixture.AssertNoTempFiles();

        var recovered = await InvokeExportAsync("economics", "format=csv&source=mostaql", exports, audit);

        Assert.Equal((int)HttpStatusCode.OK, recovered.Response.StatusCode);
        Assert.True(((MemoryStream)recovered.Response.Body).Length > 0);
        fixture.AssertNoTempFiles();
    }

    [Fact]
    public async Task Cancellation_after_the_first_exported_row_cleans_temp_and_allows_recovery()
    {
        using var fixture = new ExportFixture();
        fixture.SeedProject(1, "Cancellation synthetic one");
        fixture.SeedProject(2, "Cancellation synthetic two");
        var projection = new FaultProjection(fixture.Projection);
        var audit = new RecordingAuditService();
        var exports = new CountingExportService(fixture.CreateExport(projection));
        using var cancellation = new CancellationTokenSource();

        var request = InvokeExportAsync("economics", "format=csv&source=mostaql", exports, audit, cancellation.Token);
        await projection.StreamStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        projection.StreamGate.SetResult();
        await projection.FirstRow.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var tempPath = Assert.Single(Directory.GetFiles(fixture.TempDirectory, "*.tmp"));
        Assert.True(AnalyticsTemporaryFiles.IsActive(tempPath));
        Assert.False(request.IsCompleted);

        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);

        Assert.False(File.Exists(tempPath));
        Assert.False(AnalyticsTemporaryFiles.IsActive(tempPath));
        Assert.DoesNotContain(audit.Outcomes, outcome => outcome.Contains("success", StringComparison.Ordinal));
        fixture.AssertNoTempFiles();

        var recovered = await InvokeExportAsync("economics", "format=csv&source=mostaql", exports, audit);
        Assert.Equal((int)HttpStatusCode.OK, recovered.Response.StatusCode);
        Assert.True(((MemoryStream)recovered.Response.Body).Length > 0);
        fixture.AssertNoTempFiles();
    }

    [Fact]
    public async Task Injected_disk_failure_removes_partial_parquet_and_the_next_export_recovers()
    {
        using var fixture = new ExportFixture();
        fixture.SeedProject(1, "Disk failure synthetic");
        var projection = new FaultProjection(fixture.Projection) { FailParquetCopy = true };
        var audit = new RecordingAuditService();
        var exports = new CountingExportService(fixture.CreateExport(projection));

        var failed = await InvokeExportAsync("economics", "format=parquet&source=mostaql", exports, audit);

        Assert.Equal((int)HttpStatusCode.ServiceUnavailable, failed.Response.StatusCode);
        Assert.NotNull(projection.LastCopyDestination);
        Assert.False(File.Exists(projection.LastCopyDestination));
        Assert.False(AnalyticsTemporaryFiles.IsActive(projection.LastCopyDestination));
        Assert.Contains(audit.Outcomes, outcome => outcome == "system:failure:analytics.projection_unavailable");
        Assert.DoesNotContain(audit.Outcomes, outcome => outcome.Contains("prepared", StringComparison.Ordinal));
        fixture.AssertNoTempFiles();

        projection.FailParquetCopy = false;
        projection.StreamGate.SetResult();
        var recovered = await InvokeExportAsync("economics", "format=csv&source=mostaql", exports, audit);
        Assert.Equal((int)HttpStatusCode.OK, recovered.Response.StatusCode);
        Assert.True(((MemoryStream)recovered.Response.Body).Length > 0);
        fixture.AssertNoTempFiles();
    }

    [Fact]
    public async Task Required_attempt_audit_failure_prevents_export_and_a_later_request_recovers()
    {
        using var fixture = new ExportFixture();
        fixture.SeedProject(1, "Audit failure synthetic");
        var audit = new RecordingAuditService { FailInteractive = true };
        var exports = new CountingExportService(fixture.CreateExport());

        var failed = await InvokeExportAsync("economics", "format=csv&source=mostaql", exports, audit);

        Assert.Equal((int)HttpStatusCode.InternalServerError, failed.Response.StatusCode);
        Assert.Equal(0, exports.PrepareCalls);
        Assert.Empty(audit.Outcomes);
        fixture.AssertNoTempFiles();

        audit.FailInteractive = false;
        var recovered = await InvokeExportAsync("economics", "format=csv&source=mostaql", exports, audit);
        Assert.Equal((int)HttpStatusCode.OK, recovered.Response.StatusCode);
        Assert.True(((MemoryStream)recovered.Response.Body).Length > 0);
        Assert.Equal(1, exports.PrepareCalls);
        fixture.AssertNoTempFiles();
    }

    [Fact]
    public async Task Duplicate_reserved_query_parameters_are_rejected_before_export()
    {
        using var fixture = new ExportFixture();
        fixture.SeedProject(1, "Duplicate parameter synthetic");
        var audit = new RecordingAuditService();
        var exports = new CountingExportService(fixture.CreateExport());

        var response = await InvokeExportAsync("economics", "format=csv&format=parquet&source=mostaql", exports, audit);

        Assert.Equal((int)HttpStatusCode.BadRequest, response.Response.StatusCode);
        Assert.Equal(0, exports.PrepareCalls);
        Assert.Empty(audit.Outcomes);
        fixture.AssertNoTempFiles();
    }

    [Theory]
    [InlineData("format=csv&source=mostaql&rows=1&rows=2")]
    [InlineData("format=csv&source=mostaql&source=nafezly")]
    public async Task Duplicate_limit_and_source_parameters_are_rejected_before_export(string query)
    {
        using var fixture = new ExportFixture();
        fixture.SeedProject(1, "Duplicate reserved parameter synthetic");
        var audit = new RecordingAuditService();
        var exports = new CountingExportService(fixture.CreateExport());
        var response = await InvokeExportAsync("economics", query, exports, audit);

        Assert.Equal((int)HttpStatusCode.BadRequest, response.Response.StatusCode);
        Assert.Equal(0, exports.PrepareCalls);
        Assert.Empty(audit.Outcomes);
        fixture.AssertNoTempFiles();
    }

    [Fact]
    public async Task Duplicate_filter_parameters_are_rejected_before_export()
    {
        using var fixture = new ExportFixture();
        fixture.SeedProject(1, "Duplicate filter synthetic");
        var audit = new RecordingAuditService();
        var exports = new CountingExportService(fixture.CreateExport());

        var response = await InvokeExportAsync("economics", "format=csv&source=mostaql&skill=dotnet&skill=csharp", exports, audit);

        Assert.Equal((int)HttpStatusCode.BadRequest, response.Response.StatusCode);
        Assert.Equal(0, exports.PrepareCalls);
        Assert.Empty(audit.Outcomes);
        fixture.AssertNoTempFiles();
    }

    private static async Task<DefaultHttpContext> InvokeExportAsync(
        string page,
        string query,
        IExportService exports,
        IAdminAuditService audit,
        CancellationToken cancellationToken = default)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = "GET";
        context.Request.Path = $"/api/v1/exports/{page}";
        context.Request.QueryString = new QueryString("?" + query);
        context.RequestAborted = cancellationToken;
        context.Response.Body = new MemoryStream();
        var handler = typeof(DashboardEndpoints).GetMethod("HandleExportAsync", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("Export endpoint handler was not found.");
        var resultTask = (Task<IResult>)handler.Invoke(null, [page, context, exports, audit, cancellationToken])!;
        var result = await resultTask;
        await result.ExecuteAsync(context);
        context.Response.Body.Position = 0;
        return context;
    }

    private sealed class RecordingAuditService : IAdminAuditService
    {
        public ConcurrentQueue<string> Outcomes { get; } = new();
        public bool FailInteractive { get; set; }

        public Task RecordAsync(
            string action,
            string target,
            string outcome,
            string? errorCode = null,
            object? payload = null,
            CancellationToken cancellationToken = default)
        {
            if (FailInteractive)
            {
                throw new IOException("Synthetic audit failure.");
            }

            Outcomes.Enqueue($"interactive:{outcome}:{errorCode}");
            return Task.CompletedTask;
        }

        public Task RecordSystemAsync(
            string action,
            string target,
            string outcome,
            string? errorCode = null,
            object? payload = null,
            CancellationToken cancellationToken = default)
        {
            Outcomes.Enqueue($"system:{outcome}:{errorCode}");
            return Task.CompletedTask;
        }
    }

    private sealed class CountingExportService(IStreamingExportService inner) : IStreamingExportService
    {
        private int _prepareCalls;
        public int PrepareCalls => Volatile.Read(ref _prepareCalls);
        public Task<Result<ExportFile>> ExportAsync(ExportRequest request, CancellationToken cancellationToken = default) =>
            inner.ExportAsync(request, cancellationToken);
        public Task<Result<PreparedExport>> PrepareAsync(
            ExportRequest request,
            ExportPolicy policy,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _prepareCalls);
            return inner.PrepareAsync(request, policy, cancellationToken);
        }
    }

    private sealed class ExportFixture : IDisposable
    {
        private readonly AdminOptions _options;
        private readonly SqliteConnectionFactory _sqlite;
        private readonly SourceRegistry _registry;
        private readonly AnalyticsResourceProbe _resources;
        private readonly AnalyticsOperationLog _log;

        public ExportFixture()
        {
            Root = Path.Combine(Path.GetTempPath(), "mostaqlk-export-fault-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            _options = new AdminOptions { DataRoot = Root };
            _sqlite = new SqliteConnectionFactory(_options.LiveDatabasePath);
            _registry = new SourceRegistry([MostaqlSource.Instance]);
            _resources = new AnalyticsResourceProbe(Root);
            _log = new AnalyticsOperationLog(Root);
            Projection = new DuckDbAnalyticsProjection(_sqlite, _options, _log, _resources);
        }

        public string Root { get; }
        public string TempDirectory => Path.Combine(Root, "tmp", "exports");
        public DuckDbAnalyticsProjection Projection { get; }

        public ExportService CreateExport(IAnalyticsProjection? projection = null) =>
            new(projection ?? Projection, _registry, _options, _resources, _log);

        public void SeedProject(long siteProjectId, string title)
        {
            var internalId = _registry.ToInternalId(new SourceProjectId(SourceId.Mostaql, siteProjectId));
            var discoveredAt = DateTimeOffset.UtcNow.AddHours(-1);
            using var connection = _sqlite.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO projects
                    (project_id, source_id, site_project_id, title, url, publish_time_number, publish_time_text,
                     proposal_count, proposal_count_text, description, budget, delivery_days, project_status,
                     enrichment_status, discovered_at, enriched_at)
                VALUES
                    ($id, 'mostaql', $site_id, $title, $url, 5, '5 minutes ago', 4, '4 offers',
                     'Synthetic brief with enough words for a deterministic analytics test and no personal data.',
                     '100', 7, 'Open', 'Enriched', $discovered, $enriched);
                """;
            command.Parameters.AddWithValue("$id", internalId);
            command.Parameters.AddWithValue("$site_id", siteProjectId);
            command.Parameters.AddWithValue("$title", title);
            command.Parameters.AddWithValue("$url", $"https://example.invalid/{siteProjectId}");
            command.Parameters.AddWithValue("$discovered", discoveredAt.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$enriched", discoveredAt.AddMinutes(1).ToString("O", CultureInfo.InvariantCulture));
            command.ExecuteNonQuery();
        }

        public void AssertNoTempFiles()
        {
            if (Directory.Exists(TempDirectory))
            {
                Assert.Empty(Directory.GetFiles(TempDirectory, "*.tmp"));
            }
        }

        public void Dispose()
        {
            Projection.Dispose();
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // A failed native handle release must not mask the test's actual assertion.
            }
        }
    }

    private sealed class FaultProjection(IAnalyticsProjection inner) : IAnalyticsProjection
    {
        public TaskCompletionSource StreamStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource StreamGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource FirstRow { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool FailParquetCopy { get; set; }
        public string? LastCopyDestination { get; private set; }

        public Task<Result<AnalyticsReadLease>> AcquireReadLeaseAsync(CancellationToken cancellationToken = default) =>
            inner.AcquireReadLeaseAsync(cancellationToken);
        public Task<Result<ProjectionStatus>> EnsureFreshAsync(
            TimeSpan maximumAge,
            CancellationToken cancellationToken = default,
            AnalyticsReadLease? readLease = null) =>
            inner.EnsureFreshAsync(maximumAge, cancellationToken, readLease);
        public Task<Result<ProjectionStatus>> RefreshAsync(CancellationToken cancellationToken = default, bool rebuild = false) =>
            inner.RefreshAsync(cancellationToken, rebuild);
        public Task<Result<ProjectionStatus>> GetStatusAsync(CancellationToken cancellationToken = default) =>
            inner.GetStatusAsync(cancellationToken);
        public Task<Result<IReadOnlyList<AnalyticsRow>>> QueryRowsAsync(
            string sql,
            IReadOnlyList<AnalyticsParameter> parameters,
            int maximumRows,
            CancellationToken cancellationToken = default,
            AnalyticsReadLease? readLease = null) =>
            inner.QueryRowsAsync(sql, parameters, maximumRows, cancellationToken, readLease);

        public async Task<Result<long>> StreamRowsAsync(
            string sql,
            IReadOnlyList<AnalyticsParameter> parameters,
            Func<DuckDBDataReader, CancellationToken, Task> consume,
            CancellationToken cancellationToken = default,
            AnalyticsReadLease? readLease = null)
        {
            if (!sql.StartsWith("SELECT * FROM (", StringComparison.Ordinal))
            {
                return await inner.StreamRowsAsync(sql, parameters, consume, cancellationToken, readLease);
            }

            StreamStarted.TrySetResult();
            await StreamGate.Task.WaitAsync(cancellationToken);
            return await inner.StreamRowsAsync(sql, parameters, async (reader, token) =>
            {
                FirstRow.TrySetResult();
                await consume(reader, token);
            }, cancellationToken, readLease);
        }

        public async Task<Result<bool>> CopyParquetAsync(
            string selectSql,
            IReadOnlyList<AnalyticsParameter> parameters,
            string destinationPath,
            CancellationToken cancellationToken = default,
            AnalyticsReadLease? readLease = null)
        {
            if (!FailParquetCopy)
            {
                return await inner.CopyParquetAsync(selectSql, parameters, destinationPath, cancellationToken, readLease);
            }

            LastCopyDestination = destinationPath;
            await File.WriteAllTextAsync(destinationPath, "partial parquet", cancellationToken);
            throw new IOException("Synthetic disk-full failure.");
        }

        public Task<Result<bool>> RebuildAsync(CancellationToken cancellationToken = default) => inner.RebuildAsync(cancellationToken);
        public Task<Result<bool>> ArchiveAsync(CancellationToken cancellationToken = default) => inner.ArchiveAsync(cancellationToken);
        public Task<Result<bool>> MaintainAsync(CancellationToken cancellationToken = default) => inner.MaintainAsync(cancellationToken);
        public Task<Result<bool>> RefreshRollupsAsync(CancellationToken cancellationToken = default) => inner.RefreshRollupsAsync(cancellationToken);
        public Task<Result<bool>> CheckHealthAsync(CancellationToken cancellationToken = default) => inner.CheckHealthAsync(cancellationToken);
    }
}

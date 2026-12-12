using System.Globalization;
using System.Text;
using DuckDB.NET.Data;
using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Services;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

public sealed class AnalyticsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mostaqlk-analytics-" + Guid.NewGuid().ToString("N"));
    private readonly AdminOptions _options;
    private readonly SqliteConnectionFactory _sqliteFactory;
    private readonly SourceRegistry _registry;
    private readonly MutableTimeProvider _clock = new(new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.Zero));
    private readonly DuckDbAnalyticsProjection _projection;
    private readonly DashboardQueryService _dashboard;
    private readonly ExportService _exports;

    public AnalyticsTests()
    {
        Directory.CreateDirectory(_root);
        _options = new AdminOptions { DataRoot = _root };
        _sqliteFactory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(_options.LiveDatabasePath)));
        _registry = new SourceRegistry([MostaqlSource.Instance, NafezlySource.Instance]);
        var log = new AnalyticsOperationLog(FilePathBrand.From(PlainString.From(_root)));
        var resources = new AnalyticsResourceProbe(FilePathBrand.From(PlainString.From(_root)));
        _projection = new DuckDbAnalyticsProjection(_sqliteFactory, _options, log, resources, _clock);
        _dashboard = new DashboardQueryService(_projection, _registry, resources, log, _clock);
        _exports = new ExportService(_projection, _registry, _options, resources, log, _clock);
    }

    [Fact]
    public async Task Empty_database_returns_honest_zero_sample_envelope()
    {
        var result = await _dashboard.QueryAsync(new DashboardQuery(AdminPageKey.Overview));

        Assert.True(result.IsOk.Value, result.IsError.Value ? $"{result.Error} Cause: {result.Error.Cause}" : null);
        var envelope = result.Value;
        Assert.Equal(0, envelope.SampleCount.Value);
        Assert.Equal(EnvelopeStatus.Empty, envelope.Status);
        Assert.Equal(TimeSpan.Zero, envelope.ProjectionLag);
        Assert.Equal("n/a", envelope.Currency.Value);
        Assert.Contains(envelope.Warnings, warning => warning.Value.Contains("first observation", StringComparison.Ordinal));
        Assert.All(envelope.Data.Cards, card => Assert.NotNull(card.Definition));
        var projects = Assert.Single(envelope.Data.Cards, card => string.Equals(card.Key.Value, "projects", StringComparison.Ordinal));
        Assert.Equal("0", projects.Value.Value);
        Assert.NotNull(envelope.Data.Table);
        Assert.Contains(envelope.Data.Table.Columns, column => string.Equals(column.Key.Value, "source", StringComparison.Ordinal));
        Assert.Contains(envelope.Data.Table.Columns, column => string.Equals(column.Key.Value, "projects", StringComparison.Ordinal));
        Assert.Empty(envelope.Data.Table.Rows);
    }

    [Fact]
    public async Task EnsureFresh_refreshes_immediately_when_source_watermark_advances()
    {
        var empty = await _projection.EnsureFreshAsync(TimeSpan.FromMinutes(5));
        Assert.True(empty.IsOk.Value, empty.IsError.Value ? empty.Error.ToString() : null);
        Assert.Equal(0L, empty.Value.ProjectedProjects.Value);

        SeedProject(SourceId.Mostaql, 57, "Watermark synthetic", "100");
        using (var sqlite = _sqliteFactory.CreateConnection())
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = "UPDATE projects SET enriched_at = NULL WHERE source_id = 'mostaql' AND site_project_id = 57;";
            command.ExecuteNonQuery();
        }

        var refreshed = await _projection.EnsureFreshAsync(TimeSpan.FromMinutes(5));
        Assert.True(refreshed.IsOk.Value, refreshed.IsError.Value ? refreshed.Error.ToString() : null);
        Assert.Equal(1L, refreshed.Value.ProjectedProjects.Value);
    }

    [Theory]
    [InlineData("overview")]
    [InlineData("lifecycle")]
    [InlineData("economics")]
    [InlineData("skills")]
    [InlineData("clients")]
    [InlineData("freelancers")]
    [InlineData("timing")]
    [InlineData("content")]
    [InlineData("scoring")]
    [InlineData("telemetry")]
    [InlineData("settings")]
    public async Task Every_admin_page_returns_a_complete_empty_envelope(string page) // boundary: xUnit MemberData supplies raw literals
    {
        var result = await _dashboard.QueryAsync(new DashboardQuery(AdminPageKey.From(PlainString.From(page))));

        Assert.True(result.IsOk.Value, result.IsError.Value ? $"{result.Error} Cause: {result.Error.Cause}" : null);
        Assert.NotNull(result.Value.Data);
        Assert.Equal(0, result.Value.SampleCount.Value);
        Assert.NotEmpty(result.Value.Definition.Value);
        if (!string.Equals(page, "settings", StringComparison.Ordinal))
        {
            Assert.NotEmpty(result.Value.Warnings);
        }
        Assert.NotEqual("error", result.Value.Status.ToWire().Value, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("overview", "ok")]
    [InlineData("lifecycle", "ok")]
    [InlineData("economics", "ok")]
    [InlineData("skills", "ok")]
    [InlineData("clients", "ok")]
    [InlineData("freelancers", "ok")]
    [InlineData("timing", "ok")]
    [InlineData("content", "ok")]
    [InlineData("scoring", "ok")]
    [InlineData("telemetry", "ok")]
    [InlineData("settings", "ok")]
    public async Task Every_admin_page_returns_populated_terminal_cards_series_or_table_rows(string page, string expectedStatus) // boundary: xUnit MemberData supplies raw literals
    {
        await SeedPopulatedFixtureAsync();

        var result = await _dashboard.QueryAsync(new DashboardQuery(
            AdminPageKey.From(PlainString.From(page)),
string.Equals(page, "settings", StringComparison.Ordinal) ? null : SourceId.Mostaql));

        Assert.True(result.IsOk.Value, result.IsError.Value ? $"{result.Error} Cause: {result.Error.Cause}" : null);
        var envelope = result.Value;
        Assert.Equal(expectedStatus, envelope.Status.ToWire().Value);
        Assert.NotEmpty(envelope.Definition.Value);
        Assert.NotEmpty(envelope.Data.Cards);
        Assert.NotNull(envelope.Data.Table);
        Assert.NotEmpty(envelope.Data.Table.Rows);
        Assert.Contains(envelope.Data.Cards, card =>
            !string.IsNullOrWhiteSpace(card.Value.Value)
            && !string.Equals(card.Value.Value, "—"
, StringComparison.Ordinal) && !string.Equals(card.Value.Value, "0"
, StringComparison.Ordinal) && !card.Value.Value.StartsWith("0.0%", StringComparison.Ordinal));

        if (page is "overview" or "lifecycle" or "economics" or "freelancers" or "timing" or "telemetry" or "settings")
        {
            Assert.Contains(envelope.Data.Series, series => series.Points.Any(point => point.Value is { Value: > 0 }));
        }

        if (page is "skills" or "content")
        {
            Assert.NotEmpty(envelope.Data.Categories);
        }

        if (page is "clients" or "freelancers")
        {
            Assert.NotEmpty(envelope.Data.Insights);
        }

        if (string.Equals(page, "settings", StringComparison.Ordinal))
        {
            Assert.Equal(9, envelope.Data.Table.Rows.Count);
        }
    }

    [Fact]
    public async Task Freelancers_page_returns_unavailable_when_no_bidders_are_recorded()
    {
        _ = new AdminIngestionStore(_sqliteFactory, _registry);
        SeedProject(SourceId.Mostaql, 99, "Project without bidders", "200", "AI / LLM & RAG");
        var refreshed = await _projection.RefreshAsync();
        Assert.True(refreshed.IsOk.Value, refreshed.IsError.Value ? refreshed.Error.ToString() : null);

        var result = await _dashboard.QueryAsync(new DashboardQuery(AdminPageKey.Freelancers, SourceId.Mostaql));
        Assert.True(result.IsOk.Value);
        var envelope = result.Value;
        Assert.Equal(EnvelopeStatus.Unavailable, envelope.Status);
        Assert.Equal(0, envelope.SampleCount.Value);
        Assert.Empty(envelope.Data.Table!.Rows);
        var unavailable = Assert.Single(envelope.Data.Cards, card => string.Equals(card.Key.Value, "bidder_sample", StringComparison.Ordinal));
        Assert.Equal("—", unavailable.Value.Value);
    }

    [Fact]
    public async Task Telemetry_counts_real_admin_work_items()
    {
        _ = new AdminIngestionStore(_sqliteFactory, _registry);
        SeedProject(SourceId.Mostaql, 55, "Backlog synthetic", "100");
        SeedProject(SourceId.Mostaql, 56, "Failed backlog synthetic", "100");
        using var sqlite = _sqliteFactory.CreateConnection();
        using var command = sqlite.CreateCommand();
        command.CommandText = """
            INSERT INTO admin_project_state (source_id, site_project_id, first_observed_at_utc)
            VALUES
                ('mostaql', 55, '2026-11-28T10:00:00Z'),
                ('mostaql', 56, '2026-11-28T10:00:00Z');
            INSERT INTO admin_work_items
                (source_id, site_project_id, kind, status, lane, due_at_utc, created_at_utc)
            VALUES
                ('mostaql', 55, 'enrichment', 'pending', 1, '2026-11-28T10:00:00Z', '2026-11-28T10:00:00Z'),
                ('mostaql', 55, 'lifecycle', 'retryable', 2, '2026-11-28T10:00:00Z', '2026-11-28T10:00:00Z');
            INSERT INTO admin_work_items
                (source_id, site_project_id, kind, status, lane, due_at_utc, created_at_utc)
            SELECT 'mostaql', 56, 'enrichment', 'failed', 1, '2026-11-28T10:00:00Z', '2026-11-28T10:00:00Z';
            """;
        command.ExecuteNonQuery();

        var refreshed = await _projection.RefreshAsync();
        Assert.True(refreshed.IsOk.Value, refreshed.IsError.Value ? $"{refreshed.Error} Cause: {refreshed.Error.Cause}" : null);
        var result = await _dashboard.QueryAsync(new DashboardQuery(AdminPageKey.Telemetry, SourceId.Mostaql));
        Assert.True(result.IsOk.Value, result.IsError.Value ? result.Error.ToString() : null);
        Assert.Equal("2", Assert.Single(result.Value.Data.Cards, card => string.Equals(card.Key.Value, "pending_backlog", StringComparison.Ordinal)).Value.Value);
        Assert.Equal("1", Assert.Single(result.Value.Data.Cards, card => string.Equals(card.Key.Value, "failed_backlog", StringComparison.Ordinal)).Value.Value);
    }

    [Fact]
    public async Task Same_site_project_id_stays_source_scoped()
    {
        SeedProject(SourceId.Mostaql, 7, "Mostaql synthetic", "100 $");
        SeedProject(SourceId.From(PlainString.From("nafezly")), 7, "Nafezly synthetic", "20 $");

        var mostaql = await _dashboard.QueryAsync(new DashboardQuery(AdminPageKey.Overview, SourceId.Mostaql));
        var nafezly = await _dashboard.QueryAsync(new DashboardQuery(AdminPageKey.Overview, SourceId.From(PlainString.From("nafezly"))));

        Assert.True(mostaql.IsOk.Value);
        Assert.True(nafezly.IsOk.Value);
        Assert.Equal(1, mostaql.Value.SampleCount.Value);
        Assert.Equal(1, nafezly.Value.SampleCount.Value);
        Assert.Equal("mostaql", mostaql.Value.Source?.Value);
        Assert.Equal("$", mostaql.Value.Currency.Value);
        Assert.Equal("$", nafezly.Value.Currency.Value);
        Assert.Single(mostaql.Value.Data.Table!.Rows);
        Assert.Single(nafezly.Value.Data.Table!.Rows);
        Assert.DoesNotContain(mostaql.Value.Data.Table.Rows, row => string.Equals(row.Values[NonEmptyString.From(PlainString.From("source"))]?.Value, "Nafezly", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Projection_is_idempotent_and_watermark_advances_only_on_success()
    {
        SeedProject(SourceId.Mostaql, 11, "First", "100");
        var first = await _projection.RefreshAsync();
        var second = await _projection.RefreshAsync();

        Assert.True(first.IsOk.Value);
        Assert.True(second.IsOk.Value);
        Assert.Equal(1, await ObservationCountAsync());
        Assert.Equal(1L, second.Value.ProjectedProjects.Value);
        Assert.NotNull(second.Value.SourceWatermarkUtc);

        var noOp = await _projection.RefreshAsync();
        Assert.True(noOp.IsOk.Value, noOp.IsError.Value ? noOp.Error.ToString() : null);
        Assert.Equal(second.Value.LastSuccessUtc, noOp.Value.LastSuccessUtc);

        using (var sqlite = _sqliteFactory.CreateConnection())
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = "UPDATE projects SET title = 'Changed' WHERE source_id = 'mostaql' AND site_project_id = 11;";
            command.ExecuteNonQuery();
        }

        var third = await _projection.RefreshAsync();
        Assert.True(third.IsOk.Value);
        Assert.Equal(2, await ObservationCountAsync());
    }

    [Fact]
    public async Task Rebuild_preserves_authoritative_snapshot_history_event_ids_and_observation_times()
    {
        _ = new AdminIngestionStore(_sqliteFactory, _registry);
        SeedProject(SourceId.Mostaql, 14, "Historical synthetic", "150", discoveredAt: _clock.GetUtcNow().AddDays(-30));
        var firstObservedAt = _clock.GetUtcNow().AddDays(-10);
        var secondObservedAt = _clock.GetUtcNow().AddDays(-5);
        SeedSnapshot(SourceId.Mostaql, 14, firstObservedAt, "Open", 1, "snapshot-hash-1");
        SeedSnapshot(SourceId.Mostaql, 14, secondObservedAt, "InProgress", 7, "snapshot-hash-2");

        var refreshed = await _projection.RefreshAsync();
        Assert.True(refreshed.IsOk.Value, refreshed.IsError.Value ? refreshed.Error.ToString() : null);
        var before = await ReadObservationHistoryAsync(_projection);

        var rebuilt = await _projection.RebuildAsync();
        Assert.True(rebuilt.IsOk.Value, rebuilt.IsError.Value ? rebuilt.Error.ToString() : null);
        var after = await ReadObservationHistoryAsync(_projection);

        Assert.Equal(new[] { "snapshot:1", "snapshot:2" }, before.Select(row => row.EventId), StringComparer.Ordinal);
        Assert.Equal(new[] { firstObservedAt.UtcDateTime, secondObservedAt.UtcDateTime }, before.Select(row => row.ObservedAtUtc));
        Assert.Equal(new[] { 1, 7 }, before.Select(row => row.ProposalCount));
        Assert.Equal(before.Select(row => (row.EventId, row.ObservedAtUtc, row.ProposalCount)),
            after.Select(row => (row.EventId, row.ObservedAtUtc, row.ProposalCount)));
    }

    [Fact]
    public async Task EnsureFresh_does_not_repeat_refresh_for_sub_microsecond_watermarks()
    {
        var preciseTime = new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero).AddTicks(1_234_567);
        SeedProject(SourceId.Mostaql, 15, "Precise watermark synthetic", "100", discoveredAt: preciseTime);

        var first = await _projection.EnsureFreshAsync(TimeSpan.FromMinutes(5));
        Assert.True(first.IsOk.Value, first.IsError.Value ? first.Error.ToString() : null);
        var firstSuccess = first.Value.LastSuccessUtc;
        Assert.NotNull(firstSuccess);

        _clock.UtcNow = UtcInstant.From(_clock.UtcNow.Value.AddSeconds(1));
        var second = await _projection.EnsureFreshAsync(TimeSpan.FromMinutes(5));

        Assert.True(second.IsOk.Value, second.IsError.Value ? second.Error.ToString() : null);
        Assert.Equal(firstSuccess, second.Value.LastSuccessUtc);
    }

    [Fact]
    public async Task EnsureFresh_detects_multi_source_backfill_with_an_older_timestamp()
    {
        SeedProject(SourceId.Mostaql, 16, "Mostaql recent synthetic", "100", discoveredAt: _clock.GetUtcNow().AddHours(-1));
        SeedProject(SourceId.From(PlainString.From("nafezly")), 17, "Nafezly recent synthetic", "20 $", discoveredAt: _clock.GetUtcNow().AddHours(-2));
        var first = await _projection.EnsureFreshAsync(TimeSpan.FromMinutes(5));
        Assert.True(first.IsOk.Value);
        Assert.Equal(2L, first.Value.ProjectedProjects.Value);

        _clock.UtcNow = UtcInstant.From(_clock.UtcNow.Value.AddSeconds(1));
        SeedProject(SourceId.From(PlainString.From("nafezly")), 18, "Nafezly backfill synthetic", "30 $", discoveredAt: _clock.GetUtcNow().AddHours(-10));
        var second = await _projection.EnsureFreshAsync(TimeSpan.FromMinutes(5));
        Assert.True(second.IsOk.Value, second.IsError.Value ? second.Error.ToString() : null);
        Assert.Equal(3L, second.Value.ProjectedProjects.Value);
        Assert.True(second.Value.LastSuccessUtc!.Value.Primitive.Value > first.Value.LastSuccessUtc!.Value.Primitive.Value);

        _clock.UtcNow = UtcInstant.From(_clock.UtcNow.Value.AddSeconds(1));
        var third = await _projection.EnsureFreshAsync(TimeSpan.FromMinutes(5));
        Assert.True(third.IsOk.Value);
        Assert.Equal(second.Value.LastSuccessUtc, third.Value.LastSuccessUtc);
    }

    [Fact]
    public async Task Corrupt_older_archive_fails_closed_and_restores_live_observations()
    {
        _ = new AdminIngestionStore(_sqliteFactory, _registry);
        SeedProject(SourceId.Mostaql, 41, "July archive synthetic", "300",
            discoveredAt: new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero));
        SeedProject(SourceId.Mostaql, 42, "August archive synthetic", "400",
            discoveredAt: new DateTimeOffset(2026, 8, 15, 12, 0, 0, TimeSpan.Zero));
        SeedSnapshot(SourceId.Mostaql, 41, new DateTimeOffset(2026, 7, 15, 12, 0, 0, TimeSpan.Zero), "Open", 4, "archive-41");
        SeedSnapshot(SourceId.Mostaql, 42, new DateTimeOffset(2026, 8, 15, 12, 0, 0, TimeSpan.Zero), "Open", 4, "archive-42");
        var refreshed = await _projection.RefreshAsync();
        Assert.True(refreshed.IsOk.Value);
        var archived = await _projection.ArchiveAsync();
        Assert.True(archived.IsOk.Value, archived.IsError.Value ? archived.Error.ToString() : null);
        Assert.Equal(2, (await _projection.GetStatusAsync()).Value.ArchivePartitions.Value);

        var olderPartition = Path.Combine(_options.ArchiveDirectory, "observations_2026_07.parquet");
        Assert.True(File.Exists(olderPartition));
        await File.WriteAllBytesAsync(olderPartition, new byte[] { 0x50, 0x41, 0x52, 0x31 });

        _projection.Dispose();
        var reopened = new DuckDbAnalyticsProjection(
            _sqliteFactory, _options, new AnalyticsOperationLog(FilePathBrand.From(PlainString.From(_root))), new AnalyticsResourceProbe(FilePathBrand.From(PlainString.From(_root))), _clock);
        using var reopenedOwnership = reopened;
        var recovered = await reopened.EnsureFreshAsync(TimeSpan.FromMinutes(5));

        Assert.True(recovered.IsOk.Value, recovered.IsError.Value ? $"{recovered.Error} Cause: {recovered.Error.Cause}" : null);
        Assert.Equal(FailureCode.From(PlainString.From("archive_manifest_invalid")), recovered.Value.LastErrorCode);
        Assert.Equal(0, recovered.Value.ArchivePartitions.Value);
        var observations = await reopened.QueryRowsAsync(
            NonEmptyString.From(PlainString.From("SELECT CAST(COUNT(*) AS BIGINT) AS count FROM analytics_observations;")), [], PositiveInt.From(PlainInt.From(1)));
        Assert.True(observations.IsOk.Value, observations.IsError.Value ? observations.Error.ToString() : null);
        Assert.Equal(2, observations.Value[0].Long(NonEmptyString.From(PlainString.From("count"))).Value);
    }

    [Fact]
    public async Task Read_lease_blocks_projection_maintenance_until_the_operation_releases_it()
    {
        SeedProject(SourceId.Mostaql, 43, "Lease synthetic", "100");
        var leaseResult = await _projection.AcquireReadLeaseAsync();
        Assert.True(leaseResult.IsOk.Value, leaseResult.IsError.Value ? leaseResult.Error.ToString() : null);
        var lease = leaseResult.Value;

        var refresh = _projection.RefreshAsync();
        Assert.False(refresh.IsCompleted);

        lease.Dispose();
        var refreshed = await refresh;
        Assert.True(refreshed.IsOk.Value, refreshed.IsError.Value ? refreshed.Error.ToString() : null);
    }

    [Fact]
    public async Task Dashboard_and_export_keep_one_read_lease_across_all_operation_queries()
    {
        SeedProject(SourceId.Mostaql, 44, "Operation lease synthetic", "100");
        var dashboardTracking = new LeaseTrackingProjection(_projection);
        var dashboard = new DashboardQueryService(
            dashboardTracking, _registry, new AnalyticsResourceProbe(FilePathBrand.From(PlainString.From(_root))), new AnalyticsOperationLog(FilePathBrand.From(PlainString.From(_root))), _clock);
        var dashboardResult = await dashboard.QueryAsync(new DashboardQuery(AdminPageKey.Overview, SourceId.Mostaql));

        Assert.True(dashboardResult.IsOk.Value, dashboardResult.IsError.Value ? dashboardResult.Error.ToString() : null);
        Assert.Equal(1, dashboardTracking.LeaseAcquisitions.Value);
        Assert.True(dashboardTracking.QueryCalls.Value >= 2);
        Assert.True(dashboardTracking.AllReadsUsedOperationLease.Value);

        var exportTracking = new LeaseTrackingProjection(_projection);
        var exports = new ExportService(
            exportTracking, _registry, _options, new AnalyticsResourceProbe(FilePathBrand.From(PlainString.From(_root))), new AnalyticsOperationLog(FilePathBrand.From(PlainString.From(_root))), _clock);
        var exportResult = await exports.PrepareAsync(
            new ExportRequest(AdminPageKey.Economics, ExportFormat.Csv, SourceId.Mostaql),
            new ExportPolicy(PositiveInt.From(PlainInt.From(100)), PositiveLong.From(PlainLong.From(AnalyticsLimits.MaxExportBytes))));

        Assert.True(exportResult.IsOk.Value, exportResult.IsError.Value ? exportResult.Error.ToString() : null);
        using var prepared = exportResult.Value;
        Assert.Equal(1, exportTracking.LeaseAcquisitions.Value);
        Assert.True(exportTracking.QueryCalls.Value >= 2);
        Assert.True(exportTracking.AllReadsUsedOperationLease.Value);
    }

    [Fact]
    public async Task Economics_query_computes_real_budget_midpoint_aggregate()
    {
        for (var index = 0; index < 10; index++)
        {
            SeedProject(SourceId.Mostaql, 100 + index, $"Synthetic {index}", (100 + index * 10).ToString(CultureInfo.InvariantCulture), "dotnet");
        }

        var result = await _dashboard.QueryAsync(new DashboardQuery(AdminPageKey.Economics, SourceId.Mostaql));

        Assert.True(result.IsOk.Value, result.IsError.Value ? $"{result.Error} Cause: {result.Error.Cause}" : null);
        Assert.Equal(10, result.Value.SampleCount.Value);
        var gmv = Assert.Single(result.Value.Data.Cards, card => string.Equals(card.Key.Value, "estimated_gmv_mostaql", StringComparison.Ordinal));
        Assert.Contains("1,450", gmv.Value.Value, StringComparison.Ordinal);
        Assert.Contains("$", gmv.Value.Value, StringComparison.Ordinal);
        Assert.Contains("never realized", gmv.Definition?.Value, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Invalid_export_requests_fail_before_creating_files()
    {
        SeedProject(SourceId.Mostaql, 1, "Synthetic", "100");
        Assert.Throws<ArgumentException>(() => AdminPageKey.From(PlainString.From("not-a-page")));
        Assert.Throws<ArgumentException>(() => FilterKey.From(PlainString.From("unknown")));
        var requests = new[]
        {
            new ExportRequest(AdminPageKey.Overview, (ExportFormat)999),
            new ExportRequest(AdminPageKey.Overview, ExportFormat.Csv, SourceId.From(PlainString.From("not-a-source"))),
            new ExportRequest(AdminPageKey.Overview, ExportFormat.Csv, SourceId.Mostaql, UtcTimestamp.From(UtcInstant.From(_clock.GetUtcNow().AddDays(-1))), UtcTimestamp.From(UtcInstant.From(_clock.GetUtcNow().AddDays(-2)))),
        };

        foreach (var request in requests)
        {
            var result = await _exports.ExportAsync(request);
            Assert.True(result.IsError.Value, $"Request {request.Page}/{request.Format} unexpectedly succeeded.");
            Assert.StartsWith("analytics.invalid_", result.Error.Code.Value, StringComparison.Ordinal);
        }

        var exportDirectory = Path.Combine(_root, "tmp", "exports");
        Assert.False(Directory.Exists(exportDirectory) && Directory.EnumerateFiles(exportDirectory).Any());
    }

    [Fact]
    public async Task Csv_export_contains_real_header_and_escapes_spreadsheet_formulas()
    {
        SeedProject(SourceId.Mostaql, 5, "=HYPERLINK(\"https://example.invalid\")", "125");

        var result = await _exports.ExportAsync(new ExportRequest(AdminPageKey.Economics, ExportFormat.Csv, SourceId.Mostaql));

        Assert.True(result.IsOk.Value, result.IsError.Value ? $"{result.Error} Cause: {result.Error.Cause}" : null);
        Assert.Equal("text/csv; charset=utf-8", result.Value.ContentType.Value);
        var csv = Encoding.UTF8.GetString(result.Value.Content);
        Assert.Contains("project_key", csv, StringComparison.Ordinal);
        Assert.Contains("mostaql:5", csv, StringComparison.Ordinal);
        Assert.Contains("'=HYPERLINK", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("session=", csv, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Parquet_export_has_signature_and_reads_back_with_duckdb()
    {
        SeedProject(SourceId.Mostaql, 9, "Parquet synthetic", "250");

        var result = await _exports.ExportAsync(new ExportRequest(AdminPageKey.Economics, ExportFormat.Parquet, SourceId.Mostaql));

        Assert.True(result.IsOk.Value, result.IsError.Value ? $"{result.Error} Cause: {result.Error.Cause}" : null);
        var bytes = result.Value.Content;
        Assert.Equal("PAR1", Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal("PAR1", Encoding.ASCII.GetString(bytes, bytes.Length - 4, 4));
        var path = Path.Combine(_root, "readback-" + Guid.NewGuid().ToString("N") + ".parquet");
        await File.WriteAllBytesAsync(path, bytes);
        var count = await _projection.QueryRowsAsync(
            NonEmptyString.From(PlainString.From("SELECT CAST(COUNT(*) AS BIGINT) AS count FROM read_parquet($path);")),
            [new(NonEmptyString.From(PlainString.From("$path")), path)], PositiveInt.From(PlainInt.From(1)));
        Assert.True(count.IsOk.Value);
        Assert.Equal(1, count.Value[0].Long(NonEmptyString.From(PlainString.From("count"))).Value);
    }

    [Fact]
    public async Task A_second_exclusive_export_is_rejected_while_first_is_prepared()
    {
        SeedProject(SourceId.Mostaql, 13, "Exclusive synthetic", "100");
        var request = new ExportRequest(AdminPageKey.Overview, ExportFormat.Csv, SourceId.Mostaql);
        var first = await _exports.PrepareAsync(request, new ExportPolicy(PositiveInt.From(PlainInt.From(100)), PositiveLong.From(PlainLong.From(AnalyticsLimits.MaxExportBytes))));
        Assert.True(first.IsOk.Value);
        using var prepared = first.Value;
        var second = await _exports.ExportAsync(request);
        Assert.True(second.IsError.Value);
        Assert.Equal("analytics.export_busy", second.Error.Code.Value);
    }

    [Fact]
    public async Task Parquet_archive_is_verified_and_rebuild_preserves_archive()
    {
        _ = new AdminIngestionStore(_sqliteFactory, _registry);
        SeedProject(SourceId.Mostaql, 21, "Archive synthetic", "300",
            discoveredAt: new DateTimeOffset(2026, 8, 15, 12, 0, 0, TimeSpan.Zero));
        SeedSnapshot(SourceId.Mostaql, 21, new DateTimeOffset(2026, 8, 15, 12, 0, 0, TimeSpan.Zero), "Open", 4, "archive-21");
        _clock.UtcNow = UtcInstant.From(_clock.GetUtcNow().AddDays(-100));
        var refreshed = await _projection.RefreshAsync();
        Assert.True(refreshed.IsOk.Value);
        _clock.UtcNow = UtcInstant.From(_clock.GetUtcNow().AddDays(100));

        var archived = await _projection.ArchiveAsync();
        Assert.True(archived.IsOk.Value, archived.IsError.Value ? archived.Error.ToString() : null);
        Assert.True(File.Exists(Path.Combine(_options.ArchiveDirectory, "manifest.json")));
        var partition = Path.Combine(_options.ArchiveDirectory, "observations_2026_08.parquet");
        Assert.True(File.Exists(partition));
        var signature = await File.ReadAllBytesAsync(partition);
        Assert.Equal("PAR1", Encoding.ASCII.GetString(signature, 0, 4));
        Assert.Equal(1, (await _projection.GetStatusAsync()).Value.ArchivePartitions.Value);
        Assert.Equal(1, await ObservationCountAsync());

        var rebuilt = await _projection.RebuildAsync();
        Assert.True(rebuilt.IsOk.Value, rebuilt.IsError.Value ? rebuilt.Error.ToString() : null);
        Assert.Equal(1, await ObservationCountAsync());
        Assert.Equal(1, (await _projection.GetStatusAsync()).Value.ArchivePartitions.Value);
    }

    [Fact]
    public async Task Authoritative_archive_prunes_verified_rows_and_rebuilds_from_archive_plus_late_delta()
    {
        _ = new AdminIngestionStore(_sqliteFactory, _registry);
        var oldObservation = new DateTimeOffset(2026, 8, 15, 12, 0, 0, TimeSpan.Zero);
        var lateObservation = oldObservation.AddDays(5);
        SeedProject(SourceId.Mostaql, 61, "Authoritative archive synthetic", "300", discoveredAt: oldObservation);
        SeedSnapshot(SourceId.Mostaql, 61, oldObservation, "Open", 4, "authoritative-old");

        Assert.True((await _projection.RefreshAsync()).IsOk.Value);
        var archived = await _projection.ArchiveAsync();
        Assert.True(archived.IsOk.Value, archived.IsError.Value ? archived.Error.ToString() : null);
        Assert.Equal(0, await SqliteScalarAsync("SELECT COUNT(*) FROM project_snapshots;"));

        var partition = Assert.Single(Directory.GetFiles(_options.ArchiveDirectory, "observations_2026_08*.parquet"));
        var archivedRows = await _projection.QueryRowsAsync(
            NonEmptyString.From(PlainString.From("SELECT event_id, title, description, snapshot_id, authoritative FROM read_parquet($path);")),
            [new(NonEmptyString.From(PlainString.From("$path")), partition)], PositiveInt.From(PlainInt.From(10)));
        Assert.True(archivedRows.IsOk.Value, archivedRows.IsError.Value ? archivedRows.Error.ToString() : null);
        var archivedRow = Assert.Single(archivedRows.Value);
        Assert.Equal("snapshot:1", archivedRow.Text(NonEmptyString.From(PlainString.From("event_id"))).Value);
        Assert.Equal("Authoritative archive synthetic", archivedRow.Text(NonEmptyString.From(PlainString.From("title"))).Value);
        Assert.Contains("Synthetic brief", archivedRow.Text(NonEmptyString.From(PlainString.From("description"))).Value);
        Assert.Equal(1, archivedRow.Long(NonEmptyString.From(PlainString.From("snapshot_id"))).Value);
        Assert.True(archivedRow.Bool(NonEmptyString.From(PlainString.From("authoritative"))).Value);

        SeedSnapshot(SourceId.Mostaql, 61, lateObservation, "Open", 7, "authoritative-late");
        Assert.True((await _projection.RefreshAsync()).IsOk.Value);
        Assert.Equal(1, await SqliteScalarAsync("SELECT COUNT(*) FROM project_snapshots;"));
        Assert.Equal(2, await ObservationCountAsync());

        Assert.True((await _projection.RebuildAsync()).IsOk.Value);
        Assert.Equal(2, await ObservationCountAsync());
        Assert.Equal(1, await SqliteScalarAsync("SELECT COUNT(*) FROM project_snapshots;"));

        Assert.True((await _projection.ArchiveAsync()).IsOk.Value);
        Assert.Equal(0, await SqliteScalarAsync("SELECT COUNT(*) FROM project_snapshots;"));
        Assert.Equal(1, (await _projection.GetStatusAsync()).Value.ArchivePartitions.Value);

        Assert.True((await _projection.RebuildAsync()).IsOk.Value);
        Assert.Equal(2, await ObservationCountAsync());
    }

    [Fact]
    public async Task Maintenance_and_rollup_jobs_complete_on_synthetic_store()
    {
        SeedProject(SourceId.Mostaql, 31, "Maintenance synthetic", "400");
        var maintained = await _projection.MaintainAsync();
        var rolledUp = await _projection.RefreshRollupsAsync();
        var health = await _projection.CheckHealthAsync();
        Assert.True(maintained.IsOk.Value, maintained.IsError.Value ? maintained.Error.ToString() : null);
        Assert.True(rolledUp.IsOk.Value);
        Assert.True(health.IsOk.Value);
    }

    private async Task SeedPopulatedFixtureAsync()
    {
        _ = new AdminIngestionStore(_sqliteFactory, _registry);
        string[] skills = ["AI / LLM & RAG", ".NET / Blazor", "n8n / Automation", "UI / UX"];
        decimal[] budgets = [150, 300, 750, 1_200, 2_500, 80];
        var now = _clock.GetUtcNow();

        using (var sqlite = _sqliteFactory.CreateConnection())
        {
            using var command = sqlite.CreateCommand();
            command.CommandText = """
                INSERT OR IGNORE INTO owners
                    (owner_id, source_id, name, rating, completed_projects_count,
                     hiring_rate_percent, last_seen_at)
                VALUES
                    (7001, 'mostaql', 'Fixture Owner One', 4.9, 48, 82.5, $now),
                    (7002, 'mostaql', 'Fixture Owner Two', 4.6, 31, 73.0, $now);
                """;
            command.Parameters.AddWithValue("$now", now.ToString("O", CultureInfo.InvariantCulture));
            command.ExecuteNonQuery();
        }

        for (var index = 0; index < 24; index++)
        {
            var siteProjectId = 5_000L + index;
            var discovered = now.AddDays(-(index % 14)).AddHours(-((index * 7) % 24)).AddMinutes(-((index * 13) % 60));
            var budget = budgets[index % budgets.Length].ToString(CultureInfo.InvariantCulture);
            SeedProject(SourceId.Mostaql, siteProjectId, $"Fixture project {index + 1:00}", budget,
                skills[0], discovered);

            using var sqlite = _sqliteFactory.CreateConnection();
            using var command = sqlite.CreateCommand();
            command.CommandText = """
                UPDATE projects
                SET owner_id = $ownerId,
                    client_name = $clientName,
                    description = $description,
                    proposal_count = $proposals,
                    project_status = $status
                WHERE source_id = 'mostaql' AND site_project_id = $siteProjectId;

                INSERT INTO admin_project_state
                    (source_id, site_project_id, first_observed_at_utc, current_status,
                     current_proposal_count, tracking_state, lane, scheduled_interval_min,
                     last_observed_at_utc)
                VALUES
                    ('mostaql', $siteProjectId, $discovered, $status, $proposals,
                     'Active', $lane, 2, $enriched);

                INSERT INTO admin_work_items
                    (source_id, site_project_id, kind, status, lane, due_at_utc,
                     attempt_count, created_at_utc, completed_at_utc)
                VALUES
                    ('mostaql', $siteProjectId, 'enrichment', $workStatus, $lane,
                     $now, $attempts, $discovered, $completedAt);
                """;
            var wordCount = new[] { 24, 64, 180, 420 }[index % 4];
            var workStatus = index < 4 ? "pending" : index < 6 ? "retryable" : index == 6 ? "failed" : "completed";
            command.Parameters.AddWithValue("$ownerId", index % 2 == 0 ? 7001 : 7002);
            command.Parameters.AddWithValue("$clientName", index % 2 == 0 ? "Fixture Owner One" : "Fixture Owner Two");
            command.Parameters.AddWithValue("$description", string.Join(" ", Enumerable.Repeat("fixture", wordCount)));
            command.Parameters.AddWithValue("$proposals", (index * 7) % 31);
            var status = index % 5 == 0 ? "Completed" : index % 3 == 0 ? "InProgress" : "Open";
            command.Parameters.AddWithValue("$status", status);
            command.Parameters.AddWithValue("$siteProjectId", siteProjectId);
            command.Parameters.AddWithValue("$lane", 1 + (index % 3));
            command.Parameters.AddWithValue("$discovered", discovered.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$enriched", discovered.AddMinutes(5).ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$workStatus", workStatus);
            command.Parameters.AddWithValue("$attempts", index % 3);
            command.Parameters.AddWithValue("$now", now.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$completedAt", string.Equals(workStatus, "completed", StringComparison.Ordinal) ? now.ToString("O", CultureInfo.InvariantCulture) : (object)DBNull.Value);
            command.ExecuteNonQuery();
            foreach (var skill in skills.Skip(1))
            {
                command.CommandText = "INSERT INTO project_skills (project_id, name, url) VALUES ($siteProjectId, $skill, NULL);";
                command.Parameters.Clear();
                command.Parameters.AddWithValue("$siteProjectId", siteProjectId);
                command.Parameters.AddWithValue("$skill", skill);
                command.ExecuteNonQuery();
            }

            if (status is "Completed" or "InProgress")
            {
                command.CommandText = """
                    INSERT INTO lifecycle_events
                        (source_id, site_project_id, project_id, event_type, previous_status,
                         new_status, previous_state, new_state, evidence_token, observed_at_utc, error_code)
                    VALUES
                        ('mostaql', $siteProjectId, $siteProjectId, 'rechecked', 'Open',
                         $newStatus, 'Active', 'Terminal', 'analytics-test', $awardedAt, NULL);
                    """;
                command.Parameters.Clear();
                command.Parameters.AddWithValue("$siteProjectId", siteProjectId);
                command.Parameters.AddWithValue("$newStatus", status);
                command.Parameters.AddWithValue("$awardedAt", discovered.AddHours(4 + (index % 8) * 3).ToString("O", CultureInfo.InvariantCulture));
                command.ExecuteNonQuery();
            }

            if (index < 12)
            {
                for (var bidIndex = 0; bidIndex < 3; bidIndex++)
                {
                    var performerKey = $"performer-{((index + bidIndex) % 6) + 1}";
                    command.CommandText = """
                        INSERT OR IGNORE INTO performers (source_id, performer_key, display_name, rating, completed_projects_count, last_seen_at)
                        VALUES ('mostaql', $key, $key, $rating, 12, $seen);
                        INSERT OR IGNORE INTO project_bidders
                            (source_id, site_project_id, performer_key, display_name, bid_amount, delivered_days, state, seen_at)
                        VALUES ('mostaql', $siteProjectId, $key, $key, $amount, 7, 'submitted', $seen);
                        """;
                    command.Parameters.Clear();
                    command.Parameters.AddWithValue("$key", performerKey);
                    command.Parameters.AddWithValue("$rating", 4.3 + ((index + bidIndex) % 3) * 0.35);
                    command.Parameters.AddWithValue("$siteProjectId", siteProjectId);
                    command.Parameters.AddWithValue("$amount", 200.0 + bidIndex * 75);
                    command.Parameters.AddWithValue("$seen", discovered.AddMinutes(10 + bidIndex * 15).ToString("O", CultureInfo.InvariantCulture));
                    command.ExecuteNonQuery();
                }
            }

            if (index % 3 == 0)
            {
                command.CommandText = """
                    INSERT INTO assets (project_id, file_name, url, size_bytes, extension, requires_auth)
                    VALUES ($siteProjectId, $fileName, $url, $size, 'pdf', 0);
                    """;
                command.Parameters.Clear();
                command.Parameters.AddWithValue("$siteProjectId", siteProjectId);
                command.Parameters.AddWithValue("$fileName", $"fixture-{siteProjectId}.pdf");
                command.Parameters.AddWithValue("$url", $"https://example.invalid/assets/{siteProjectId}.pdf");
                command.Parameters.AddWithValue("$size", 50_000 + index);
                command.ExecuteNonQuery();
            }

            SeedSnapshot(SourceId.Mostaql, siteProjectId, discovered, status,
                (index * 7) % 31, $"fixture-snapshot-{siteProjectId}-1");
            SeedSnapshot(SourceId.Mostaql, siteProjectId, discovered.AddHours(6), "Open",
                ((index * 7) % 31) + 3, $"fixture-snapshot-{siteProjectId}-2");
        }

        using (var sqlite = _sqliteFactory.CreateConnection())
        {
            using var telCmd = sqlite.CreateCommand();
            telCmd.CommandText = """
                INSERT INTO telemetry_events (source_id, event_type, occurred_at, severity, payload_json)
                VALUES
                    ('mostaql', 'enrichment_http', $occurred, 'info', '{"status":200,"latency_ms":180,"title_missing":false,"budget_missing":false,"skills_missing":false,"proposals_missing":false}'),
                    ('mostaql', 'enrichment_http', $occurred, 'warn', '{"status":200,"latency_ms":240,"title_missing":false,"budget_missing":true,"skills_missing":false,"proposals_missing":true}');
                """;
            telCmd.Parameters.AddWithValue("$occurred", now.ToString("O", CultureInfo.InvariantCulture));
            telCmd.ExecuteNonQuery();
        }

        var refreshed = await _projection.RefreshAsync();
        Assert.True(refreshed.IsOk.Value, refreshed.IsError.Value ? $"{refreshed.Error} Cause: {refreshed.Error.Cause}" : null);
        var actualProjects = await _projection.QueryRowsAsync(
            NonEmptyString.From(PlainString.From("SELECT CAST(COUNT(*) AS BIGINT) AS count FROM projection_projects;")), [], PositiveInt.From(PlainInt.From(1)));
        Assert.True(refreshed.Value.ProjectedProjects.Value == 24,
            $"Metadata projects={refreshed.Value.ProjectedProjects}; table projects={actualProjects.Value[0].Long(NonEmptyString.From(PlainString.From("count"))).Value}.");
    }

    private void SeedSnapshot(
        SourceId source,
        long siteProjectId,
        DateTimeOffset observedAtUtc,
        string status,
        int proposalCount,
        string contentHash)
    {
        var internalId = _registry.ToInternalProjectId(new SourceProjectId(source, SiteProjectId.From(PlainLong.From(siteProjectId)))).Primitive.Value;
        using var sqlite = _sqliteFactory.CreateConnection();
        using var command = sqlite.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO project_snapshots
                (source_id, site_project_id, project_id, observed_at_utc, status,
                 proposal_count, budget_raw, description_hash, content_hash,
                 enrichment_status, auth_mode, fencing_token)
            VALUES
                ($source, $siteProjectId, $projectId, $observedAt, $status,
                 $proposalCount, '150', 'description-hash', $contentHash,
                 'Enriched', 'anonymous', 'snapshot-test');
            """;
        command.Parameters.AddWithValue("$source", source.ToString());
        command.Parameters.AddWithValue("$siteProjectId", siteProjectId);
        command.Parameters.AddWithValue("$projectId", internalId);
        command.Parameters.AddWithValue("$observedAt", observedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$proposalCount", proposalCount);
        command.Parameters.AddWithValue("$contentHash", contentHash);
        command.ExecuteNonQuery();
    }

    private static async Task<IReadOnlyList<ObservationHistory>> ReadObservationHistoryAsync(
        DuckDbAnalyticsProjection projection)
    {
        var result = await projection.QueryRowsAsync(
            NonEmptyString.From(PlainString.From("SELECT event_id, observed_at, proposal_count FROM analytics_observations ORDER BY observed_at, event_id;")),
            [], PositiveInt.From(PlainInt.From(10)));
        Assert.True(result.IsOk.Value, result.IsError.Value ? result.Error.ToString() : null);
        return result.Value.Select(row => new ObservationHistory(
            row.Text(NonEmptyString.From(PlainString.From("event_id"))).Value,
            row.NullableUtcDateTime(NonEmptyString.From(PlainString.From("observed_at"))) is { } observedAt
                ? observedAt.Primitive.Value.UtcDateTime
                : throw new InvalidOperationException("Missing observation timestamp."),
            row.Int(NonEmptyString.From(PlainString.From("proposal_count"))).Value)).ToArray();
    }

    private void SeedProject(
        SourceId source,
        long siteProjectId,
        string title,
        string budget,
        string? skill = null,
        DateTimeOffset? discoveredAt = null)
    {
        var internalId = _registry.ToInternalProjectId(new SourceProjectId(source, SiteProjectId.From(PlainLong.From(siteProjectId)))).Primitive.Value;
        var discovered = discoveredAt ?? _clock.GetUtcNow().AddHours(-1);
        using var sqlite = _sqliteFactory.CreateConnection();
        using var command = sqlite.CreateCommand();
        command.CommandText = """
            INSERT INTO projects
                (project_id, source_id, site_project_id, title, url, publish_time_number, publish_time_text,
                 proposal_count, proposal_count_text, description, budget, delivery_days, project_status,
                 enrichment_status, discovered_at, enriched_at)
            VALUES
                ($id, $source, $site_id, $title, $url, 5, '5 minutes ago', 4, '4 offers',
                 'Synthetic brief with enough words for a deterministic analytics test and no personal data.',
                 $budget, 7, 'Open', 'Enriched', $discovered, $enriched);
            """;
        command.Parameters.AddWithValue("$id", internalId);
        command.Parameters.AddWithValue("$source", source.ToString());
        command.Parameters.AddWithValue("$site_id", siteProjectId);
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$url", $"https://example.invalid/{source.ToString()}/{siteProjectId}");
        command.Parameters.AddWithValue("$budget", budget);
        command.Parameters.AddWithValue("$discovered", discovered.ToString("O", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$enriched", discovered.AddMinutes(1).ToString("O", CultureInfo.InvariantCulture));
        command.ExecuteNonQuery();

        if (!string.IsNullOrWhiteSpace(skill))
        {
            using var skillCommand = sqlite.CreateCommand();
            skillCommand.CommandText = "INSERT INTO project_skills (project_id, name, url) VALUES ($id, $name, NULL);";
            skillCommand.Parameters.AddWithValue("$id", internalId);
            skillCommand.Parameters.AddWithValue("$name", skill);
            skillCommand.ExecuteNonQuery();
        }
    }

    private async Task<long> SqliteScalarAsync(string sql)
    {
        using var sqlite = _sqliteFactory.CreateConnection();
        using var command = sqlite.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private async Task<long> ObservationCountAsync()
    {
        var result = await _projection.QueryRowsAsync(
            NonEmptyString.From(PlainString.From("SELECT CAST(COUNT(*) AS BIGINT) AS count FROM analytics_observations;")), [], PositiveInt.From(PlainInt.From(1)));
        Assert.True(result.IsOk.Value, result.IsError.Value ? $"{result.Error} Cause: {result.Error.Cause}" : null);
        return result.Value[0].Long(NonEmptyString.From(PlainString.From("count"))).Value;
    }

    public void Dispose()
    {
        _projection.Dispose();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // A failed native handle release must not mask the test's actual assertion.
        }
    }

    private sealed record ObservationHistory(string EventId, DateTime ObservedAtUtc, int ProposalCount);

    private sealed class LeaseTrackingProjection(IAnalyticsProjection inner) : IAnalyticsProjection
    {
        private AnalyticsReadLease? _operationLease;

        private int _leaseAcquisitions;
        private int _queryCalls;

        public NonNegativeInt LeaseAcquisitions => NonNegativeInt.From(PlainInt.From(_leaseAcquisitions));
        public NonNegativeInt QueryCalls => NonNegativeInt.From(PlainInt.From(_queryCalls));
        public PlainBool AllReadsUsedOperationLease { get; private set; } = PlainBool.True;

        public async Task<Result<AnalyticsReadLease>> AcquireReadLeaseAsync(CancellationToken cancellationToken = default)
        {
            var result = await inner.AcquireReadLeaseAsync(cancellationToken);
            if (result.IsOk.Value)
            {
                _leaseAcquisitions++;
                _operationLease = result.Value;
            }

            return result;
        }

        public Task<Result<ProjectionStatus>> EnsureFreshAsync(
            TimeSpan maximumAge,
            CancellationToken cancellationToken = default,
            AnalyticsReadLease? readLease = null)
        {
            NoteLease(readLease);
            return inner.EnsureFreshAsync(maximumAge, cancellationToken, readLease);
        }

        public Task<Result<IReadOnlyList<AnalyticsRow>>> QueryRowsAsync(
            NonEmptyString sql,
            IReadOnlyList<AnalyticsParameter> parameters,
            PositiveInt maximumRows,
            CancellationToken cancellationToken = default,
            AnalyticsReadLease? readLease = null)
        {
            _queryCalls++;
            NoteLease(readLease);
            return inner.QueryRowsAsync(sql, parameters, maximumRows, cancellationToken, readLease);
        }

        public Task<Result<NonNegativeLong>> StreamRowsAsync(
            NonEmptyString sql,
            IReadOnlyList<AnalyticsParameter> parameters,
            Func<DuckDBDataReader, CancellationToken, Task> consume,
            CancellationToken cancellationToken = default,
            AnalyticsReadLease? readLease = null)
        {
            _queryCalls++;
            NoteLease(readLease);
            return inner.StreamRowsAsync(sql, parameters, consume, cancellationToken, readLease);
        }

        public Task<Result<PlainBool>> CopyParquetAsync(
            NonEmptyString selectSql,
            IReadOnlyList<AnalyticsParameter> parameters,
            FilePathBrand destinationPath,
            CancellationToken cancellationToken = default,
            AnalyticsReadLease? readLease = null)
        {
            _queryCalls++;
            NoteLease(readLease);
            return inner.CopyParquetAsync(selectSql, parameters, destinationPath, cancellationToken, readLease);
        }

        public Task<Result<ProjectionStatus>> RefreshAsync(CancellationToken cancellationToken = default, PlainBool rebuild = default) =>
            inner.RefreshAsync(cancellationToken, rebuild);

        public Task<Result<ProjectionStatus>> GetStatusAsync(CancellationToken cancellationToken = default) =>
            inner.GetStatusAsync(cancellationToken);

        public Task<Result<PlainBool>> RebuildAsync(CancellationToken cancellationToken = default) =>
            inner.RebuildAsync(cancellationToken);

        public Task<Result<PlainBool>> ArchiveAsync(CancellationToken cancellationToken = default) =>
            inner.ArchiveAsync(cancellationToken);

        public Task<Result<PlainBool>> MaintainAsync(CancellationToken cancellationToken = default) =>
            inner.MaintainAsync(cancellationToken);

        public Task<Result<PlainBool>> RefreshRollupsAsync(CancellationToken cancellationToken = default) =>
            inner.RefreshRollupsAsync(cancellationToken);

        public Task<Result<PlainBool>> CheckHealthAsync(CancellationToken cancellationToken = default) =>
            inner.CheckHealthAsync(cancellationToken);

        private void NoteLease(AnalyticsReadLease? readLease)
        {
            if (_operationLease is null || !ReferenceEquals(_operationLease, readLease))
            {
                AllReadsUsedOperationLease = PlainBool.False;
            }
        }
    }

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public UtcInstant UtcNow { get; set; } = UtcInstant.From(utcNow);

        public override DateTimeOffset GetUtcNow() => UtcNow.Value; // boundary: TimeProvider.GetUtcNow BCL signature
    }
}

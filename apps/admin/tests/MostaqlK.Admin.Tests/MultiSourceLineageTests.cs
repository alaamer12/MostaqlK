using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Analytics;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Ingestion;
using MostaqlK.Admin.Services;
using MostaqlK.Core;
using MostaqlK.Core.Business;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;

namespace MostaqlK.Admin.Tests;

public sealed class MultiSourceLineageTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "mostaqlk-multisource-lineage-" + Guid.NewGuid().ToString("N"));

    private readonly SourceRegistry _registry = new([MostaqlSource.Instance, NafezlySource.Instance]);

    public MultiSourceLineageTests()
    {
        Directory.CreateDirectory(_root);
    }

    [Fact]
    public void AnalyticsScope_validates_deduplicates_and_formats_multi_source_predicates()
    {
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var query = new DashboardQuery(
            "overview",
            Source: "mostaql",
            Sources: ["nafezly", "mostaql", "nafezly"]);

        var result = AnalyticsQueryValidator.Validate(query, _registry, now);

        Assert.True(result.IsOk, result.IsError ? result.Error.ToString() : null);
        AnalyticsScope scope = result.Value;
        Assert.Equal([SourceId.Mostaql, NafezlySource.Instance.Id], scope.Sources);
        Assert.Null(scope.Source);
        Assert.Equal("mostaql,nafezly", scope.SourceValue);
        Assert.Contains("p.source_id IN ($source_0, $source_1)", scope.ProjectPredicate("p"), StringComparison.Ordinal);
        Assert.Contains("b.source_id IN ($source_0, $source_1)", scope.BacklogPredicate("b"), StringComparison.Ordinal);

        IReadOnlyList<AnalyticsParameter> parameters = scope.Parameters();
        Assert.Contains(parameters, p => p.Name == "$source_0" && Equals(p.Value, "mostaql"));
        Assert.Contains(parameters, p => p.Name == "$source_1" && Equals(p.Value, "nafezly"));

        var singleResult = AnalyticsQueryValidator.Validate(
            new DashboardQuery("overview", Source: "nafezly"),
            _registry,
            now);
        Assert.True(singleResult.IsOk);
        Assert.Contains("p.source_id = $source_0", singleResult.Value.ProjectPredicate("p"), StringComparison.Ordinal);
        Assert.Equal(NafezlySource.Instance.Id, singleResult.Value.Source);

        var invalidResult = AnalyticsQueryValidator.Validate(
            new DashboardQuery("overview", Sources: ["mostaql", "unknown-source"]),
            _registry,
            now);
        Assert.True(invalidResult.IsError);
        Assert.Equal("analytics.invalid_source", invalidResult.Error.Code);
    }

    [Fact]
    public void AnalyticsScope_validates_cohorts_and_cutoffs_via_AnalyticsCohort()
    {
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

        Result<AnalyticsScope> allResult = AnalyticsQueryValidator.Validate(
            new DashboardQuery("overview", Cohort: "all"),
            _registry,
            now);
        Assert.True(allResult.IsOk);
        Assert.Equal(AnalyticsCohort.All.ToWire().Value, allResult.Value.Cohort);
        Assert.Null(allResult.Value.CohortCutoffUtc);

        Result<AnalyticsScope> observed14Result = AnalyticsQueryValidator.Validate(
            new DashboardQuery("overview", Cohort: "  OBSERVED14 "),
            _registry,
            now);
        Assert.True(observed14Result.IsOk);
        Assert.Equal(AnalyticsCohort.Observed14.ToWire().Value, observed14Result.Value.Cohort);
        Assert.Equal(now.AddDays(-14), observed14Result.Value.CohortCutoffUtc);

        Result<AnalyticsScope> observed21Result = AnalyticsQueryValidator.Validate(
            new DashboardQuery("overview", Cohort: "observed21"),
            _registry,
            now);
        Assert.True(observed21Result.IsOk);
        Assert.Equal(AnalyticsCohort.Observed21.ToWire().Value, observed21Result.Value.Cohort);
        Assert.Equal(now.AddDays(-21), observed21Result.Value.CohortCutoffUtc);

        foreach (string badCohort in new[] { "", "   ", "observed7", "1", "999" })
        {
            Result<AnalyticsScope> badResult = AnalyticsQueryValidator.Validate(
                new DashboardQuery("overview", Cohort: badCohort),
                _registry,
                now);
            Assert.True(badResult.IsError);
            Assert.Equal("analytics.invalid_cohort", badResult.Error.Code);
        }
    }

    [Fact]
    public async Task AdminIngestionStore_records_budget_lineage_and_drift_events_without_aborting_ingestion()
    {
        var options = new AdminOptions { DataRoot = _root };
        var factory = new SqliteConnectionFactory(options.LiveDatabasePath);
        await using var driftLogger = new FieldDriftLogger(Path.Combine(_root, "log"));
        var store = new AdminIngestionStore(factory, _registry, driftLogger);

        var validSummary = new ProjectSummary
        {
            Source = SourceId.Mostaql,
            ProjectId = 101,
            Title = "Valid range project",
            Url = "https://example.invalid/mostaql/101",
            Budget = "$50.00 - $150.00",
            ProjectStatus = "Open",
            ProposalCount = 3,
            Description = "Valid range description",
            EnrichmentStatus = EnrichmentStatus.Pending,
        };
        var exactDriftSummary = new ProjectSummary
        {
            Source = SourceId.Mostaql,
            ProjectId = 102,
            Title = "Exact shape drift project",
            Url = "https://example.invalid/mostaql/102",
            Budget = "100 $",
            ProjectStatus = "Open",
            ProposalCount = 2,
            Description = "Exact shape drift description",
            EnrichmentStatus = EnrichmentStatus.Pending,
        };
        var unrecoverableSummary = new ProjectSummary
        {
            Source = SourceId.Mostaql,
            ProjectId = 103,
            Title = "Unrecoverable budget project",
            Url = "https://example.invalid/mostaql/103",
            Budget = "100 £",
            ProjectStatus = "Open",
            ProposalCount = 1,
            Description = "Unrecoverable currency description",
            EnrichmentStatus = EnrichmentStatus.Pending,
        };

        DiscoveryBatchOutcome outcome = await store.SaveDiscoveryBatchAsync(
            SourceId.Mostaql,
            [validSummary, exactDriftSummary, unrecoverableSummary],
            new HashSet<SourceProjectId>
            {
                new(SourceId.Mostaql, 101),
                new(SourceId.Mostaql, 102),
                new(SourceId.Mostaql, 103),
            },
            "anonymous",
            CancellationToken.None);

        Assert.False(outcome.Fenced);
        Assert.Equal(3, outcome.Seen);

        WorkLease? lease = await store.ClaimNextAsync(SourceId.Mostaql, 1, CancellationToken.None);
        Assert.NotNull(lease);
        WorkLease? execLease = await store.StartWorkExecutionAsync(lease, CancellationToken.None);
        Assert.NotNull(execLease);

        var inferredDetails = new ProjectDetails
        {
            Source = SourceId.Mostaql,
            ProjectId = execLease.ProjectId,
            Title = "Detail inference project",
            Url = $"https://example.invalid/mostaql/{execLease.ProjectId}",
            Description = "Enriched detail with inferred extraction path",
            Budget = "$50.00 - $150.00",
            ProjectStatus = "Open",
            ProposalCount = 5,
            EnrichmentStatus = EnrichmentStatus.Enriched,
            FieldProvenance = new Dictionary<string, FieldResolution>
            {
                ["budget"] = new("$50.00 - $150.00", "Inference", 0.75),
            },
        };

        CommitOutcome commit = await store.CommitAsync(
            execLease,
            inferredDetails,
            new LifecycleDecision(TrackingState.Active, 1, 2, DateTimeOffset.UtcNow.AddMinutes(5), 0),
            "anonymous",
            CancellationToken.None);
        Assert.True(commit.Committed);

        await driftLogger.FlushAsync();
        Assert.True(driftLogger.WrittenCount >= 3);

        string driftDir = Path.Combine(_root, "log", "drift");
        Assert.True(Directory.Exists(driftDir));
        string[] jsonlFiles = Directory.GetFiles(driftDir, "field-drift-*.jsonl", SearchOption.AllDirectories);
        Assert.NotEmpty(jsonlFiles);

        using SqliteConnection connection = factory.CreateConnection();
        using SqliteCommand snapCmd = connection.CreateCommand();
        snapCmd.CommandText = """
            SELECT site_project_id, budget_shape, budget_currency_iso, budget_billing_unit,
                   budget_quality_status, drift_notes_json
            FROM project_snapshots
            ORDER BY snapshot_id;
            """;
        var snapshots = new List<(long ProjectId, string Shape, string? Currency, string Unit, string Quality, string? Notes)>();
        await using (SqliteDataReader reader = await snapCmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                snapshots.Add((
                    reader.GetInt64(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.GetString(3),
                    reader.GetString(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5)));
            }
        }

        Assert.Equal(4, snapshots.Count);
        Assert.Equal(("range", "USD", "fixed", "valid", (string?)null), (snapshots[0].Shape, snapshots[0].Currency, snapshots[0].Unit, snapshots[0].Quality, snapshots[0].Notes));
        Assert.Equal(("exact", "USD", "fixed", "inferred_drift"), (snapshots[1].Shape, snapshots[1].Currency, snapshots[1].Unit, snapshots[1].Quality));
        Assert.NotNull(snapshots[1].Notes);
        Assert.Equal(("unset", (string?)null, "unknown", "unrecoverable"), (snapshots[2].Shape, snapshots[2].Currency, snapshots[2].Unit, snapshots[2].Quality));
        Assert.NotNull(snapshots[2].Notes);
        Assert.Equal(("range", "USD", "fixed", "inferred_drift"), (snapshots[3].Shape, snapshots[3].Currency, snapshots[3].Unit, snapshots[3].Quality));

        using SqliteCommand driftCmd = connection.CreateCommand();
        driftCmd.CommandText = "SELECT COUNT(*) FROM field_drift_events WHERE field_key = 'budget';";
        Assert.Equal(3L, Convert.ToInt64(await driftCmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task DuckDb_v5_projection_bidders_lineage_summary_and_exports_work_across_sources()
    {
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        var options = new AdminOptions { DataRoot = _root };
        var factory = new SqliteConnectionFactory(options.LiveDatabasePath);
        await using var driftLogger = new FieldDriftLogger(Path.Combine(_root, "log"), clock: clock);
        var store = new AdminIngestionStore(factory, _registry, driftLogger);

        var log = new AnalyticsOperationLog(_root);
        var resources = new AnalyticsResourceProbe(_root);
        using var projection = new DuckDbAnalyticsProjection(factory, options, log, resources, clock, _registry);
        var dashboard = new DashboardQueryService(projection, _registry, resources, log, clock);
        var exports = new ExportService(projection, _registry, options, resources, log, clock);

        // Seed Mostaql projects: one Valid ($50-$150 => mid 100), one InferredDrift (200 => mid 200),
        // one Unrecoverable ("100 £" => mid null, excluded from AVG/MEDIAN/SUM).
        await store.SaveDiscoveryBatchAsync(
            SourceId.Mostaql,
            [
                new ProjectSummary
                {
                    Source = SourceId.Mostaql,
                    ProjectId = 201,
                    Title = "Mostaql valid",
                    Url = "https://example.invalid/mostaql/201",
                    Budget = "$50.00 - $150.00",
                    ProjectStatus = "Open",
                    ProposalCount = 3,
                    Description = "Mostaql valid brief",
                    DiscoveredAt = clock.GetUtcNow().AddHours(-2),
                },
                new ProjectSummary
                {
                    Source = SourceId.Mostaql,
                    ProjectId = 202,
                    Title = "Mostaql inferred",
                    Url = "https://example.invalid/mostaql/202",
                    Budget = "200 $",
                    ProjectStatus = "Open",
                    ProposalCount = 4,
                    Description = "Mostaql exact brief",
                    DiscoveredAt = clock.GetUtcNow().AddHours(-2),
                },
                new ProjectSummary
                {
                    Source = SourceId.Mostaql,
                    ProjectId = 203,
                    Title = "Mostaql unrecoverable",
                    Url = "https://example.invalid/mostaql/203",
                    Budget = "100 £",
                    ProjectStatus = "Open",
                    ProposalCount = 1,
                    Description = "Mostaql unrecoverable brief",
                    DiscoveredAt = clock.GetUtcNow().AddHours(-2),
                },
            ],
            new HashSet<SourceProjectId>(),
            "anonymous",
            CancellationToken.None);

        // Seed Nafezly project with bidders.
        var nafezly = NafezlySource.Instance.Id;
        await store.SaveDiscoveryBatchAsync(
            nafezly,
            [
                new ProjectSummary
                {
                    Source = nafezly,
                    ProjectId = 301,
                    Title = "Nafezly valid",
                    Url = "https://example.invalid/nafezly/301",
                    Budget = "$200.00 - $400.00",
                    ProjectStatus = "Open",
                    ProposalCount = 2,
                    Description = "Nafezly valid brief",
                    DiscoveredAt = clock.GetUtcNow().AddHours(-1),
                },
            ],
            new HashSet<SourceProjectId> { new(nafezly, 301) },
            "anonymous",
            CancellationToken.None);

        WorkLease? lease = await store.ClaimNextAsync(nafezly, 1, CancellationToken.None);
        Assert.NotNull(lease);
        WorkLease? execLease = await store.StartWorkExecutionAsync(lease, CancellationToken.None);
        Assert.NotNull(execLease);

        var nafezlyDetails = new ProjectDetails
        {
            Source = nafezly,
            ProjectId = 301,
            Title = "Nafezly valid",
            Url = "https://example.invalid/nafezly/301",
            Description = "Nafezly detailed brief with bidder rows",
            Budget = "$200.00 - $400.00",
            ProjectStatus = "Open",
            ProposalCount = 2,
            EnrichmentStatus = EnrichmentStatus.Enriched,
            Bidders =
            [
                new ProjectBidder
                {
                    Source = nafezly,
                    SiteProjectId = 301,
                    PerformerKey = "performer-nafezly-1",
                    DisplayName = "Performer One",
                    BidAmount = 250d,
                    BidText = "Can deliver cleanly in 5 days",
                    DeliveredDays = 5,
                    State = "submitted",
                },
            ],
        };

        CommitOutcome commit = await store.CommitAsync(
            execLease,
            nafezlyDetails,
            new LifecycleDecision(TrackingState.Active, 1, 2, clock.GetUtcNow().AddMinutes(10), 0),
            "anonymous",
            CancellationToken.None);
        Assert.True(commit.Committed);

        Result<ProjectionStatus> refreshed = await projection.RefreshAsync();
        Assert.True(refreshed.IsOk, refreshed.IsError ? refreshed.Error.ToString() : null);
        Assert.Equal(5, refreshed.Value.SchemaVersion);
        Assert.Equal(4, refreshed.Value.ProjectedProjects);

        // Verify unrecoverable rows have NULL budget_mid and are excluded from numeric budget aggregates.
        Result<IReadOnlyList<AnalyticsRow>> aggRows = await projection.QueryRowsAsync("""
            SELECT source_id,
                   CAST(AVG(budget_mid) AS DOUBLE) AS avg_mid,
                   CAST(SUM(budget_mid) AS DOUBLE) AS sum_mid
            FROM projection_projects
            WHERE source_id = 'mostaql'
            GROUP BY source_id;
            """, [], 1);
        Assert.True(aggRows.IsOk);
        AnalyticsRow mostaqlAgg = Assert.Single(aggRows.Value);
        Assert.Equal(150d, mostaqlAgg.NullableDouble("avg_mid")!.Value, precision: 2);
        Assert.Equal(300d, mostaqlAgg.NullableDouble("sum_mid")!.Value, precision: 2);

        // Verify projection_bidders is populated from project_bidders.
        Result<IReadOnlyList<AnalyticsRow>> bidderRows = await projection.QueryRowsAsync(
            "SELECT source_id, site_project_id, performer_key, bid_amount FROM projection_bidders;",
            [],
            10);
        Assert.True(bidderRows.IsOk);
        AnalyticsRow bidder = Assert.Single(bidderRows.Value);
        Assert.Equal("nafezly", bidder.Text("source_id"));
        Assert.Equal(301L, bidder.Long("site_project_id"));
        Assert.Equal("performer-nafezly-1", bidder.Text("performer_key"));
        Assert.Equal(250d, bidder.NullableDouble("bid_amount")!.Value, precision: 2);

        // Verify multi-source DashboardQuery + SourceLineageSummary.
        Result<QueryEnvelope<DashboardPayload>> dashResult = await dashboard.QueryAsync(
            new DashboardQuery("overview", Sources: ["nafezly", "mostaql"]));
        Assert.True(dashResult.IsOk, dashResult.IsError ? dashResult.Error.ToString() : null);
        QueryEnvelope<DashboardPayload> envelope = dashResult.Value;
        Assert.Equal("mostaql,nafezly", envelope.Source);
        Assert.Equal(4, envelope.SampleCount);
        Assert.NotNull(envelope.SourceLineage);
        Assert.Equal(2, envelope.SourceLineage.Count);

        ISourceDescriptor mostaqlDescriptor = MostaqlSource.Instance;
        ISourceDescriptor nafezlyDescriptor = NafezlySource.Instance;

        SourceLineageSummary mostaqlLineage = Assert.Single(envelope.SourceLineage, s => s.SourceId == "mostaql");
        Assert.Equal("USD", mostaqlLineage.CurrencyIso);
        Assert.Equal(1L, mostaqlLineage.ValidRows);
        Assert.Equal(1L, mostaqlLineage.InferredDriftRows);
        Assert.Equal(1L, mostaqlLineage.UnrecoverableRows);
        Assert.Equal(mostaqlDescriptor.MinSafePollIntervalSeconds, mostaqlLineage.PollFloorSeconds);
        Assert.Equal(mostaqlDescriptor.MaxRequestsPerMinute, mostaqlLineage.MaxRpm);

        SourceLineageSummary nafezlyLineage = Assert.Single(envelope.SourceLineage, s => s.SourceId == "nafezly");
        Assert.Equal("USD", nafezlyLineage.CurrencyIso);
        Assert.Equal(1L, nafezlyLineage.ValidRows);
        Assert.Equal(0L, nafezlyLineage.InferredDriftRows);
        Assert.Equal(0L, nafezlyLineage.UnrecoverableRows);
        Assert.Equal(nafezlyDescriptor.MinSafePollIntervalSeconds, nafezlyLineage.PollFloorSeconds);
        Assert.Equal(nafezlyDescriptor.MaxRequestsPerMinute, nafezlyLineage.MaxRpm);

        // Verify freelancers export backed by projection_bidders.
        Result<ExportFile> freelancersExport = await exports.ExportAsync(
            new ExportRequest("freelancers", "csv", Sources: ["mostaql", "nafezly"]));
        Assert.True(freelancersExport.IsOk, freelancersExport.IsError ? $"{freelancersExport.Error} Cause: {freelancersExport.Error.Cause}" : null);
        string freelancersCsv = Encoding.UTF8.GetString(freelancersExport.Value.Content);
        Assert.Contains("source_id,performer_key,bids,median_bid,median_days,rating,completed_projects", freelancersCsv, StringComparison.Ordinal);
        Assert.Contains("nafezly,performer-nafezly-1,1,250,5", freelancersCsv, StringComparison.Ordinal);

        // Verify economics export includes canonical lineage columns across both sources.
        Result<ExportFile> economicsExport = await exports.ExportAsync(
            new ExportRequest("economics", "csv", Sources: ["mostaql", "nafezly"]));
        Assert.True(economicsExport.IsOk, economicsExport.IsError ? $"{economicsExport.Error} Cause: {economicsExport.Error.Cause}" : null);
        string economicsCsv = Encoding.UTF8.GetString(economicsExport.Value.Content);
        Assert.Contains("budget_shape,budget_currency_iso,budget_billing_unit,budget_quality_status", economicsCsv, StringComparison.Ordinal);
        Assert.Contains("mostaql:201", economicsCsv, StringComparison.Ordinal);
        Assert.Contains("mostaql:203", economicsCsv, StringComparison.Ordinal);
        Assert.Contains("nafezly:301", economicsCsv, StringComparison.Ordinal);

        // Verify BudgetBandProfile English label rendering parity in DashboardPageReader.
        Result<QueryEnvelope<DashboardPayload>> economicsDash = await dashboard.QueryAsync(
            new DashboardQuery("economics", Sources: ["mostaql", "nafezly"]));
        Assert.True(economicsDash.IsOk, economicsDash.IsError ? economicsDash.Error.ToString() : null);
        Assert.Contains(economicsDash.Value.Data.Series, s => s.Label == "Tier <100 (%)");
        Assert.Contains(economicsDash.Value.Data.Series, s => s.Label == "Tier 100–499 (%)");
        Assert.Contains(economicsDash.Value.Data.Series, s => s.Label == "Tier 500–999 (%)");
        Assert.Contains(economicsDash.Value.Data.Series, s => s.Label == "Tier 1000+ (%)");
        Assert.Contains(economicsDash.Value.Data.Categories, c => c.Label.EndsWith("· 100–499", StringComparison.Ordinal));
        Assert.Contains(economicsDash.Value.Data.Categories, c => c.Label.EndsWith("· Unknown", StringComparison.Ordinal));

        Result<QueryEnvelope<DashboardPayload>> freelancersDash = await dashboard.QueryAsync(
            new DashboardQuery("freelancers", Sources: ["mostaql", "nafezly"]));
        Assert.True(freelancersDash.IsOk, freelancersDash.IsError ? freelancersDash.Error.ToString() : null);
        SeriesDataset qualityMix = Assert.Single(freelancersDash.Value.Data.Series, s => s.Label == "5.0★ rating (%)");
        Assert.Equal(
            BudgetBandProfile.Profiles.Select(p => BudgetBandProfile.ResolveLabel(p.BandKey, LanguageTag.English).Value).ToArray(),
            qualityMix.Points.Select(p => p.Label).ToArray());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}

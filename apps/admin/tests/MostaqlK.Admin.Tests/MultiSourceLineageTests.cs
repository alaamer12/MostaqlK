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
using MostaqlK.TestSupport.Fakes;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

public sealed class MultiSourceLineageTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "mostaqlk-multisource-lineage-" + Guid.NewGuid().ToString("N"));

    private readonly SourceRegistry _registry = new([MostaqlSource.Instance, NafezlySource.Instance]);

    private static NonEmptyString K(string value) => NonEmptyString.From(PlainString.From(value));

    public MultiSourceLineageTests()
    {
        Directory.CreateDirectory(_root);
    }

    [Fact]
    public void AnalyticsScope_validates_deduplicates_and_formats_multi_source_predicates()
    {
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var nowUtc = UtcTimestamp.From(UtcInstant.From(now));
        var query = new DashboardQuery(
            AdminPageKey.Overview,
            Source: SourceId.Mostaql,
            Sources: [NafezlySource.Instance.Id, SourceId.Mostaql, NafezlySource.Instance.Id]);

        var result = AnalyticsQueryValidator.Validate(query, _registry, nowUtc);

        Assert.True(result.IsOk.Value, result.IsError.Value ? result.Error.ToString() : null);
        AnalyticsScope scope = result.Value;
        Assert.Equal([SourceId.Mostaql, NafezlySource.Instance.Id], scope.Sources);
        Assert.Null(scope.Source);
        Assert.Equal("mostaql,nafezly", scope.SourceValue.Value);
        Assert.Contains("p.source_id IN ($source_0, $source_1)", scope.ProjectPredicate(PlainString.From("p")).Value, StringComparison.Ordinal);
        Assert.Contains("b.source_id IN ($source_0, $source_1)", scope.BacklogPredicate(PlainString.From("b")).Value, StringComparison.Ordinal);

        IReadOnlyList<AnalyticsParameter> parameters = scope.Parameters();
        Assert.Contains(parameters, p => string.Equals(p.Name.Value, "$source_0", StringComparison.Ordinal) && Equals(p.Value, "mostaql"));
        Assert.Contains(parameters, p => string.Equals(p.Name.Value, "$source_1", StringComparison.Ordinal) && Equals(p.Value, "nafezly"));

        var singleResult = AnalyticsQueryValidator.Validate(
            new DashboardQuery(AdminPageKey.Overview, Source: NafezlySource.Instance.Id),
            _registry,
            nowUtc);
        Assert.True(singleResult.IsOk.Value);
        Assert.Contains("p.source_id = $source_0", singleResult.Value.ProjectPredicate(PlainString.From("p")).Value, StringComparison.Ordinal);
        Assert.Equal(NafezlySource.Instance.Id, singleResult.Value.Source);

        var invalidResult = AnalyticsQueryValidator.Validate(
            new DashboardQuery(AdminPageKey.Overview, Sources: [SourceId.Mostaql, SourceId.From(PlainString.From("unknown-source"))]),
            _registry,
            nowUtc);
        Assert.True(invalidResult.IsError.Value);
        Assert.Equal("analytics.invalid_source", invalidResult.Error.Code.Value);
    }

    [Fact]
    public void AnalyticsScope_validates_cohorts_and_cutoffs_via_AnalyticsCohort()
    {
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var nowUtc = UtcTimestamp.From(UtcInstant.From(now));

        Result<AnalyticsScope> allResult = AnalyticsQueryValidator.Validate(
            new DashboardQuery(AdminPageKey.Overview, Cohort: AnalyticsCohort.All),
            _registry,
            nowUtc);
        Assert.True(allResult.IsOk.Value);
        Assert.Equal(AnalyticsCohort.All, allResult.Value.Cohort);
        Assert.Null(allResult.Value.CohortCutoffUtc);

        Result<AnalyticsScope> observed14Result = AnalyticsQueryValidator.Validate(
            new DashboardQuery(AdminPageKey.Overview, Cohort: AnalyticsCohort.Observed14),
            _registry,
            nowUtc);
        Assert.True(observed14Result.IsOk.Value);
        Assert.Equal(AnalyticsCohort.Observed14, observed14Result.Value.Cohort);
        Assert.Equal(UtcTimestamp.From(UtcInstant.From(now.AddDays(-14))), observed14Result.Value.CohortCutoffUtc);

        Result<AnalyticsScope> observed21Result = AnalyticsQueryValidator.Validate(
            new DashboardQuery(AdminPageKey.Overview, Cohort: AnalyticsCohort.Observed21),
            _registry,
            nowUtc);
        Assert.True(observed21Result.IsOk.Value);
        Assert.Equal(AnalyticsCohort.Observed21, observed21Result.Value.Cohort);
        Assert.Equal(UtcTimestamp.From(UtcInstant.From(now.AddDays(-21))), observed21Result.Value.CohortCutoffUtc);

        foreach (AnalyticsCohort badCohort in new[] { (AnalyticsCohort)(-1), (AnalyticsCohort)7, (AnalyticsCohort)999 })
        {
            Result<AnalyticsScope> badResult = AnalyticsQueryValidator.Validate(
                new DashboardQuery(AdminPageKey.Overview, Cohort: badCohort),
                _registry,
                nowUtc);
            Assert.True(badResult.IsError.Value);
            Assert.Equal("analytics.invalid_cohort", badResult.Error.Code.Value);
        }
    }

    [Fact]
    public async Task AdminIngestionStore_records_budget_lineage_and_drift_events_without_aborting_ingestion()
    {
        var options = new AdminOptions { DataRoot = _root };
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(options.LiveDatabasePath)));
        await using var driftLogger = new FieldDriftLogger(FilePathBrand.From(PlainString.From(Path.Combine(_root, "log"))));
        var store = new AdminIngestionStore(factory, _registry, driftLogger);

        var validSummary = new ProjectSummary
        {
            Source = SourceId.Mostaql,
            ProjectId = SiteProjectId.From(PlainLong.From(101)),
            Title = ProjectTitle.From(PlainString.From("Valid range project")),
            Url = ProjectUrl.From(PlainString.From(InertUrlGenerator.Project(SourceId.Mostaql, 101))),
            Budget = BudgetText.From(PlainString.From("$50.00 - $150.00")),
            ProjectStatus = ProjectStatusText.From(PlainString.From("Open")),
            ProposalCount = ProposalCount.From(PlainInt.From(3)),
            Description = PlainString.From("Valid range description"),
            EnrichmentStatus = EnrichmentStatus.Pending,
        };
        var exactDriftSummary = new ProjectSummary
        {
            Source = SourceId.Mostaql,
            ProjectId = SiteProjectId.From(PlainLong.From(102)),
            Title = ProjectTitle.From(PlainString.From("Exact shape drift project")),
            Url = ProjectUrl.From(PlainString.From(InertUrlGenerator.Project(SourceId.Mostaql, 102))),
            Budget = BudgetText.From(PlainString.From("100 $")),
            ProjectStatus = ProjectStatusText.From(PlainString.From("Open")),
            ProposalCount = ProposalCount.From(PlainInt.From(2)),
            Description = PlainString.From("Exact shape drift description"),
            EnrichmentStatus = EnrichmentStatus.Pending,
        };
        var unrecoverableSummary = new ProjectSummary
        {
            Source = SourceId.Mostaql,
            ProjectId = SiteProjectId.From(PlainLong.From(103)),
            Title = ProjectTitle.From(PlainString.From("Unrecoverable budget project")),
            Url = ProjectUrl.From(PlainString.From(InertUrlGenerator.Project(SourceId.Mostaql, 103))),
            Budget = BudgetText.From(PlainString.From("100 £")),
            ProjectStatus = ProjectStatusText.From(PlainString.From("Open")),
            ProposalCount = ProposalCount.From(PlainInt.From(1)),
            Description = PlainString.From("Unrecoverable currency description"),
            EnrichmentStatus = EnrichmentStatus.Pending,
        };

        DiscoveryBatchOutcome outcome = await store.SaveDiscoveryBatchAsync(
            SourceId.Mostaql,
            [validSummary, exactDriftSummary, unrecoverableSummary],
            new HashSet<SourceProjectId>
            {
                new(SourceId.Mostaql, SiteProjectId.From(PlainLong.From(101))),
                new(SourceId.Mostaql, SiteProjectId.From(PlainLong.From(102))),
                new(SourceId.Mostaql, SiteProjectId.From(PlainLong.From(103))),
            },
            AuthMode.Anonymous,
            CancellationToken.None);

        Assert.False(outcome.Fenced.Value);
        Assert.Equal(3, outcome.Seen.Value);

        WorkLease? lease = await store.ClaimNextAsync(SourceId.Mostaql, WorkLane.Discovery, CancellationToken.None);
        Assert.NotNull(lease);
        WorkLease? execLease = await store.StartWorkExecutionAsync(lease, CancellationToken.None);
        Assert.NotNull(execLease);

        var inferredDetails = new ProjectDetails
        {
            Source = SourceId.Mostaql,
            ProjectId = execLease.ProjectId,
            Title = ProjectTitle.From(PlainString.From("Detail inference project")),
            Url = ProjectUrl.From(PlainString.From(InertUrlGenerator.Project(SourceId.Mostaql, execLease.ProjectId.Primitive.Value))),
            Description = PlainString.From("Enriched detail with inferred extraction path"),
            Budget = BudgetText.From(PlainString.From("$50.00 - $150.00")),
            ProjectStatus = ProjectStatusText.From(PlainString.From("Open")),
            DeliveryDays = DurationDays.From(PlainInt.From(7)),
            ProposalCount = ProposalCount.From(PlainInt.From(5)),
            Owner = new Owner
            {
                Source = SourceId.Mostaql,
                OwnerId = OwnerId.From(PlainLong.From(42)),
                Name = PlainString.From("synthetic owner"),
            },
            EnrichmentStatus = EnrichmentStatus.Enriched,
            EnrichedAt = UtcTimestamp.Now(),
            FieldProvenance = new Dictionary<FieldKey, FieldResolution>
            {
                [FieldKey.Budget] = new(PlainString.From("$50.00 - $150.00"), ExtractionPath.Inference, UnitIntervalDouble.From(PlainDouble.From(0.75))),
            },
        };

        CommitOutcome commit = await store.CommitAsync(
            execLease,
            inferredDetails,
            new LifecycleDecision(TrackingState.Active, WorkLane.Discovery, NonNegativeDouble.From(PlainDouble.From(2)), UtcTimestamp.From(UtcInstant.From(DateTimeOffset.UtcNow.AddMinutes(5))), NonNegativeInt.Zero),
            AuthMode.Anonymous,
            CancellationToken.None);
        Assert.True(commit.Committed.Value);

        await driftLogger.FlushAsync();
        Assert.True(driftLogger.WrittenCount.Value >= 3);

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
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        var options = new AdminOptions { DataRoot = _root };
        var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(options.LiveDatabasePath)));
        await using var driftLogger = new FieldDriftLogger(FilePathBrand.From(PlainString.From(Path.Combine(_root, "log"))), clock: clock);
        var store = new AdminIngestionStore(factory, _registry, driftLogger);

        var log = new AnalyticsOperationLog(FilePathBrand.From(PlainString.From(_root)));
        var resources = new AnalyticsResourceProbe(FilePathBrand.From(PlainString.From(_root)));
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
                    ProjectId = SiteProjectId.From(PlainLong.From(201)),
                    Title = ProjectTitle.From(PlainString.From("Mostaql valid")),
                    Url = ProjectUrl.From(PlainString.From(InertUrlGenerator.Project(SourceId.Mostaql, 201))),
                    Budget = BudgetText.From(PlainString.From("$50.00 - $150.00")),
                    ProjectStatus = ProjectStatusText.From(PlainString.From("Open")),
                    ProposalCount = ProposalCount.From(PlainInt.From(3)),
                    Description = PlainString.From("Mostaql valid brief"),
                    DiscoveredAt = UtcTimestamp.From(UtcInstant.From(clock.GetUtcNow().AddHours(-2))),
                },
                new ProjectSummary
                {
                    Source = SourceId.Mostaql,
                    ProjectId = SiteProjectId.From(PlainLong.From(202)),
                    Title = ProjectTitle.From(PlainString.From("Mostaql inferred")),
                    Url = ProjectUrl.From(PlainString.From(InertUrlGenerator.Project(SourceId.Mostaql, 202))),
                    Budget = BudgetText.From(PlainString.From("200 $")),
                    ProjectStatus = ProjectStatusText.From(PlainString.From("Open")),
                    ProposalCount = ProposalCount.From(PlainInt.From(4)),
                    Description = PlainString.From("Mostaql exact brief"),
                    DiscoveredAt = UtcTimestamp.From(UtcInstant.From(clock.GetUtcNow().AddHours(-2))),
                },
                new ProjectSummary
                {
                    Source = SourceId.Mostaql,
                    ProjectId = SiteProjectId.From(PlainLong.From(203)),
                    Title = ProjectTitle.From(PlainString.From("Mostaql unrecoverable")),
                    Url = ProjectUrl.From(PlainString.From(InertUrlGenerator.Project(SourceId.Mostaql, 203))),
                    Budget = BudgetText.From(PlainString.From("100 £")),
                    ProjectStatus = ProjectStatusText.From(PlainString.From("Open")),
                    ProposalCount = ProposalCount.From(PlainInt.From(1)),
                    Description = PlainString.From("Mostaql unrecoverable brief"),
                    DiscoveredAt = UtcTimestamp.From(UtcInstant.From(clock.GetUtcNow().AddHours(-2))),
                },
            ],
            new HashSet<SourceProjectId>(),
            AuthMode.Anonymous,
            CancellationToken.None);

        // Seed Nafezly project with bidders.
        var nafezly = NafezlySource.Instance.Id;
        await store.SaveDiscoveryBatchAsync(
            nafezly,
            [
                new ProjectSummary
                {
                    Source = nafezly,
                    ProjectId = SiteProjectId.From(PlainLong.From(301)),
                    Title = ProjectTitle.From(PlainString.From("Nafezly valid")),
                    Url = ProjectUrl.From(PlainString.From(InertUrlGenerator.Project(nafezly, 301))),
                    Budget = BudgetText.From(PlainString.From("$200.00 - $400.00")),
                    ProjectStatus = ProjectStatusText.From(PlainString.From("Open")),
                    ProposalCount = ProposalCount.From(PlainInt.From(2)),
                    Description = PlainString.From("Nafezly valid brief"),
                    DiscoveredAt = UtcTimestamp.From(UtcInstant.From(clock.GetUtcNow().AddHours(-1))),
                },
            ],
            new HashSet<SourceProjectId> { new(nafezly, SiteProjectId.From(PlainLong.From(301))) },
            AuthMode.Anonymous,
            CancellationToken.None);

        WorkLease? lease = await store.ClaimNextAsync(nafezly, WorkLane.Discovery, CancellationToken.None);
        Assert.NotNull(lease);
        WorkLease? execLease = await store.StartWorkExecutionAsync(lease, CancellationToken.None);
        Assert.NotNull(execLease);

        var nafezlyDetails = new ProjectDetails
        {
            Source = nafezly,
            ProjectId = SiteProjectId.From(PlainLong.From(301)),
            Title = ProjectTitle.From(PlainString.From("Nafezly valid")),
            Url = ProjectUrl.From(PlainString.From(InertUrlGenerator.Project(nafezly, 301))),
            Description = PlainString.From("Nafezly detailed brief with bidder rows"),
            Budget = BudgetText.From(PlainString.From("$200.00 - $400.00")),
            ProjectStatus = ProjectStatusText.From(PlainString.From("Open")),
            DeliveryDays = DurationDays.From(PlainInt.From(7)),
            ProposalCount = ProposalCount.From(PlainInt.From(2)),
            Owner = new Owner
            {
                Source = nafezly,
                OwnerId = OwnerId.From(PlainLong.From(77)),
                Name = PlainString.From("synthetic owner"),
            },
            EnrichmentStatus = EnrichmentStatus.Enriched,
            EnrichedAt = UtcTimestamp.Now(),
            Bidders =
            [
                new ProjectBidder
                {
                    Source = nafezly,
                    SiteProjectId = SiteProjectId.From(PlainLong.From(301)),
                    PerformerKey = PerformerKey.From(PlainString.From("performer-nafezly-1")),
                    DisplayName = NonEmptyString.From(PlainString.From("Performer One")),
                    BidAmount = NonNegativeDecimal.From(PlainDecimal.From(250m)),
                    BidText = NonEmptyString.From(PlainString.From("Can deliver cleanly in 5 days")),
                    DeliveredDays = DurationDays.From(PlainInt.From(5)),
                    State = NonEmptyString.From(PlainString.From("submitted")),
                },
            ],
        };

        CommitOutcome commit = await store.CommitAsync(
            execLease,
            nafezlyDetails,
            new LifecycleDecision(TrackingState.Active, WorkLane.Discovery, NonNegativeDouble.From(PlainDouble.From(2)), UtcTimestamp.From(UtcInstant.From(clock.GetUtcNow().AddMinutes(10))), NonNegativeInt.Zero),
            AuthMode.Anonymous,
            CancellationToken.None);
        Assert.True(commit.Committed.Value);

        Result<ProjectionStatus> refreshed = await projection.RefreshAsync();
        Assert.True(refreshed.IsOk.Value, refreshed.IsError.Value ? refreshed.Error.ToString() : null);
        Assert.Equal(5, refreshed.Value.SchemaVersion.Value);
        Assert.Equal(4, refreshed.Value.ProjectedProjects.Value);

        // Verify unrecoverable rows have NULL budget_mid and are excluded from numeric budget aggregates.
        Result<IReadOnlyList<AnalyticsRow>> aggRows = await projection.QueryRowsAsync(K("""
            SELECT source_id,
                   CAST(AVG(budget_mid) AS DOUBLE) AS avg_mid,
                   CAST(SUM(budget_mid) AS DOUBLE) AS sum_mid
            FROM projection_projects
            WHERE source_id = 'mostaql'
            GROUP BY source_id;
            """), [], PositiveInt.From(PlainInt.From(1)));
        Assert.True(aggRows.IsOk.Value);
        AnalyticsRow mostaqlAgg = Assert.Single(aggRows.Value);
        Assert.Equal(150d, mostaqlAgg.NullableDouble(K("avg_mid"))!.Value.Value, precision: 2);
        Assert.Equal(300d, mostaqlAgg.NullableDouble(K("sum_mid"))!.Value.Value, precision: 2);

        // Verify projection_bidders is populated from project_bidders.
        Result<IReadOnlyList<AnalyticsRow>> bidderRows = await projection.QueryRowsAsync(
            K("SELECT source_id, site_project_id, performer_key, bid_amount FROM projection_bidders;"),
            [],
            PositiveInt.From(PlainInt.From(10)));
        Assert.True(bidderRows.IsOk.Value);
        AnalyticsRow bidder = Assert.Single(bidderRows.Value);
        Assert.Equal("nafezly", bidder.Text(K("source_id")).Value);
        Assert.Equal(301L, bidder.Long(K("site_project_id")).Value);
        Assert.Equal("performer-nafezly-1", bidder.Text(K("performer_key")).Value);
        Assert.Equal(250d, bidder.NullableDouble(K("bid_amount"))!.Value.Value, precision: 2);

        // Verify multi-source DashboardQuery + SourceLineageSummary.
        Result<QueryEnvelope<DashboardPayload>> dashResult = await dashboard.QueryAsync(
            new DashboardQuery(AdminPageKey.Overview, Sources: [NafezlySource.Instance.Id, SourceId.Mostaql]));
        Assert.True(dashResult.IsOk.Value, dashResult.IsError.Value ? dashResult.Error.ToString() : null);
        QueryEnvelope<DashboardPayload> envelope = dashResult.Value;
        Assert.Equal("mostaql,nafezly", envelope.Source?.Value);
        Assert.Equal(4, envelope.SampleCount.Value);
        Assert.NotNull(envelope.SourceLineage);
        Assert.Equal(2, envelope.SourceLineage.Count);

        ISourceDescriptor mostaqlDescriptor = MostaqlSource.Instance;
        ISourceDescriptor nafezlyDescriptor = NafezlySource.Instance;

        SourceLineageSummary mostaqlLineage = Assert.Single(envelope.SourceLineage, s => s.SourceId == SourceId.Mostaql);
        Assert.Equal("USD", mostaqlLineage.CurrencyIso.Primitive.Value);
        Assert.Equal(1L, mostaqlLineage.ValidRows.Value);
        Assert.Equal(1L, mostaqlLineage.InferredDriftRows.Value);
        Assert.Equal(1L, mostaqlLineage.UnrecoverableRows.Value);
        Assert.Equal(mostaqlDescriptor.MinSafePollIntervalSeconds.Primitive.Value, mostaqlLineage.PollFloorSeconds.Primitive.Value);
        Assert.Equal(mostaqlDescriptor.MaxRequestsPerMinute.Primitive.Value, mostaqlLineage.MaxRpm.Primitive.Value);

        SourceLineageSummary nafezlyLineage = Assert.Single(envelope.SourceLineage, s => s.SourceId == NafezlySource.Instance.Id);
        Assert.Equal("USD", nafezlyLineage.CurrencyIso.Primitive.Value);
        Assert.Equal(1L, nafezlyLineage.ValidRows.Value);
        Assert.Equal(0L, nafezlyLineage.InferredDriftRows.Value);
        Assert.Equal(0L, nafezlyLineage.UnrecoverableRows.Value);
        Assert.Equal(nafezlyDescriptor.MinSafePollIntervalSeconds.Primitive.Value, nafezlyLineage.PollFloorSeconds.Primitive.Value);
        Assert.Equal(nafezlyDescriptor.MaxRequestsPerMinute.Primitive.Value, nafezlyLineage.MaxRpm.Primitive.Value);

        // Verify freelancers export backed by projection_bidders.
        Result<ExportFile> freelancersExport = await exports.ExportAsync(
            new ExportRequest(AdminPageKey.Freelancers, ExportFormat.Csv, Sources: [SourceId.Mostaql, NafezlySource.Instance.Id]));
        Assert.True(freelancersExport.IsOk.Value, freelancersExport.IsError.Value ? $"{freelancersExport.Error} Cause: {freelancersExport.Error.Cause}" : null);
        string freelancersCsv = Encoding.UTF8.GetString(freelancersExport.Value.Content);
        Assert.Contains("source_id,performer_key,bids,median_bid,median_days,rating,completed_projects", freelancersCsv, StringComparison.Ordinal);
        Assert.Contains("nafezly,performer-nafezly-1,1,250,5", freelancersCsv, StringComparison.Ordinal);

        // Verify economics export includes canonical lineage columns across both sources.
        Result<ExportFile> economicsExport = await exports.ExportAsync(
            new ExportRequest(AdminPageKey.Economics, ExportFormat.Csv, Sources: [SourceId.Mostaql, NafezlySource.Instance.Id]));
        Assert.True(economicsExport.IsOk.Value, economicsExport.IsError.Value ? $"{economicsExport.Error} Cause: {economicsExport.Error.Cause}" : null);
        string economicsCsv = Encoding.UTF8.GetString(economicsExport.Value.Content);
        Assert.Contains("budget_shape,budget_currency_iso,budget_billing_unit,budget_quality_status", economicsCsv, StringComparison.Ordinal);
        Assert.Contains("mostaql:201", economicsCsv, StringComparison.Ordinal);
        Assert.Contains("mostaql:203", economicsCsv, StringComparison.Ordinal);
        Assert.Contains("nafezly:301", economicsCsv, StringComparison.Ordinal);

        // Verify BudgetBandProfile English label rendering parity in DashboardPageReader.
        Result<QueryEnvelope<DashboardPayload>> economicsDash = await dashboard.QueryAsync(
            new DashboardQuery(AdminPageKey.Economics, Sources: [SourceId.Mostaql, NafezlySource.Instance.Id]));
        Assert.True(economicsDash.IsOk.Value, economicsDash.IsError.Value ? economicsDash.Error.ToString() : null);
        Assert.Contains(economicsDash.Value.Data.Series, s => string.Equals(s.Label.Value, "Tier <100 (%)", StringComparison.Ordinal));
        Assert.Contains(economicsDash.Value.Data.Series, s => string.Equals(s.Label.Value, "Tier 100–499 (%)", StringComparison.Ordinal));
        Assert.Contains(economicsDash.Value.Data.Series, s => string.Equals(s.Label.Value, "Tier 500–999 (%)", StringComparison.Ordinal));
        Assert.Contains(economicsDash.Value.Data.Series, s => string.Equals(s.Label.Value, "Tier 1000+ (%)", StringComparison.Ordinal));
        Assert.Contains(economicsDash.Value.Data.Categories, c => c.Label.Value.EndsWith("· 100–499", StringComparison.Ordinal));
        Assert.Contains(economicsDash.Value.Data.Categories, c => c.Label.Value.EndsWith("· Unknown", StringComparison.Ordinal));

        Result<QueryEnvelope<DashboardPayload>> freelancersDash = await dashboard.QueryAsync(
            new DashboardQuery(AdminPageKey.Freelancers, Sources: [SourceId.Mostaql, NafezlySource.Instance.Id]));
        Assert.True(freelancersDash.IsOk.Value, freelancersDash.IsError.Value ? freelancersDash.Error.ToString() : null);
        SeriesDataset qualityMix = Assert.Single(freelancersDash.Value.Data.Series, s => string.Equals(s.Label.Value, "5.0★ rating (%)", StringComparison.Ordinal));
        Assert.Equal(
            BudgetBandProfile.Profiles.Select(p => BudgetBandProfile.ResolveLabel(p.BandKey, LanguageTag.English).Value).ToArray(),
            qualityMix.Points.Select(p => p.Label.Value).ToArray());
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

}

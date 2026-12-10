using System.Globalization;
using MostaqlK.Admin.Contracts;
using MostaqlK.Core;
using MostaqlK.Core.Business;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Analytics;

public sealed record DashboardPageResult(
    DashboardPayload Payload,
    string Definition,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Insights,
    bool IsPartial = false,
    bool IsUnavailable = false);

public sealed class DashboardPageReader(IAnalyticsProjection projection, AnalyticsReadLease readLease)
{
    public async Task<Result<DashboardPageResult>> ReadAsync(
        AnalyticsScope scope,
        int sampleCount,
        ProjectionStatus projectionStatus,
        SourceRegistry registry,
        AnalyticsResourceSnapshot resources,
        CancellationToken cancellationToken)
    {
        try
        {
            var cards = new List<MetricCard>();
            var series = new List<SeriesDataset>();
            var categories = new List<CategoryValue>();
            var insights = new List<string>();
            var warnings = new List<string>();
            DataTable? table;
            string definition;
            var isPartial = false;
            var isUnavailable = false;

            switch (scope.Page)
            {
                case "overview":
                    (table, definition, isPartial) = await ReadOverviewAsync(scope, sampleCount, cards, series, categories, insights, registry).ConfigureAwait(false);
                    break;
                case "lifecycle":
                    (table, definition, isPartial) = await ReadLifecycleAsync(scope, sampleCount, cards, series, insights).ConfigureAwait(false);
                    warnings.Add("Lifecycle history contains immutable Admin snapshot observations and recorded status transitions.");
                    break;
                case "economics":
                    (table, definition, isPartial) = await ReadEconomicsAsync(scope, cards, series, categories, registry).ConfigureAwait(false);
                    warnings.Add("GMV is estimated posted/awarded budget midpoint. Amounts remain separated by source currency.");
                    break;
                case "skills":
                    (table, definition, isPartial) = await ReadSkillsAsync(scope, cards, series, categories, insights).ConfigureAwait(false);
                    warnings.Add($"Skill groups below {AnalyticsLimits.MinimumProjectSample} distinct projects are suppressed.");
                    break;
                case "clients":
                    (table, definition, isPartial) = await ReadClientsAsync(scope, cards, series, insights).ConfigureAwait(false);
                    warnings.Add("Client views are aggregate and pseudonymous; names, profile URLs, and avatars are not projected or exported.");
                    warnings.Add($"Owner groups below {AnalyticsLimits.MinimumProjectSample} distinct projects are suppressed.");
                    break;
                case "freelancers":
                    (table, definition, isPartial, isUnavailable) = await ReadFreelancersAsync(scope, cards, series, insights).ConfigureAwait(false);
                    if (isUnavailable)
                    {
                        warnings.Add("No bidder observations exist in the current scope yet.");
                    }
                    else
                    {
                        warnings.Add("Bidder views are aggregate and pseudonymous; identifiable profile links are not exposed.");
                    }

                    break;
                case "timing":
                    (table, definition, isPartial) = await ReadTimingAsync(scope, cards, series, insights).ConfigureAwait(false);
                    warnings.Add("Heatmaps use UTC first-observation time (discovered_at).");
                    break;
                case "content":
                    (table, definition, isPartial) = await ReadContentAsync(scope, cards, series, categories, insights).ConfigureAwait(false);
                    warnings.Add("Brief word counts are computed from at most the first 100,000 description characters.");
                    break;
                case "scoring":
                    (table, definition, isPartial) = await ReadScoringAsync(scope, sampleCount, cards, series, insights).ConfigureAwait(false);
                    warnings.Add("Evidence score reflects deterministic completeness criteria combined with observed fill calibration.");
                    break;
                case "telemetry":
                    (table, definition, isPartial) = await ReadTelemetryAsync(scope, projectionStatus, cards, series, insights).ConfigureAwait(false);
                    break;
                case "settings":
                    (table, definition, isPartial) = await ReadSettingsAsync(projectionStatus, resources, cards, series, warnings).ConfigureAwait(false);
                    break;
                default:
                    return Result<DashboardPageResult>.Err(AnalyticsErrors.InvalidPage(scope.Page));
            }

            if (sampleCount == 0 && scope.Page is not ("settings" or "freelancers"))
            {
                insights.Add("No authoritative project rows match this source, date range, cohort, and filter set.");
            }

            return Result<DashboardPageResult>.Ok(new DashboardPageResult(
                new DashboardPayload(cards, series, categories, table, insights),
                definition, warnings, insights, isPartial, isUnavailable));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Result<DashboardPageResult>.Err(AnalyticsErrors.ProjectionUnavailable("Dashboard page query", exception));
        }
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadOverviewAsync(
        AnalyticsScope scope,
        int sampleCount,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<CategoryValue> categories,
        List<string> insights,
        SourceRegistry registry)
    {
        var predicate = scope.ProjectPredicate("p");
        var rows = await QueryAsync($"""
            SELECT p.source_id,
                   CAST(COUNT(*) AS BIGINT) AS projects,
                   CAST(COUNT(*) FILTER (WHERE p.budget_mid IS NOT NULL) AS BIGINT) AS budget_known,
                   CAST(COUNT(*) FILTER (WHERE lower(p.enrichment_status) = 'enriched') AS BIGINT) AS enriched,
                   CAST(COUNT(*) FILTER (WHERE p.proposal_count IS NOT NULL) AS BIGINT) AS proposals_known,
                   CAST(COUNT(*) FILTER (WHERE lower(COALESCE(p.project_status, '')) IN ('in_progress', 'completed', 'awarded', 'closed')) AS BIGINT) AS awarded_like,
                   CAST(MEDIAN(p.budget_mid) AS DOUBLE) AS median_budget,
                   CAST(MEDIAN(p.proposal_count) AS DOUBLE) AS median_proposals
            FROM projection_projects p
            WHERE {predicate}
            GROUP BY p.source_id ORDER BY p.source_id;
            """, scope.Parameters()).ConfigureAwait(false);

        var timeToHireRows = await QueryAsync($"""
            WITH award_events AS (
                SELECT e.source_id, e.project_key, MIN(e.observed_at) AS awarded_at
                FROM projection_lifecycle_events e
                WHERE lower(COALESCE(e.new_status, '')) IN ('in_progress', 'completed', 'awarded')
                GROUP BY e.source_id, e.project_key
            )
            SELECT CAST(COUNT(*) AS BIGINT) AS n_awards,
                   CAST(MEDIAN(EXTRACT(EPOCH FROM (a.awarded_at - p.discovered_at)) / 3600.0) AS DOUBLE) AS median_hours
            FROM projection_projects p
            JOIN award_events a ON a.source_id = p.source_id AND a.project_key = p.project_key
            WHERE {predicate} AND a.awarded_at >= p.discovered_at;
            """, scope.Parameters()).ConfigureAwait(false);

        var nAwards = timeToHireRows.FirstOrDefault()?.Long("n_awards") ?? 0;
        var medianHireHours = timeToHireRows.FirstOrDefault()?.NullableDouble("median_hours");
        var totalAwardedLike = rows.Sum(r => r.Long("awarded_like"));
        var fillRate = sampleCount > 0 ? Math.Round((double)totalAwardedLike * 100d / sampleCount, 1) : 0d;

        cards.Add(new MetricCard("projects", "Projects in scope", sampleCount.ToString(CultureInfo.InvariantCulture),
            Definition: "Count of distinct composite source/site project rows matching all filters."));
        cards.Add(new MetricCard("fill_rate", "Observed fill rate",
            sampleCount > 0 ? $"{fillRate:0.0}%" : "—",
            Status: sampleCount >= AnalyticsLimits.MinimumProjectSample ? "positive" : "neutral",
            Definition: "Percentage of projects in scope that reached awarded, in-progress, or completed state."));
        cards.Add(new MetricCard("median_time_to_hire", "Median time-to-hire",
            medianHireHours.HasValue && nAwards > 0 ? $"{medianHireHours.Value:0.0} hrs" : "—",
            Status: nAwards > 0 ? "neutral" : "insufficient",
            Definition: "Median elapsed hours from first discovery to first observed award transition."));

        foreach (var row in rows)
        {
            var source = row.Text("source_id");
            var label = SourceLabel(registry, source);
            var budgetSample = row.Long("budget_known");
            cards.Add(new MetricCard($"median_budget_{source}", $"{label} median budget",
                FormatMoney(row.NullableDouble("median_budget"), Currency(registry, source), budgetSample),
                Status: MetricStatus(budgetSample),
                Definition: $"Median of parsed raw budget midpoints in {Currency(registry, source)}; minimum {AnalyticsLimits.MinimumProjectSample} projects with a parseable budget."));
            cards.Add(new MetricCard($"enriched_{source}", $"{label} enriched", row.Long("enriched").ToString(CultureInfo.InvariantCulture),
                Definition: "Count where enrichment_status equals Enriched; descriptive count with no minimum sample."));
        }

        var weekly = await QueryAsync($"""
            WITH award_events AS (
                SELECT e.source_id, e.project_key, MIN(e.observed_at) AS awarded_at
                FROM projection_lifecycle_events e
                WHERE lower(COALESCE(e.new_status, '')) IN ('in_progress', 'completed', 'awarded')
                GROUP BY e.source_id, e.project_key
            )
            SELECT CAST(date_trunc('week', p.discovered_at) AS DATE) AS bucket,
                   CAST(COUNT(*) AS BIGINT) AS projects,
                   CAST(COUNT(*) FILTER (WHERE a.awarded_at IS NOT NULL OR lower(COALESCE(p.project_status, '')) IN ('in_progress', 'completed', 'awarded')) AS BIGINT) AS awards,
                   CAST(COUNT(*) FILTER (WHERE a.awarded_at IS NOT NULL AND a.awarded_at <= p.discovered_at + INTERVAL '24 hours') AS BIGINT) AS same_day_awards
            FROM projection_projects p
            LEFT JOIN award_events a ON a.source_id = p.source_id AND a.project_key = p.project_key
            WHERE {predicate}
            GROUP BY bucket ORDER BY bucket LIMIT 512;
            """, scope.Parameters()).ConfigureAwait(false);

        var postedPoints = new List<SeriesPoint>();
        var awardPoints = new List<SeriesPoint>();
        var sameDayRatePoints = new List<SeriesPoint>();
        foreach (var row in weekly)
        {
            var label = FormatDateBucket(row.Text("bucket"));
            var total = row.Decimal("projects");
            var awards = row.Decimal("awards");
            var sameDay = row.Decimal("same_day_awards");
            var rate = total > 0 ? Math.Round(sameDay * 100m / total, 1) : 0m;
            postedPoints.Add(new SeriesPoint(label, total));
            awardPoints.Add(new SeriesPoint(label, awards));
            sameDayRatePoints.Add(new SeriesPoint(label, rate));
        }

        series.Add(new SeriesDataset("First-observed projects", postedPoints));
        series.Add(new SeriesDataset("Awards occurring", awardPoints));
        series.Add(new SeriesDataset("Same-day award rate (%)", sameDayRatePoints));

        var statuses = await QueryAsync($"""
            SELECT p.source_id, COALESCE(NULLIF(p.project_status, ''), 'unknown') AS status,
                   CAST(COUNT(*) AS BIGINT) AS projects
            FROM projection_projects p WHERE {predicate}
            GROUP BY p.source_id, status ORDER BY projects DESC LIMIT 20;
            """, scope.Parameters()).ConfigureAwait(false);
        categories.AddRange(statuses.Select(row => new CategoryValue(
            $"{SourceLabel(registry, row.Text("source_id"))} · {row.Text("status")}", row.Decimal("projects"))));
        if (rows.Count > 0)
        {
            var largest = rows.OrderByDescending(row => row.Long("projects")).First();
            insights.Add($"{SourceLabel(registry, largest.Text("source_id"))} contributes {largest.Long("projects")} of {sampleCount} matching projects.");
        }

        var table = new DataTable(
            [
                new TableColumn("source", "Source"), new TableColumn("projects", "Projects", "numeric"),
                new TableColumn("budget_known", "Budget known", "numeric"), new TableColumn("enriched", "Enriched", "numeric"),
                new TableColumn("median_budget", "Median budget", "numeric"), new TableColumn("median_proposals", "Median proposals", "numeric"),
            ],
            rows.Select(row => new TableRow(new Dictionary<string, string?>
            {
                ["source"] = SourceLabel(registry, row.Text("source_id")),
                ["projects"] = row.Long("projects").ToString(CultureInfo.InvariantCulture),
                ["budget_known"] = row.Long("budget_known").ToString(CultureInfo.InvariantCulture),
                ["enriched"] = row.Long("enriched").ToString(CultureInfo.InvariantCulture),
                ["median_budget"] = FormatMoney(row.NullableDouble("median_budget"), Currency(registry, row.Text("source_id")), row.Long("budget_known")),
                ["median_proposals"] = FormatThreshold(row.NullableDouble("median_proposals"), row.Long("proposals_known")),
                ["sort:projects"] = SortValue(row.Long("projects")),
                ["sort:budget_known"] = SortValue(row.Long("budget_known")),
                ["sort:enriched"] = SortValue(row.Long("enriched")),
                ["sort:median_budget"] = row.Long("budget_known") >= AnalyticsLimits.MinimumProjectSample ? SortValue(row.NullableDouble("median_budget")) : null,
                ["sort:median_proposals"] = row.Long("proposals_known") >= AnalyticsLimits.MinimumProjectSample ? SortValue(row.NullableDouble("median_proposals")) : null,
            })).ToArray(), rows.Count, Math.Min(20, AnalyticsLimits.MaxDashboardRows));

        var isPartial = sampleCount > 0 && postedPoints.Count == 0;
        return (table, "Overview counts, award velocity, and per-source descriptive medians. Financial values are never summed across currencies.", isPartial);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadLifecycleAsync(
        AnalyticsScope scope,
        int sampleCount,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<string> insights)
    {
        var obsPredicate = scope.ProjectPredicate("o");
        var projPredicate = scope.ProjectPredicate("p");
        var observations = await QueryAsync($"""
            SELECT CAST(COUNT(*) AS BIGINT) AS observations,
                   CAST(COUNT(DISTINCT project_key) AS BIGINT) AS observed_projects,
                   CAST(MEDIAN(proposal_count) AS DOUBLE) AS median_proposals
            FROM analytics_observations o WHERE {obsPredicate};
            """, scope.Parameters()).ConfigureAwait(false);
        var obsRow = observations.FirstOrDefault();
        var observationCount = obsRow?.Long("observations") ?? 0;
        var observedProjects = obsRow?.Long("observed_projects") ?? 0;

        var awardStats = await QueryAsync($"""
            WITH award_events AS (
                SELECT e.source_id, e.project_key, MIN(e.observed_at) AS awarded_at
                FROM projection_lifecycle_events e
                WHERE lower(COALESCE(e.new_status, '')) IN ('in_progress', 'completed', 'awarded')
                GROUP BY e.source_id, e.project_key
            )
            SELECT CASE WHEN p.budget_mid < 200 THEN '<200'
                        WHEN p.budget_mid < 600 THEN '200–599'
                        WHEN p.budget_mid < 1200 THEN '600–1199'
                        ELSE '1200+' END AS tier,
                   CAST(COUNT(*) AS BIGINT) AS n,
                   CAST(MIN(EXTRACT(EPOCH FROM (a.awarded_at - p.discovered_at)) / 3600.0) AS DOUBLE) AS min_h,
                   CAST(QUANTILE_CONT(EXTRACT(EPOCH FROM (a.awarded_at - p.discovered_at)) / 3600.0, 0.25) AS DOUBLE) AS q1_h,
                   CAST(MEDIAN(EXTRACT(EPOCH FROM (a.awarded_at - p.discovered_at)) / 3600.0) AS DOUBLE) AS med_h,
                   CAST(QUANTILE_CONT(EXTRACT(EPOCH FROM (a.awarded_at - p.discovered_at)) / 3600.0, 0.75) AS DOUBLE) AS q3_h,
                   CAST(MAX(EXTRACT(EPOCH FROM (a.awarded_at - p.discovered_at)) / 3600.0) AS DOUBLE) AS max_h
            FROM projection_projects p
            JOIN award_events a ON a.source_id = p.source_id AND a.project_key = p.project_key
            WHERE {projPredicate} AND p.budget_mid IS NOT NULL AND a.awarded_at >= p.discovered_at
            GROUP BY tier ORDER BY MIN(p.budget_mid);
            """, scope.Parameters()).ConfigureAwait(false);

        var overallMedianHours = awardStats.Count > 0 ? awardStats.Average(r => r.NullableDouble("med_h") ?? 0d) : (double?)null;

        cards.Add(new MetricCard("observations", "Projection observations", observationCount.ToString(CultureInfo.InvariantCulture),
            Definition: "Distinct immutable snapshot events recorded by the authoritative Admin store."));
        cards.Add(new MetricCard("observed_projects", "Projects with observations", observedProjects.ToString(CultureInfo.InvariantCulture),
            Definition: "Distinct composite project keys in the observation view."));
        cards.Add(new MetricCard("median_proposals", "Median observed proposals",
            FormatThreshold(obsRow?.NullableDouble("median_proposals"), observedProjects),
            Status: MetricStatus(observedProjects),
            Definition: $"Median proposal_count across observations; minimum {AnalyticsLimits.MinimumProjectSample} distinct projects."));
        cards.Add(new MetricCard("time_to_hire", "Median time-to-hire",
            overallMedianHours.HasValue ? $"{overallMedianHours.Value:0.0} hrs" : "—",
            Status: overallMedianHours.HasValue ? "positive" : "insufficient",
            Definition: "Median hours from discovery to recorded award event across tiered projects."));

        // 1. Survival curve (3 stepline series: Low <500, Mid 500-999, High 1000+)
        var survivalData = await QueryAsync($"""
            WITH project_end AS (
                SELECT p.project_key,
                       p.discovered_at,
                       CASE WHEN p.budget_mid < 500 THEN 'Budget <500'
                            WHEN p.budget_mid < 1000 THEN 'Budget 500–999'
                            ELSE 'Budget 1000+' END AS tier,
                       CASE WHEN lower(COALESCE(p.project_status, '')) = 'open' THEN 999999.0
                            ELSE COALESCE(
                                (SELECT MIN(EXTRACT(EPOCH FROM (e.observed_at - p.discovered_at)) / 3600.0)
                                 FROM projection_lifecycle_events e
                                 WHERE e.project_key = p.project_key
                                   AND lower(COALESCE(e.new_status, '')) IN ('in_progress', 'completed', 'awarded', 'closed', 'cancelled')
                                   AND e.observed_at >= p.discovered_at),
                                GREATEST(1.0, EXTRACT(EPOCH FROM (COALESCE(p.observed_at, p.discovered_at) - p.discovered_at)) / 3600.0)
                            ) END AS close_hours
                FROM projection_projects p
                WHERE {projPredicate}
            )
            SELECT tier,
                   CAST(COUNT(*) AS BIGINT) AS total,
                   CAST(COUNT(*) FILTER (WHERE close_hours > 0) AS BIGINT) AS h0,
                   CAST(COUNT(*) FILTER (WHERE close_hours > 6) AS BIGINT) AS h6,
                   CAST(COUNT(*) FILTER (WHERE close_hours > 12) AS BIGINT) AS h12,
                   CAST(COUNT(*) FILTER (WHERE close_hours > 24) AS BIGINT) AS h24,
                   CAST(COUNT(*) FILTER (WHERE close_hours > 48) AS BIGINT) AS h48,
                   CAST(COUNT(*) FILTER (WHERE close_hours > 72) AS BIGINT) AS h72,
                   CAST(COUNT(*) FILTER (WHERE close_hours > 168) AS BIGINT) AS h168,
                   CAST(COUNT(*) FILTER (WHERE close_hours > 336) AS BIGINT) AS h336
            FROM project_end
            GROUP BY tier;
            """, scope.Parameters()).ConfigureAwait(false);

        string[] ageLabels = ["0h", "6h", "12h", "24h", "48h", "72h", "7d", "14d"];
        string[] ageCols = ["h0", "h6", "h12", "h24", "h48", "h72", "h168", "h336"];
        string[] tiers = ["Budget <500", "Budget 500–999", "Budget 1000+"];
        foreach (var tier in tiers)
        {
            var match = survivalData.FirstOrDefault(r => r.Text("tier") == tier);
            var total = match?.Long("total") ?? 0;
            var points = ageLabels.Select((lbl, idx) =>
            {
                decimal? pct = total > 0 ? Math.Round((decimal)match!.Long(ageCols[idx]) * 100m / total, 1) : null;
                return new SeriesPoint(lbl, pct);
            }).ToArray();
            series.Add(new SeriesDataset($"{tier} survival (%)", points));
        }

        // 2. Proposal velocity (2 area series: Median & P75 cumulative proposals by age bucket)
        var velocityRows = await QueryAsync($"""
            WITH bucketed AS (
                SELECT o.proposal_count,
                       CASE WHEN EXTRACT(EPOCH FROM (o.observed_at - o.discovered_at)) / 3600.0 < 1 THEN 0
                            WHEN EXTRACT(EPOCH FROM (o.observed_at - o.discovered_at)) / 3600.0 < 6 THEN 1
                            WHEN EXTRACT(EPOCH FROM (o.observed_at - o.discovered_at)) / 3600.0 < 24 THEN 2
                            WHEN EXTRACT(EPOCH FROM (o.observed_at - o.discovered_at)) / 3600.0 < 72 THEN 3
                            ELSE 4 END AS age_idx
                FROM analytics_observations o
                WHERE {obsPredicate} AND o.proposal_count IS NOT NULL AND o.discovered_at IS NOT NULL
            )
            SELECT age_idx,
                   CAST(MEDIAN(proposal_count) AS DOUBLE) AS med_p,
                   CAST(QUANTILE_CONT(proposal_count, 0.75) AS DOUBLE) AS p75_p
            FROM bucketed
            GROUP BY age_idx ORDER BY age_idx;
            """, scope.Parameters()).ConfigureAwait(false);

        (int Idx, string Label)[] velocityBuckets = [(0, "<1h"), (1, "1–6h"), (2, "6–24h"), (3, "1–3d"), (4, "3d+")];
        var medPoints = velocityBuckets.Select(b =>
        {
            var r = velocityRows.FirstOrDefault(row => row.Int("age_idx") == b.Idx);
            return new SeriesPoint(b.Label, r?.NullableDecimal("med_p"));
        }).ToArray();
        var p75Points = velocityBuckets.Select(b =>
        {
            var r = velocityRows.FirstOrDefault(row => row.Int("age_idx") == b.Idx);
            return new SeriesPoint(b.Label, r?.NullableDecimal("p75_p"));
        }).ToArray();
        series.Add(new SeriesDataset("Median cumulative proposals", medPoints));
        series.Add(new SeriesDataset("P75 cumulative proposals", p75Points));

        // 3. Status Outcomes (1 outcome bar series)
        var outcomeRows = await QueryAsync($"""
            SELECT COALESCE(NULLIF(lower(p.project_status), ''), 'unknown') AS status,
                   CAST(COUNT(*) AS BIGINT) AS projects
            FROM projection_projects p
            WHERE {projPredicate}
            GROUP BY status ORDER BY projects DESC;
            """, scope.Parameters()).ConfigureAwait(false);
        series.Add(new SeriesDataset("Status outcomes", outcomeRows.Select(r =>
            new SeriesPoint(r.Text("status"), r.Decimal("projects"))).ToArray()));

        // 4. Time-to-Hire Distribution BoxPlot (1 boxplot series)
        var boxPoints = awardStats.Select(r =>
            new SeriesPoint(
                r.Text("tier"),
                Math.Round(r.Decimal("med_h"), 1),
                Min: Math.Round(r.Decimal("min_h"), 1),
                Q1: Math.Round(r.Decimal("q1_h"), 1),
                Q3: Math.Round(r.Decimal("q3_h"), 1),
                Max: Math.Round(r.Decimal("max_h"), 1))).ToArray();
        series.Add(new SeriesDataset("Time-to-hire hours", boxPoints));

        var latest = await QueryAsync($"""
            SELECT project_key, source_id, observed_at, project_status, proposal_count,
                   budget_mid, enrichment_status
            FROM (
                SELECT o.*, ROW_NUMBER() OVER (PARTITION BY o.project_key ORDER BY o.observed_at DESC) AS position
                FROM analytics_observations o WHERE {obsPredicate}
            ) latest
            WHERE position = 1 ORDER BY observed_at DESC LIMIT 100;
            """, scope.Parameters(), 100).ConfigureAwait(false);
        if (observationCount > 0)
        {
            insights.Add($"{observationCount} immutable snapshot observations cover {observedProjects} composite project keys.");
        }

        var table = new DataTable(
            [
                new TableColumn("project_key", "Project key"), new TableColumn("source", "Source"),
                new TableColumn("observed_at", "Observed at (UTC)"), new TableColumn("status", "Status"),
                new TableColumn("proposals", "Proposals", "numeric"), new TableColumn("budget_mid", "Budget midpoint (source currency)", "numeric"),
                new TableColumn("enrichment", "Enrichment"),
            ],
            latest.Select(row => new TableRow(new Dictionary<string, string?>
            {
                ["project_key"] = row.Text("project_key"),
                ["source"] = row.Text("source_id"),
                ["observed_at"] = row.NullableUtcDateTime("observed_at") is { } observed ? CanonicalTimestamp.FormatUtc(observed) : null,
                ["status"] = row.NullableText("project_status"),
                ["proposals"] = row.Long("proposal_count").ToString(CultureInfo.InvariantCulture),
                ["budget_mid"] = row.NullableDecimal("budget_mid")?.ToString(CultureInfo.InvariantCulture),
                ["enrichment"] = row.Text("enrichment_status"),
                ["sort:proposals"] = SortValue(row.Long("proposal_count")),
                ["sort:budget_mid"] = SortValue(row.NullableDecimal("budget_mid")),
            })).ToArray(), latest.Count, 100);

        var isPartial = sampleCount > 0 && (boxPoints.Length == 0 || !survivalData.Any() || !velocityRows.Any());
        return (table, "Lifecycle survival, proposal velocity, status outcomes, and time-to-hire quantiles across observed projects.", isPartial);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadEconomicsAsync(
        AnalyticsScope scope,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<CategoryValue> categories,
        SourceRegistry registry)
    {
        var predicate = scope.ProjectPredicate("p");
        var rows = await QueryAsync($"""
            SELECT p.source_id,
                   CAST(COUNT(*) FILTER (WHERE p.budget_mid IS NOT NULL) AS BIGINT) AS budget_known,
                   CAST(MEDIAN(p.budget_mid) AS DOUBLE) AS median_budget,
                   CAST(SUM(p.budget_mid) AS DOUBLE) AS estimated_gmv,
                   CAST(COUNT(*) FILTER (WHERE p.delivery_days IS NOT NULL) AS BIGINT) AS delivery_known,
                   CAST(MEDIAN(p.delivery_days) AS DOUBLE) AS median_delivery_days
            FROM projection_projects p WHERE {predicate} GROUP BY p.source_id ORDER BY p.source_id;
            """, scope.Parameters()).ConfigureAwait(false);
        foreach (var row in rows)
        {
            var source = row.Text("source_id");
            var known = row.Long("budget_known");
            var currency = Currency(registry, source);
            cards.Add(new MetricCard($"estimated_gmv_{source}", $"{SourceLabel(registry, source)} estimated posted GMV",
                FormatMoney(row.NullableDouble("estimated_gmv"), currency, known),
                Status: MetricStatus(known),
                Definition: $"Sum of parsed budget midpoints in {currency}; descriptive posted estimate, minimum {AnalyticsLimits.MinimumProjectSample} parseable budgets. Never realized revenue."));
            cards.Add(new MetricCard($"median_delivery_{source}", $"{SourceLabel(registry, source)} median delivery",
                FormatThreshold(row.NullableDouble("median_delivery_days"), row.Long("delivery_known"), " days"),
                Status: MetricStatus(row.Long("delivery_known")),
                Definition: $"Median requested delivery_days; minimum {AnalyticsLimits.MinimumProjectSample} projects with a known delivery duration."));
        }

        // 1. Calendar Estimated GMV Flow (3 grouped bar series: Posted, Awarded, Completed)
        var gmvWeekly = await QueryAsync($"""
            SELECT CAST(date_trunc('week', p.discovered_at) AS DATE) AS bucket,
                   CAST(COALESCE(SUM(p.budget_mid), 0) AS DOUBLE) AS posted_gmv,
                   CAST(COALESCE(SUM(p.budget_mid) FILTER (WHERE lower(COALESCE(p.project_status, '')) IN ('in_progress', 'completed', 'awarded')), 0) AS DOUBLE) AS awarded_gmv,
                   CAST(COALESCE(SUM(p.budget_mid) FILTER (WHERE lower(COALESCE(p.project_status, '')) = 'completed'), 0) AS DOUBLE) AS completed_gmv
            FROM projection_projects p
            WHERE {predicate} AND p.budget_mid IS NOT NULL
            GROUP BY bucket ORDER BY bucket LIMIT 512;
            """, scope.Parameters()).ConfigureAwait(false);

        series.Add(new SeriesDataset("Posted estimated GMV", gmvWeekly.Select(r => new SeriesPoint(FormatDateBucket(r.Text("bucket")), Math.Round(r.Decimal("posted_gmv"), 0))).ToArray()));
        series.Add(new SeriesDataset("Awarded estimated GMV", gmvWeekly.Select(r => new SeriesPoint(FormatDateBucket(r.Text("bucket")), Math.Round(r.Decimal("awarded_gmv"), 0))).ToArray()));
        series.Add(new SeriesDataset("Completed estimated GMV", gmvWeekly.Select(r => new SeriesPoint(FormatDateBucket(r.Text("bucket")), Math.Round(r.Decimal("completed_gmv"), 0))).ToArray()));

        // 2. Budget Tier Migration (5 stacked percent-area series)
        var tierWeekly = await QueryAsync($"""
            SELECT CAST(date_trunc('week', p.discovered_at) AS DATE) AS bucket,
                   CAST(COUNT(*) AS BIGINT) AS total,
                   CAST(COUNT(*) FILTER (WHERE p.budget_band = '{BudgetBandKey.Lt100}') AS BIGINT) AS lt_100,
                   CAST(COUNT(*) FILTER (WHERE p.budget_band = '{BudgetBandKey.Band100To499}') AS BIGINT) AS b_100_499,
                   CAST(COUNT(*) FILTER (WHERE p.budget_band = '{BudgetBandKey.Band500To999}') AS BIGINT) AS b_500_999,
                   CAST(COUNT(*) FILTER (WHERE p.budget_band = '{BudgetBandKey.Gte1000}') AS BIGINT) AS gte_1000,
                   CAST(COUNT(*) FILTER (WHERE p.budget_band IS NULL OR p.budget_band NOT IN ('{BudgetBandKey.Lt100}', '{BudgetBandKey.Band100To499}', '{BudgetBandKey.Band500To999}', '{BudgetBandKey.Gte1000}')) AS BIGINT) AS unk
            FROM projection_projects p
            WHERE {predicate}
            GROUP BY bucket ORDER BY bucket LIMIT 512;
            """, scope.Parameters()).ConfigureAwait(false);

        SeriesPoint[] SharePoints(string col) => tierWeekly.Select(r =>
        {
            var tot = r.Decimal("total");
            return new SeriesPoint(FormatDateBucket(r.Text("bucket")), tot > 0 ? Math.Round(r.Decimal(col) * 100m / tot, 1) : 0m);
        }).ToArray();

        series.Add(new SeriesDataset($"Tier {BudgetBandProfile.ResolveLabel(BudgetBandKey.Lt100, LanguageTag.English)} (%)", SharePoints("lt_100")));
        series.Add(new SeriesDataset($"Tier {BudgetBandProfile.ResolveLabel(BudgetBandKey.Band100To499, LanguageTag.English)} (%)", SharePoints("b_100_499")));
        series.Add(new SeriesDataset($"Tier {BudgetBandProfile.ResolveLabel(BudgetBandKey.Band500To999, LanguageTag.English)} (%)", SharePoints("b_500_999")));
        series.Add(new SeriesDataset($"Tier {BudgetBandProfile.ResolveLabel(BudgetBandKey.Gte1000, LanguageTag.English)} (%)", SharePoints("gte_1000")));
        series.Add(new SeriesDataset("Tier Unknown (%)", SharePoints("unk")));

        var bands = await QueryAsync($"""
            SELECT p.source_id, COALESCE(p.budget_band, 'unknown') AS band,
                   CAST(COUNT(*) AS BIGINT) AS projects
            FROM projection_projects p WHERE {predicate}
            GROUP BY p.source_id, band ORDER BY projects DESC LIMIT 20;
            """, scope.Parameters()).ConfigureAwait(false);
        categories.AddRange(bands.Select(row => new CategoryValue(
            $"{SourceLabel(registry, row.Text("source_id"))} · {BandLabel(row.Text("band"))}", row.Decimal("projects"))));

        var table = new DataTable(
            [new TableColumn("source", "Source"), new TableColumn("budget_known", "Parseable budgets", "numeric"),
                new TableColumn("median_budget", "Median midpoint", "numeric"), new TableColumn("estimated_gmv", "Estimated posted GMV", "numeric"),
                new TableColumn("median_delivery_days", "Median delivery days", "numeric")],
            rows.Select(row => new TableRow(new Dictionary<string, string?>
            {
                ["source"] = SourceLabel(registry, row.Text("source_id")),
                ["budget_known"] = row.Long("budget_known").ToString(CultureInfo.InvariantCulture),
                ["median_budget"] = FormatMoney(row.NullableDouble("median_budget"), Currency(registry, row.Text("source_id")), row.Long("budget_known")),
                ["estimated_gmv"] = FormatMoney(row.NullableDouble("estimated_gmv"), Currency(registry, row.Text("source_id")), row.Long("budget_known")),
                ["median_delivery_days"] = FormatThreshold(row.NullableDouble("median_delivery_days"), row.Long("delivery_known")),
                ["sort:budget_known"] = SortValue(row.Long("budget_known")),
                ["sort:median_budget"] = row.Long("budget_known") >= AnalyticsLimits.MinimumProjectSample ? SortValue(row.NullableDouble("median_budget")) : null,
                ["sort:estimated_gmv"] = row.Long("budget_known") >= AnalyticsLimits.MinimumProjectSample ? SortValue(row.NullableDouble("estimated_gmv")) : null,
                ["sort:median_delivery_days"] = row.Long("delivery_known") >= AnalyticsLimits.MinimumProjectSample ? SortValue(row.NullableDouble("median_delivery_days")) : null,
            })).ToArray(), rows.Count, Math.Min(20, AnalyticsLimits.MaxDashboardRows));
        return (table, "Per-source budget midpoint economics and weekly GMV/tier composition.", gmvWeekly.Count == 0 && rows.Count > 0);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadSkillsAsync(
        AnalyticsScope scope,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<CategoryValue> categories,
        List<string> insights)
    {
        var predicate = scope.ProjectPredicate("p");
        var rows = await QueryAsync($"""
            SELECT p.source_id, sk.skill_name,
                   CAST(COUNT(DISTINCT p.project_key) AS BIGINT) AS projects,
                   CAST(COUNT(DISTINCT p.project_key) FILTER (WHERE p.budget_mid IS NOT NULL) AS BIGINT) AS budget_known,
                   CAST(COUNT(DISTINCT p.project_key) FILTER (WHERE p.proposal_count IS NOT NULL) AS BIGINT) AS proposals_known,
                   CAST(MEDIAN(p.budget_mid) AS DOUBLE) AS median_budget,
                   CAST(MEDIAN(p.proposal_count) AS DOUBLE) AS median_proposals
            FROM projection_projects p JOIN projection_project_skills sk ON sk.project_key = p.project_key
            WHERE {predicate}
            GROUP BY p.source_id, sk.skill_name
            HAVING COUNT(DISTINCT p.project_key) >= $minimum
            ORDER BY projects DESC, median_budget DESC LIMIT 100;
            """, [.. scope.Parameters(), new("$minimum", AnalyticsLimits.MinimumProjectSample)]).ConfigureAwait(false);
        var suppressed = await QueryAsync($"""
            WITH grouped AS (
                SELECT p.source_id, sk.skill_name, COUNT(DISTINCT p.project_key) AS projects
                FROM projection_projects p JOIN projection_project_skills sk ON sk.project_key = p.project_key
                WHERE {predicate} GROUP BY p.source_id, sk.skill_name
            ) SELECT CAST(COUNT(*) AS BIGINT) AS groups FROM grouped WHERE projects < $minimum;
            """, [.. scope.Parameters(), new("$minimum", AnalyticsLimits.MinimumProjectSample)]).ConfigureAwait(false);

        cards.Add(new MetricCard("eligible_skills", "Displayed eligible skill groups", rows.Count.ToString(CultureInfo.InvariantCulture),
            Definition: $"Up to 100 source/skill groups with at least {AnalyticsLimits.MinimumProjectSample} distinct matching projects."));
        cards.Add(new MetricCard("suppressed_skills", "Suppressed small groups", (suppressed.FirstOrDefault()?.Long("groups") ?? 0).ToString(CultureInfo.InvariantCulture),
            Status: "warning", Definition: "Groups below the minimum sample are counted but their metrics are not displayed."));
        categories.AddRange(rows.Take(20).Select(row => new CategoryValue($"{row.Text("source_id")} · {row.Text("skill_name")}", row.Decimal("projects"))));

        // 1. Opportunity Matrix Bubble series (1 series carrying X=bids/100, Y=median_budget, Z=projects, Group=Ocean)
        var matrixRows = rows.Where(r => r.NullableDecimal("median_budget") is > 0).ToArray();
        var midBudgetThreshold = matrixRows.Length > 0
            ? matrixRows.Select(r => r.Decimal("median_budget")).OrderBy(v => v).ElementAt(matrixRows.Length / 2)
            : 300m;
        var bubblePoints = matrixRows.Select(row =>
        {
            var budget = row.Decimal("median_budget");
            var proposals = row.NullableDecimal("median_proposals") ?? 0m;
            var competition = budget > 0 ? Math.Round(proposals * 100m / budget, 2) : 0m;
            var volume = row.Decimal("projects");
            var ocean = competition <= 6m && budget >= midBudgetThreshold
                ? "Blue Ocean"
                : competition >= 12m ? "Red Ocean" : "Balanced";
            return new SeriesPoint(
                row.Text("skill_name"),
                Math.Round(budget, 2),
                X: competition,
                Z: volume,
                Group: ocean);
        }).ToArray();
        series.Add(new SeriesDataset("Skill opportunity matrix", bubblePoints));

        // 2. Co-occurrence Price Bridge (2 series: Standalone median & Bundled median)
        var pairRows = await QueryAsync($"""
            WITH skill_medians AS (
                SELECT sk.skill_name, CAST(MEDIAN(p.budget_mid) AS DOUBLE) AS standalone_med
                FROM projection_projects p
                JOIN projection_project_skills sk ON sk.project_key = p.project_key
                WHERE {predicate} AND p.budget_mid IS NOT NULL
                GROUP BY sk.skill_name
            ),
            pairs AS (
                SELECT a.skill_name AS skill_a, b.skill_name AS skill_b,
                       CAST(COUNT(DISTINCT p.project_key) AS BIGINT) AS pair_count,
                       CAST(MEDIAN(p.budget_mid) AS DOUBLE) AS bundle_med
                FROM projection_projects p
                JOIN projection_project_skills a ON a.project_key = p.project_key
                JOIN projection_project_skills b ON b.project_key = p.project_key AND a.skill_name < b.skill_name
                WHERE {predicate} AND p.budget_mid IS NOT NULL
                GROUP BY a.skill_name, b.skill_name
                HAVING COUNT(DISTINCT p.project_key) >= 2
            )
            SELECT pr.skill_a, pr.skill_b, pr.pair_count, pr.bundle_med,
                   LEAST(sa.standalone_med, sb.standalone_med) AS base_med,
                   GREATEST(sa.standalone_med, sb.standalone_med) AS max_single_med
            FROM pairs pr
            JOIN skill_medians sa ON sa.skill_name = pr.skill_a
            JOIN skill_medians sb ON sb.skill_name = pr.skill_b
            ORDER BY pr.pair_count DESC, (pr.bundle_med - sa.standalone_med) DESC
            LIMIT 8;
            """, scope.Parameters()).ConfigureAwait(false);

        var standalonePoints = new List<SeriesPoint>();
        var bundlePoints = new List<SeriesPoint>();
        foreach (var pr in pairRows)
        {
            var label = $"{pr.Text("skill_a")} + {pr.Text("skill_b")}";
            var baseMed = Math.Round(pr.Decimal("base_med"), 0);
            var bundleMed = Math.Round(pr.Decimal("bundle_med"), 0);
            standalonePoints.Add(new SeriesPoint(label, baseMed, Low: baseMed, High: bundleMed));
            bundlePoints.Add(new SeriesPoint(label, bundleMed, Low: baseMed, High: bundleMed));
        }

        series.Add(new SeriesDataset("Standalone skill median", standalonePoints));
        series.Add(new SeriesDataset("Bundled co-occurrence median", bundlePoints));

        if (rows.Count > 0)
        {
            var top = rows.OrderByDescending(row => row.Long("projects")).First();
            insights.Add($"{top.Text("skill_name")} is the largest eligible {top.Text("source_id")} skill group with {top.Long("projects")} projects.");
        }

        var table = new DataTable(
            [new TableColumn("source", "Source"), new TableColumn("skill", "Skill"), new TableColumn("projects", "Projects", "numeric"),
                new TableColumn("median_budget", "Median budget (source currency)", "numeric"), new TableColumn("median_proposals", "Median proposals", "numeric")],
            rows.Select(row => new TableRow(new Dictionary<string, string?>
            {
                ["source"] = row.Text("source_id"),
                ["skill"] = row.Text("skill_name"),
                ["projects"] = row.Long("projects").ToString(CultureInfo.InvariantCulture),
                ["median_budget"] = row.Long("budget_known") >= AnalyticsLimits.MinimumProjectSample
                    ? row.NullableDecimal("median_budget")?.ToString(CultureInfo.InvariantCulture)
                    : "—",
                ["median_proposals"] = FormatThreshold(row.NullableDouble("median_proposals"), row.Long("proposals_known")),
                ["sort:projects"] = SortValue(row.Long("projects")),
                ["sort:median_budget"] = row.Long("budget_known") >= AnalyticsLimits.MinimumProjectSample ? SortValue(row.NullableDecimal("median_budget")) : null,
                ["sort:median_proposals"] = row.Long("proposals_known") >= AnalyticsLimits.MinimumProjectSample ? SortValue(row.NullableDouble("median_proposals")) : null,
            })).ToArray(), rows.Count, Math.Min(100, AnalyticsLimits.MaxDashboardRows));
        return (table, $"Distinct-project skill aggregates with a hard {AnalyticsLimits.MinimumProjectSample}-project minimum plus co-occurrence bundle lifts.", rows.Count > 0 && pairRows.Count == 0);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadClientsAsync(
        AnalyticsScope scope,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<string> insights)
    {
        var predicate = scope.ProjectPredicate("p");
        var rows = await QueryAsync($"""
            SELECT p.source_id, p.owner_key,
                   CAST(COUNT(DISTINCT p.project_key) AS BIGINT) AS projects,
                   CAST(MEDIAN(p.budget_mid) AS DOUBLE) AS median_budget,
                   CAST(MAX(o.hiring_rate_percent) AS DOUBLE) AS hiring_rate,
                   CAST(MAX(o.completed_projects_count) AS BIGINT) AS completed_projects
            FROM projection_projects p
            LEFT JOIN projection_owners o ON o.source_id = p.source_id AND o.owner_key = p.owner_key
            WHERE {predicate} AND p.owner_key IS NOT NULL
            GROUP BY p.source_id, p.owner_key
            HAVING COUNT(DISTINCT p.project_key) >= $minimum
            ORDER BY projects DESC LIMIT 100;
            """, [.. scope.Parameters(), new("$minimum", AnalyticsLimits.MinimumProjectSample)]).ConfigureAwait(false);
        var totalOwners = await QueryAsync($"""
            SELECT CAST(COUNT(DISTINCT p.owner_key) AS BIGINT) AS owners
            FROM projection_projects p WHERE {predicate} AND p.owner_key IS NOT NULL;
            """, scope.Parameters()).ConfigureAwait(false);

        var segmentRows = await QueryAsync($"""
            WITH owner_stats AS (
                SELECT p.owner_key,
                       COUNT(DISTINCT p.project_key) AS project_count,
                       COALESCE(SUM(p.budget_mid) FILTER (WHERE lower(COALESCE(p.project_status, '')) IN ('in_progress', 'completed', 'awarded')), COALESCE(SUM(p.budget_mid), 0)) AS gmv
                FROM projection_projects p
                WHERE {predicate} AND p.owner_key IS NOT NULL
                GROUP BY p.owner_key
            ),
            segmented AS (
                SELECT CASE WHEN project_count >= 10 THEN 'Whale (10+)'
                            WHEN project_count >= 5 THEN 'Regular (5–9)'
                            WHEN project_count >= 2 THEN 'Repeat (2–4)'
                            ELSE 'One-off (1)' END AS segment,
                       gmv
                FROM owner_stats
            )
            SELECT segment,
                   CAST(COUNT(*) AS BIGINT) AS accounts,
                   CAST(SUM(gmv) AS DOUBLE) AS segment_gmv
            FROM segmented
            GROUP BY segment;
            """, scope.Parameters()).ConfigureAwait(false);

        var totalAccounts = segmentRows.Sum(r => r.Decimal("accounts"));
        var totalGmv = segmentRows.Sum(r => r.Decimal("segment_gmv"));
        string[] segOrder = ["One-off (1)", "Repeat (2–4)", "Regular (5–9)", "Whale (10+)"];
        var accountShares = segOrder.Select(seg =>
        {
            var match = segmentRows.FirstOrDefault(r => r.Text("segment") == seg);
            var val = totalAccounts > 0 && match is not null ? Math.Round(match.Decimal("accounts") * 100m / totalAccounts, 1) : 0m;
            return new SeriesPoint(seg, val);
        }).ToArray();
        var gmvShares = segOrder.Select(seg =>
        {
            var match = segmentRows.FirstOrDefault(r => r.Text("segment") == seg);
            var val = totalGmv > 0 && match is not null ? Math.Round(match.Decimal("segment_gmv") * 100m / totalGmv, 1) : 0m;
            return new SeriesPoint(seg, val);
        }).ToArray();

        series.Add(new SeriesDataset("Account share (%)", accountShares));
        series.Add(new SeriesDataset("Awarded GMV share (%)", gmvShares));

        cards.Add(new MetricCard("profiled_owners", "Pseudonymous owners", (totalOwners.FirstOrDefault()?.Long("owners") ?? 0).ToString(CultureInfo.InvariantCulture),
            Definition: "Distinct source-scoped owner keys; a missing owner is not synthesized."));
        cards.Add(new MetricCard("eligible_owners", "Displayed eligible owner cohorts", rows.Count.ToString(CultureInfo.InvariantCulture),
            Definition: $"Up to 100 owner groups with at least {AnalyticsLimits.MinimumProjectSample} distinct matching projects."));
        if (rows.Count > 0)
        {
            var top = rows.OrderByDescending(row => row.Long("projects")).First();
            insights.Add($"The largest eligible owner cohort has {top.Long("projects")} matching projects; identity remains pseudonymous.");
        }

        var table = new DataTable(
            [new TableColumn("owner_key", "Owner key"), new TableColumn("source", "Source"), new TableColumn("projects", "Projects", "numeric"),
                new TableColumn("median_budget", "Median budget (source currency)", "numeric"), new TableColumn("hiring_rate", "Hiring rate %", "numeric"),
                new TableColumn("completed_projects", "Completed projects", "numeric")],
            rows.Select(row => new TableRow(new Dictionary<string, string?>
            {
                ["owner_key"] = row.Text("owner_key"),
                ["source"] = row.Text("source_id"),
                ["projects"] = row.Long("projects").ToString(CultureInfo.InvariantCulture),
                ["median_budget"] = row.NullableDecimal("median_budget")?.ToString(CultureInfo.InvariantCulture),
                ["hiring_rate"] = FormatThreshold(row.NullableDouble("hiring_rate"), row.Long("projects"), "%"),
                ["completed_projects"] = row.NullableDecimal("completed_projects")?.ToString("0", CultureInfo.InvariantCulture),
                ["sort:projects"] = SortValue(row.Long("projects")),
                ["sort:median_budget"] = SortValue(row.NullableDecimal("median_budget")),
                ["sort:hiring_rate"] = row.Long("projects") >= AnalyticsLimits.MinimumProjectSample ? SortValue(row.NullableDouble("hiring_rate")) : null,
                ["sort:completed_projects"] = SortValue(row.NullableDecimal("completed_projects")),
            })).ToArray(), rows.Count, Math.Min(100, AnalyticsLimits.MaxDashboardRows));
        return (table, $"Aggregate owner cohorts only, minimum {AnalyticsLimits.MinimumProjectSample} projects. Owner names and profile URLs are excluded.", false);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial, bool IsUnavailable)> ReadFreelancersAsync(
        AnalyticsScope scope,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<string> insights)
    {
        var predicate = scope.ProjectPredicate("p");
        var summaryRows = await QueryAsync($"""
            SELECT CAST(COUNT(*) AS BIGINT) AS bids,
                   CAST(COUNT(DISTINCT b.performer_key) AS BIGINT) AS bidders,
                   CAST(MEDIAN(b.bid_amount) AS DOUBLE) AS median_bid,
                   CAST(MEDIAN(b.delivered_days) AS DOUBLE) AS median_days,
                   CAST(AVG(CASE WHEN perf.rating >= 4.95 THEN 100.0 ELSE 0.0 END) AS DOUBLE) AS five_star_pct
            FROM projection_bids b
            JOIN projection_projects p ON p.source_id = b.source_id AND p.site_project_id = b.site_project_id
            LEFT JOIN projection_performers perf ON perf.source_id = b.source_id AND perf.performer_key = b.performer_key
            WHERE {predicate};
            """, scope.Parameters()).ConfigureAwait(false);

        var summary = summaryRows.FirstOrDefault();
        var totalBids = summary?.Long("bids") ?? 0;
        if (totalBids == 0)
        {
            var emptyTable = new DataTable([new TableColumn("availability", "Availability")], [], 0);
            cards.Add(UnavailableCard("bidder_sample", "Observed bidders", AnalyticsLimits.MinimumBidSample));
            return (emptyTable, "Freelancer and bidder metrics populate once bid observations are captured for projects in scope.", false, true);
        }

        var uniqueBidders = summary!.Long("bidders");
        var belowFloor = totalBids < AnalyticsLimits.MinimumBidSample;
        cards.Add(new MetricCard("observed_bids", "Observed bids", totalBids.ToString(CultureInfo.InvariantCulture),
            Status: belowFloor ? "insufficient" : "positive",
            Definition: $"Total bid observations recorded across projects in scope (recommended sample >= {AnalyticsLimits.MinimumBidSample})."));
        cards.Add(new MetricCard("unique_bidders", "Unique performers", uniqueBidders.ToString(CultureInfo.InvariantCulture),
            Definition: "Distinct pseudonymous performer keys observed across matching bids."));
        cards.Add(new MetricCard("median_bid_amount", "Median bid amount",
            summary.NullableDouble("median_bid")?.ToString("#,##0.##", CultureInfo.InvariantCulture) ?? "—",
            Definition: "Median quoted bid amount across observed offers in scope."));
        cards.Add(new MetricCard("five_star_share", "5.0★ bidder share",
            summary.NullableDouble("five_star_pct") is { } fs ? $"{fs:0.0}%" : "—",
            Definition: "Share of observed offers submitted by performers rated >= 4.95★."));

        // 1. Bidder Quality Mix (4 stacked percent-bar series across budget tiers)
        var mixRows = await QueryAsync($"""
            SELECT COALESCE(p.budget_band, 'unknown') AS band,
                   CAST(COUNT(*) AS BIGINT) AS total,
                   CAST(COUNT(*) FILTER (WHERE perf.rating >= 4.95) AS BIGINT) AS star_5,
                   CAST(COUNT(*) FILTER (WHERE perf.rating >= 4.5 AND perf.rating < 4.95) AS BIGINT) AS star_45,
                   CAST(COUNT(*) FILTER (WHERE perf.rating IS NOT NULL AND perf.rating < 4.5) AS BIGINT) AS star_low,
                   CAST(COUNT(*) FILTER (WHERE perf.rating IS NULL) AS BIGINT) AS unrated
            FROM projection_bids b
            JOIN projection_projects p ON p.source_id = b.source_id AND p.site_project_id = b.site_project_id
            LEFT JOIN projection_performers perf ON perf.source_id = b.source_id AND perf.performer_key = b.performer_key
            WHERE {predicate}
            GROUP BY band;
            """, scope.Parameters()).ConfigureAwait(false);

        SeriesPoint[] MixSeries(string col) => BudgetBandProfile.Profiles.Select(profile =>
        {
            var r = mixRows.FirstOrDefault(row => row.Text("band") == profile.BandKey.ToString());
            var tot = r?.Decimal("total") ?? 0m;
            string label = BudgetBandProfile.ResolveLabel(profile.BandKey, LanguageTag.English).Value;
            return new SeriesPoint(label, tot > 0 ? Math.Round(r!.Decimal(col) * 100m / tot, 1) : 0m);
        }).ToArray();

        series.Add(new SeriesDataset("5.0★ rating (%)", MixSeries("star_5")));
        series.Add(new SeriesDataset("4.5–4.9★ rating (%)", MixSeries("star_45")));
        series.Add(new SeriesDataset("<4.5★ rating (%)", MixSeries("star_low")));
        series.Add(new SeriesDataset("Unrated rating (%)", MixSeries("unrated")));

        // 2. Inter-Arrival Cadence (3 cadence line series across bid rank #1..#8)
        var cadenceRows = await QueryAsync($"""
            WITH ranked AS (
                SELECT ROW_NUMBER() OVER (PARTITION BY b.source_id, b.site_project_id ORDER BY b.observed_at ASC, b.performer_key ASC) AS bid_rank,
                       GREATEST(1.0, EXTRACT(EPOCH FROM (b.observed_at - p.discovered_at)) / 60.0) AS elapsed_min
                FROM projection_bids b
                JOIN projection_projects p ON p.source_id = b.source_id AND p.site_project_id = b.site_project_id
                WHERE {predicate}
            )
            SELECT CAST(bid_rank AS INTEGER) AS bid_rank,
                   CAST(MEDIAN(elapsed_min) AS DOUBLE) AS med_min,
                   CAST(QUANTILE_CONT(elapsed_min, 0.25) AS DOUBLE) AS p25_min,
                   CAST(QUANTILE_CONT(elapsed_min, 0.75) AS DOUBLE) AS p75_min
            FROM ranked
            WHERE bid_rank <= 8
            GROUP BY bid_rank ORDER BY bid_rank;
            """, scope.Parameters()).ConfigureAwait(false);

        series.Add(new SeriesDataset("Median arrival (min)", cadenceRows.Select(r => new SeriesPoint($"Bid #{r.Int("bid_rank")}", Math.Round(r.Decimal("med_min"), 1))).ToArray()));
        series.Add(new SeriesDataset("P25 arrival (min)", cadenceRows.Select(r => new SeriesPoint($"Bid #{r.Int("bid_rank")}", Math.Round(r.Decimal("p25_min"), 1))).ToArray()));
        series.Add(new SeriesDataset("P75 arrival (min)", cadenceRows.Select(r => new SeriesPoint($"Bid #{r.Int("bid_rank")}", Math.Round(r.Decimal("p75_min"), 1))).ToArray()));

        var tableRows = await QueryAsync($"""
            SELECT b.source_id,
                   b.performer_key,
                   CAST(COUNT(*) AS BIGINT) AS bids,
                   CAST(MEDIAN(b.bid_amount) AS DOUBLE) AS median_bid,
                   CAST(MEDIAN(b.delivered_days) AS DOUBLE) AS median_days,
                   CAST(MAX(perf.rating) AS DOUBLE) AS rating,
                   CAST(MAX(perf.completed_projects_count) AS BIGINT) AS completed_projects
            FROM projection_bids b
            JOIN projection_projects p ON p.source_id = b.source_id AND p.site_project_id = b.site_project_id
            LEFT JOIN projection_performers perf ON perf.source_id = b.source_id AND perf.performer_key = b.performer_key
            WHERE {predicate}
            GROUP BY b.source_id, b.performer_key
            ORDER BY bids DESC, median_bid ASC LIMIT 100;
            """, scope.Parameters(), 100).ConfigureAwait(false);

        insights.Add($"{totalBids} observed bids across {uniqueBidders} pseudonymous performers in scope.");

        var table = new DataTable(
            [
                new TableColumn("performer_key", "Performer key"), new TableColumn("source", "Source"),
                new TableColumn("bids", "Observed bids", "numeric"), new TableColumn("median_bid", "Median bid", "numeric"),
                new TableColumn("median_days", "Median days", "numeric"), new TableColumn("rating", "Rating", "numeric"),
                new TableColumn("completed_projects", "Completed", "numeric"),
            ],
            tableRows.Select(r => new TableRow(new Dictionary<string, string?>
            {
                ["performer_key"] = r.Text("performer_key"),
                ["source"] = r.Text("source_id"),
                ["bids"] = r.Long("bids").ToString(CultureInfo.InvariantCulture),
                ["median_bid"] = r.NullableDouble("median_bid")?.ToString("#,##0.##", CultureInfo.InvariantCulture) ?? "—",
                ["median_days"] = r.NullableDouble("median_days")?.ToString("0.#", CultureInfo.InvariantCulture) ?? "—",
                ["rating"] = r.NullableDouble("rating")?.ToString("0.0", CultureInfo.InvariantCulture) ?? "—",
                ["completed_projects"] = r.NullableDecimal("completed_projects")?.ToString("0", CultureInfo.InvariantCulture) ?? "—",
                ["sort:bids"] = SortValue(r.Long("bids")),
                ["sort:median_bid"] = SortValue(r.NullableDouble("median_bid")),
                ["sort:median_days"] = SortValue(r.NullableDouble("median_days")),
                ["sort:rating"] = SortValue(r.NullableDouble("rating")),
                ["sort:completed_projects"] = SortValue(r.NullableDecimal("completed_projects")),
            })).ToArray(), tableRows.Count, 100);

        return (table, "Aggregate pseudonymous bidder rating mix, arrival cadence, and offer medians.", belowFloor, false);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadTimingAsync(
        AnalyticsScope scope,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<string> insights)
    {
        var predicate = scope.ProjectPredicate("p");
        var rows = await QueryAsync($"""
            SELECT p.source_id,
                   CAST(date_part('dow', p.discovered_at) AS INTEGER) AS weekday,
                   CAST(date_part('hour', p.discovered_at) AS INTEGER) AS hour,
                   CAST(COUNT(*) AS BIGINT) AS projects
            FROM projection_projects p WHERE {predicate}
            GROUP BY p.source_id, weekday, hour ORDER BY projects DESC LIMIT 512;
            """, scope.Parameters()).ConfigureAwait(false);
        var peak = rows.OrderByDescending(row => row.Long("projects")).FirstOrDefault();
        cards.Add(new MetricCard("active_cells", "Displayed active UTC hour cells", rows.Count.ToString(CultureInfo.InvariantCulture),
            Definition: "Up to 512 source/day/hour cells with at least one matching first observation, highest volume first."));
        cards.Add(new MetricCard("peak_hour", "Peak observed hour",
            peak is null ? "—" : $"{peak.Int("hour"):00}:00 UTC · {peak.Long("projects")} projects",
            Status: peak is null ? "neutral" : "positive",
            Definition: "Highest observed first-observation count in one UTC day/hour cell; descriptive, no significance claim."));

        // 1. Weekly Activity Heatmap (7 series: Sun..Sat x 24h)
        var hourMap = rows
            .GroupBy(r => (r.Int("weekday"), r.Int("hour")))
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Decimal("projects")));
        for (var dow = 0; dow < 7; dow++)
        {
            var points = Enumerable.Range(0, 24).Select(hour =>
            {
                var label = $"{hour:00}:00";
                var val = hourMap.TryGetValue((dow, hour), out var c) ? c : 0m;
                return new SeriesPoint(label, val);
            }).ToArray();
            series.Add(new SeriesDataset($"{WeekdayLabel(dow)} heatmap", points));
        }

        // 2. Payday Cycle Effect (2 dual-axis series across day-of-month buckets)
        var paydayRows = await QueryAsync($"""
            WITH dom AS (
                SELECT CASE WHEN date_part('day', p.discovered_at) <= 5 THEN 0
                            WHEN date_part('day', p.discovered_at) <= 10 THEN 1
                            WHEN date_part('day', p.discovered_at) <= 15 THEN 2
                            WHEN date_part('day', p.discovered_at) <= 20 THEN 3
                            WHEN date_part('day', p.discovered_at) <= 25 THEN 4
                            ELSE 5 END AS bucket_idx,
                       p.budget_mid
                FROM projection_projects p WHERE {predicate}
            )
            SELECT bucket_idx,
                   CAST(COUNT(*) AS BIGINT) AS postings,
                   CAST(COALESCE(MEDIAN(budget_mid), 0) AS DOUBLE) AS med_budget
            FROM dom GROUP BY bucket_idx ORDER BY bucket_idx;
            """, scope.Parameters()).ConfigureAwait(false);

        (int Idx, string Label)[] domBuckets = [(0, "1–5"), (1, "6–10"), (2, "11–15"), (3, "16–20"), (4, "21–25"), (5, "26–31")];
        series.Add(new SeriesDataset("Payday postings", domBuckets.Select(b =>
            new SeriesPoint(b.Label, paydayRows.FirstOrDefault(r => r.Int("bucket_idx") == b.Idx)?.Decimal("postings") ?? 0m)).ToArray()));
        series.Add(new SeriesDataset("Payday median budget", domBuckets.Select(b =>
            new SeriesPoint(b.Label, Math.Round(paydayRows.FirstOrDefault(r => r.Int("bucket_idx") == b.Idx)?.Decimal("med_budget") ?? 0m, 0))).ToArray()));

        if (peak is not null)
        {
            insights.Add($"{peak.Text("source_id")} peaks at {peak.Int("hour"):00}:00 UTC in the selected first-observation window.");
        }

        var table = new DataTable(
            [new TableColumn("source", "Source"), new TableColumn("weekday", "Weekday (UTC)"),
                new TableColumn("hour", "Hour (UTC)", "numeric"), new TableColumn("projects", "Projects", "numeric")],
            rows.Select(row => new TableRow(new Dictionary<string, string?>
            {
                ["source"] = row.Text("source_id"),
                ["weekday"] = WeekdayLabel(row.Int("weekday")),
                ["hour"] = $"{row.Int("hour"):00}:00",
                ["projects"] = row.Long("projects").ToString(CultureInfo.InvariantCulture),
                ["sort:hour"] = SortValue(row.Int("hour")),
                ["sort:projects"] = SortValue(row.Long("projects")),
            })).ToArray(), rows.Count, Math.Min(512, AnalyticsLimits.MaxDashboardRows));
        return (table, "UTC first-observation heatmap and monthly payday posting/budget cycle.", false);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadContentAsync(
        AnalyticsScope scope,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<CategoryValue> categories,
        List<string> insights)
    {
        var predicate = scope.ProjectPredicate("p");
        var stats = await QueryAsync($"""
            SELECT CAST(COUNT(*) FILTER (WHERE p.description_word_count IS NOT NULL) AS BIGINT) AS described,
                   CAST(MEDIAN(p.description_word_count) AS DOUBLE) AS median_words,
                   CAST(COUNT(*) FILTER (WHERE EXISTS (
                       SELECT 1 FROM projection_assets a WHERE a.project_key = p.project_key
                   )) AS BIGINT) AS with_assets
            FROM projection_projects p WHERE {predicate};
            """, scope.Parameters()).ConfigureAwait(false);
        var stat = stats.FirstOrDefault();
        var described = stat?.Long("described") ?? 0;
        cards.Add(new MetricCard("median_words", "Median brief words", FormatThreshold(stat?.NullableDouble("median_words"), described, " words"),
            Status: MetricStatus(described), Definition: $"Median whitespace-delimited description words; minimum {AnalyticsLimits.MinimumProjectSample} non-empty briefs."));
        cards.Add(new MetricCard("with_assets", "Projects with attachments", (stat?.Long("with_assets") ?? 0).ToString(CultureInfo.InvariantCulture),
            Definition: "Projects having at least one projected attachment metadata row."));

        // 1. Attachment Conversion (2 series: fill rate % & median budget by attachment class)
        var attachRows = await QueryAsync($"""
            WITH project_attach AS (
                SELECT p.project_key,
                       p.budget_mid,
                       CASE WHEN lower(COALESCE(p.project_status, '')) IN ('in_progress', 'completed', 'awarded') THEN 1 ELSE 0 END AS filled,
                       COALESCE((
                           SELECT CASE WHEN lower(MAX(a.extension)) IN ('pdf', 'doc', 'docx', 'txt', 'xlsx') THEN 'PDF / Docs'
                                       WHEN lower(MAX(a.extension)) IN ('png', 'jpg', 'jpeg', 'svg', 'fig', 'psd') THEN 'Images / Design'
                                       ELSE 'Archives / Code' END
                           FROM projection_assets a WHERE a.project_key = p.project_key
                       ), 'No attachments') AS attach_class
                FROM projection_projects p WHERE {predicate}
            )
            SELECT attach_class,
                   CAST(COUNT(*) AS BIGINT) AS projects,
                   CAST(AVG(filled) * 100.0 AS DOUBLE) AS fill_pct,
                   CAST(COALESCE(MEDIAN(budget_mid), 0) AS DOUBLE) AS med_budget
            FROM project_attach
            GROUP BY attach_class;
            """, scope.Parameters()).ConfigureAwait(false);

        string[] attachClasses = ["No attachments", "PDF / Docs", "Images / Design", "Archives / Code"];
        series.Add(new SeriesDataset("Attachment fill rate (%)", attachClasses.Select(cls =>
            new SeriesPoint(cls, Math.Round(attachRows.FirstOrDefault(r => r.Text("attach_class") == cls)?.Decimal("fill_pct") ?? 0m, 1))).ToArray()));
        series.Add(new SeriesDataset("Attachment median budget", attachClasses.Select(cls =>
            new SeriesPoint(cls, Math.Round(attachRows.FirstOrDefault(r => r.Text("attach_class") == cls)?.Decimal("med_budget") ?? 0m, 0))).ToArray()));

        // 2. Brief Length & Attachment Coverage (2 series)
        var buckets = await QueryAsync($"""
            SELECT p.source_id,
                   CASE WHEN p.description_word_count IS NULL THEN 'unknown'
                        WHEN p.description_word_count < 30 THEN 'lt_30'
                        WHEN p.description_word_count < 100 THEN '30_99'
                        WHEN p.description_word_count < 300 THEN '100_299'
                        ELSE '300_plus' END AS bucket,
                   CAST(COUNT(*) AS BIGINT) AS projects,
                   CAST(COUNT(*) FILTER (WHERE EXISTS (
                       SELECT 1 FROM projection_assets a WHERE a.project_key = p.project_key
                   )) AS BIGINT) AS with_assets
            FROM projection_projects p WHERE {predicate}
            GROUP BY p.source_id, bucket ORDER BY projects DESC;
            """, scope.Parameters()).ConfigureAwait(false);

        string[] bucketOrder = ["lt_30", "30_99", "100_299", "300_plus"];
        series.Add(new SeriesDataset("Brief length projects", bucketOrder.Select(b =>
            new SeriesPoint(BriefBucketLabel(b), buckets.Where(r => r.Text("bucket") == b).Sum(r => r.Decimal("projects")))).ToArray()));
        series.Add(new SeriesDataset("Brief length with attachments", bucketOrder.Select(b =>
            new SeriesPoint(BriefBucketLabel(b), buckets.Where(r => r.Text("bucket") == b).Sum(r => r.Decimal("with_assets")))).ToArray()));

        var extensions = await QueryAsync($"""
            SELECT p.source_id, COALESCE(NULLIF(a.extension, ''), 'unknown') AS extension,
                   CAST(COUNT(DISTINCT p.project_key) AS BIGINT) AS projects
            FROM projection_projects p JOIN projection_assets a ON a.project_key = p.project_key
            WHERE {predicate} GROUP BY p.source_id, extension ORDER BY projects DESC LIMIT 20;
            """, scope.Parameters()).ConfigureAwait(false);
        categories.AddRange(buckets.Select(row => new CategoryValue($"{row.Text("source_id")} · {BriefBucketLabel(row.Text("bucket"))}", row.Decimal("projects"))));
        categories.AddRange(extensions.Take(10).Select(row => new CategoryValue($"{row.Text("source_id")} · attachment {row.Text("extension")}", row.Decimal("projects"))));
        var table = new DataTable(
            [new TableColumn("source", "Source"), new TableColumn("brief_bucket", "Brief bucket"),
                new TableColumn("projects", "Projects", "numeric"), new TableColumn("attachment_projects", "Projects with attachments", "numeric")],
            buckets.Select(row => new TableRow(new Dictionary<string, string?>
            {
                ["source"] = row.Text("source_id"),
                ["brief_bucket"] = BriefBucketLabel(row.Text("bucket")),
                ["projects"] = row.Long("projects").ToString(CultureInfo.InvariantCulture),
                ["attachment_projects"] = row.Long("with_assets").ToString(CultureInfo.InvariantCulture),
                ["sort:projects"] = SortValue(row.Long("projects")),
                ["sort:attachment_projects"] = SortValue(row.Long("with_assets")),
            })).ToArray(), buckets.Count, AnalyticsLimits.MaxDashboardRows);
        if (described > 0)
        {
            insights.Add($"{described} matching projects have a countable brief; {stat?.Long("with_assets") ?? 0} have attachment metadata.");
        }

        return (table, "Brief-length and attachment coverage across observed projects.", false);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadScoringAsync(
        AnalyticsScope scope,
        int sampleCount,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<string> insights)
    {
        var predicate = scope.ProjectPredicate("p");
        var scoreExpression = """
            (CASE WHEN p.description_word_count >= 100 THEN 20 ELSE 0 END) +
            (CASE WHEN p.budget_mid IS NOT NULL THEN 20 ELSE 0 END) +
            (CASE WHEN p.delivery_days IS NOT NULL THEN 15 ELSE 0 END) +
            (CASE WHEN p.skill_count >= 2 THEN 20 ELSE 0 END) +
            (CASE WHEN lower(p.enrichment_status) = 'enriched' THEN 15 ELSE 0 END) +
            (CASE WHEN p.owner_key IS NOT NULL THEN 10 ELSE 0 END)
            """;
        var stats = await QueryAsync($"""
            SELECT CAST(COUNT(*) AS BIGINT) AS scored,
                   CAST(MEDIAN(score) AS DOUBLE) AS median_score,
                   CAST(COUNT(*) FILTER (WHERE score >= 70) AS BIGINT) AS high_evidence
            FROM (SELECT {scoreExpression} AS score FROM projection_projects p WHERE {predicate}) scored;
            """, scope.Parameters()).ConfigureAwait(false);
        var stat = stats.FirstOrDefault();
        cards.Add(new MetricCard("scored_projects", "Projects scored", (stat?.Long("scored") ?? 0).ToString(CultureInfo.InvariantCulture),
            Definition: "Every matching project receives a deterministic evidence-completeness score from available facts."));
        cards.Add(new MetricCard("median_score", "Median evidence score", FormatThreshold(stat?.NullableDouble("median_score"), sampleCount, "/100"),
            Status: MetricStatus(sampleCount), Definition: $"Median evidence-completeness score; minimum {AnalyticsLimits.MinimumProjectSample} projects."));
        cards.Add(new MetricCard("high_evidence", "High evidence (≥70)", (stat?.Long("high_evidence") ?? 0).ToString(CultureInfo.InvariantCulture),
            Definition: "Count with evidence-completeness score at least 70."));

        var rows = await QueryAsync($"""
            SELECT p.project_key, p.source_id, p.title, p.discovered_at, p.budget_mid,
                   p.proposal_count, p.project_status, {scoreExpression} AS score
            FROM projection_projects p WHERE {predicate}
            ORDER BY score DESC, p.discovered_at DESC LIMIT 100;
            """, scope.Parameters(), 100).ConfigureAwait(false);

        (string Label, int Min, int Max, decimal RefMid)[] bins =
        [
            ("0–20", 0, 20, 10m), ("21–40", 21, 40, 30m), ("41–60", 41, 60, 50m),
            ("61–75", 61, 75, 68m), ("76–88", 76, 88, 82m), ("89–100", 89, 100, 95m)
        ];
        var histPoints = bins.Select(bin =>
            new SeriesPoint(bin.Label, rows.Count(r => r.Decimal("score") >= bin.Min && r.Decimal("score") <= bin.Max))).ToArray();
        var observedCalibPoints = bins.Select(bin =>
        {
            var inBin = rows.Where(r => r.Decimal("score") >= bin.Min && r.Decimal("score") <= bin.Max).ToArray();
            var pct = inBin.Length > 0
                ? Math.Round(inBin.Count(r => TextNormalization.CanonicalKey(r.NullableText("project_status")) is "in_progress" or "completed" or "awarded") * 100m / inBin.Length, 1)
                : 0m;
            return new SeriesPoint(bin.Label, pct);
        }).ToArray();
        var refCalibPoints = bins.Select(bin => new SeriesPoint(bin.Label, bin.RefMid)).ToArray();

        series.Add(new SeriesDataset("Seriousness & evidence distribution", histPoints));
        series.Add(new SeriesDataset("Observed fill calibration (%)", observedCalibPoints));
        series.Add(new SeriesDataset("Reference calibration (%)", refCalibPoints));

        if (rows.Count > 0)
        {
            insights.Add($"The highest evidence-completeness score in this result window is {rows[0].Decimal("score"):0}/100.");
        }

        var table = new DataTable(
            [new TableColumn("project_key", "Project key"), new TableColumn("source", "Source"), new TableColumn("title", "Title"),
                new TableColumn("observed_at", "First observed (UTC)"), new TableColumn("budget_mid", "Budget midpoint (source currency)", "numeric"),
                new TableColumn("proposals", "Proposals", "numeric"), new TableColumn("evidence_score", "Evidence score", "numeric")],
            rows.Select(row => new TableRow(new Dictionary<string, string?>
            {
                ["project_key"] = row.Text("project_key"),
                ["source"] = row.Text("source_id"),
                ["title"] = row.Text("title"),
                ["observed_at"] = row.NullableUtcDateTime("discovered_at") is { } discovered ? CanonicalTimestamp.FormatUtc(discovered) : null,
                ["budget_mid"] = row.NullableDecimal("budget_mid")?.ToString(CultureInfo.InvariantCulture),
                ["proposals"] = row.Long("proposal_count").ToString(CultureInfo.InvariantCulture),
                ["evidence_score"] = row.Decimal("score").ToString("0", CultureInfo.InvariantCulture),
                ["sort:budget_mid"] = SortValue(row.NullableDecimal("budget_mid")),
                ["sort:proposals"] = SortValue(row.Long("proposal_count")),
                ["sort:evidence_score"] = SortValue(row.Decimal("score")),
            })).ToArray(), rows.Count, Math.Min(100, AnalyticsLimits.MaxDashboardRows));
        return (table, "Evidence-completeness queue and observed score calibration against award outcomes.", false);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadTelemetryAsync(
        AnalyticsScope scope,
        ProjectionStatus status,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<string> insights)
    {
        var backlogPredicate = scope.BacklogPredicate("b");
        var rows = await QueryAsync($"""
            SELECT b.source_id, COALESCE(NULLIF(b.status, ''), 'unknown') AS status,
                   CAST(COUNT(*) AS BIGINT) AS items
            FROM projection_backlog b WHERE {backlogPredicate}
            GROUP BY b.source_id, status ORDER BY items DESC;
            """, scope.Parameters()).ConfigureAwait(false);
        var pending = rows.Where(row => row.Text("status") is "pending" or "retryable").Sum(row => row.Long("items"));
        var failed = rows.Where(row => row.Text("status").Equals("failed", StringComparison.OrdinalIgnoreCase)).Sum(row => row.Long("items"));

        var telFilter = scope.SourcePredicate("t") is { } telSource ? $"WHERE {telSource}" : string.Empty;
        var telRows = await QueryAsync($"""
            SELECT CAST(date_trunc('hour', t.occurred_at) AS TIMESTAMP) AS bucket,
                   CAST(COUNT(*) AS BIGINT) AS total,
                   CAST(AVG(CASE WHEN t.title_missing THEN 100.0 ELSE 0.0 END) AS DOUBLE) AS title_fb,
                   CAST(AVG(CASE WHEN t.budget_missing THEN 100.0 ELSE 0.0 END) AS DOUBLE) AS budget_fb,
                   CAST(AVG(CASE WHEN t.skills_missing THEN 100.0 ELSE 0.0 END) AS DOUBLE) AS skills_fb,
                   CAST(AVG(CASE WHEN t.proposals_missing THEN 100.0 ELSE 0.0 END) AS DOUBLE) AS proposals_fb
            FROM projection_telemetry t
            {telFilter}
            GROUP BY bucket ORDER BY bucket DESC LIMIT 24;
            """, scope.Parameters()).ConfigureAwait(false);

        var orderedTel = telRows.OrderBy(r => r.Text("bucket"), StringComparer.Ordinal).ToArray();
        if (orderedTel.Length > 0)
        {
            series.Add(new SeriesDataset("Title fallback (%)", orderedTel.Select(r => new SeriesPoint(FormatHourBucket(r.Text("bucket")), Math.Round(r.Decimal("title_fb"), 1))).ToArray()));
            series.Add(new SeriesDataset("Budget fallback (%)", orderedTel.Select(r => new SeriesPoint(FormatHourBucket(r.Text("bucket")), Math.Round(r.Decimal("budget_fb"), 1))).ToArray()));
            series.Add(new SeriesDataset("Skills fallback (%)", orderedTel.Select(r => new SeriesPoint(FormatHourBucket(r.Text("bucket")), Math.Round(r.Decimal("skills_fb"), 1))).ToArray()));
            series.Add(new SeriesDataset("Proposals fallback (%)", orderedTel.Select(r => new SeriesPoint(FormatHourBucket(r.Text("bucket")), Math.Round(r.Decimal("proposals_fb"), 1))).ToArray()));
        }
        else
        {
            // Fallback to persisted backlog distribution when no telemetry_events exist yet so chart keeps real backlog facts
            var totalItems = Math.Max(1m, rows.Sum(r => r.Decimal("items")));
            var statusPoints = rows.Select(r => new SeriesPoint($"{r.Text("source_id")} · {r.Text("status")}", Math.Round(r.Decimal("items") * 100m / totalItems, 1))).ToArray();
            series.Add(new SeriesDataset("Queue fallback share (%)", statusPoints));
        }

        cards.Add(new MetricCard("projected_projects", "Projected projects", status.ProjectedProjects.ToString(CultureInfo.InvariantCulture),
            Definition: "Current composite project rows in the rebuildable DuckDB projection."));
        cards.Add(new MetricCard("pending_backlog", "Pending/retryable backlog", pending.ToString(CultureInfo.InvariantCulture),
            Status: pending > 0 ? "warning" : "neutral", Definition: "Count of persisted pending or retryable backlog rows matching filters."));
        cards.Add(new MetricCard("failed_backlog", "Failed backlog", failed.ToString(CultureInfo.InvariantCulture),
            Status: failed > 0 ? "warning" : "neutral", Definition: "Count of persisted failed backlog rows."));
        cards.Add(new MetricCard("projection_observations", "Projection observations", status.ProjectedObservations.ToString(CultureInfo.InvariantCulture),
            Definition: "Live plus archived immutable snapshot observation rows."));

        var table = new DataTable(
            [new TableColumn("source", "Source"), new TableColumn("status", "Backlog status"), new TableColumn("items", "Items", "numeric")],
            rows.Select(row => new TableRow(new Dictionary<string, string?>
            {
                ["source"] = row.Text("source_id"),
                ["status"] = row.Text("status"),
                ["items"] = row.Long("items").ToString(CultureInfo.InvariantCulture),
                ["sort:items"] = SortValue(row.Long("items")),
            })).ToArray(), rows.Count, AnalyticsLimits.MaxDashboardRows);
        if (status.LastErrorCode is not null)
        {
            insights.Add($"Projection warning code: {status.LastErrorCode}.");
        }

        return (table, "Persisted Admin work items, HTTP telemetry, and parser field fallback rates.", false);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadSettingsAsync(
        ProjectionStatus status,
        AnalyticsResourceSnapshot resources,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<string> warnings)
    {
        cards.Add(new MetricCard("schema_version", "Projection schema", status.SchemaVersion.ToString(CultureInfo.InvariantCulture),
            Definition: "DuckDB projection schema version; SQLite remains authoritative."));
        cards.Add(new MetricCard("archive_partitions", "Verified Parquet partitions", status.ArchivePartitions.ToString(CultureInfo.InvariantCulture),
            Definition: "Manifested ZSTD Parquet partitions available to the observation view."));
        cards.Add(new MetricCard("memory_ratio", "Container memory usage", resources.MemoryUsageRatio.ToString("P1", CultureInfo.InvariantCulture),
            Status: resources.HardMemoryPressure ? "warning" : "neutral",
            Definition: "Cgroup memory.current/memory.max when available; otherwise working-set fallback. Hard pressure begins at 88%."));
        cards.Add(new MetricCard("disk_free", "Disk free", resources.DiskFreeRatio.ToString("P1", CultureInfo.InvariantCulture),
            Status: resources.CriticalDiskPressure ? "warning" : "neutral",
            Definition: "Available bytes divided by total bytes on the data-root volume. Critical pressure begins at 10% free."));

        var storageRows = await QueryAsync("""
            SELECT recorded_at, sqlite_mb, duckdb_mb, archive_mb
            FROM projection_storage_history
            ORDER BY recorded_at ASC
            LIMIT 60;
            """, []).ConfigureAwait(false);
        if (storageRows.Count > 0)
        {
            series.Add(new SeriesDataset("SQLite storage (MB)", storageRows.Select(r => new SeriesPoint(FormatHourBucket(r.Text("recorded_at")), Math.Round(r.Decimal("sqlite_mb"), 2))).ToArray()));
            series.Add(new SeriesDataset("DuckDB storage (MB)", storageRows.Select(r => new SeriesPoint(FormatHourBucket(r.Text("recorded_at")), Math.Round(r.Decimal("duckdb_mb"), 2))).ToArray()));
            series.Add(new SeriesDataset("Archive storage (MB)", storageRows.Select(r => new SeriesPoint(FormatHourBucket(r.Text("recorded_at")), Math.Round(r.Decimal("archive_mb"), 2))).ToArray()));
        }

        if (resources.HardMemoryPressure)
        {
            warnings.Add("Hard memory pressure is active; optional exports are refused.");
        }

        if (resources.CriticalDiskPressure)
        {
            warnings.Add("Critical disk pressure is active; optional exports and maintenance writes are refused.");
        }

        var rows = new[]
        {
            new TableRow(new Dictionary<string, string?> { ["setting"] = "Analytics engine", ["value"] = "DuckDB rebuildable projection" }),
            new TableRow(new Dictionary<string, string?> { ["setting"] = "Authoritative store", ["value"] = "SQLite admin_live.db" }),
            new TableRow(new Dictionary<string, string?> { ["setting"] = "DuckDB memory limit", ["value"] = AnalyticsLimits.DuckDbMemoryLimit }),
            new TableRow(new Dictionary<string, string?> { ["setting"] = "DuckDB threads", ["value"] = AnalyticsLimits.DuckDbThreads.ToString(CultureInfo.InvariantCulture) }),
            new TableRow(new Dictionary<string, string?> { ["setting"] = "Projection batch rows", ["value"] = AnalyticsLimits.ProjectionBatchSize.ToString(CultureInfo.InvariantCulture) }),
            new TableRow(new Dictionary<string, string?> { ["setting"] = "Export row limit", ["value"] = AnalyticsLimits.MaxExportRows.ToString(CultureInfo.InvariantCulture) }),
            new TableRow(new Dictionary<string, string?> { ["setting"] = "Export byte limit", ["value"] = AnalyticsLimits.MaxExportBytes.ToString(CultureInfo.InvariantCulture) }),
            new TableRow(new Dictionary<string, string?> { ["setting"] = "Archive retention days", ["value"] = AnalyticsLimits.ArchiveRetentionDays.ToString(CultureInfo.InvariantCulture) }),
            new TableRow(new Dictionary<string, string?> { ["setting"] = "Last projection error", ["value"] = status.LastErrorCode ?? "none" }),
        };
        return (new DataTable([new TableColumn("setting", "Setting"), new TableColumn("value", "Value")], rows, rows.Length),
            "Non-secret storage and resource configuration.", false);
    }

    private async Task<IReadOnlyList<AnalyticsRow>> QueryAsync(
        string sql,
        IReadOnlyList<AnalyticsParameter> parameters,
        int maximumRows = AnalyticsLimits.MaxDashboardRows,
        CancellationToken cancellationToken = default)
    {
        var result = await projection.QueryRowsAsync(sql, parameters, maximumRows, cancellationToken, readLease).ConfigureAwait(false);
        return result.Match(value => value, error => throw new InvalidOperationException(error.Code));
    }

    private static string FormatDateBucket(string raw) =>
        CanonicalTimestamp.TryParseUtc(raw, out DateTimeOffset dt)
            ? dt.ToString("MMM dd", CultureInfo.InvariantCulture)
            : raw;

    private static string FormatHourBucket(string raw) =>
        CanonicalTimestamp.TryParseUtc(raw, out DateTimeOffset dt)
            ? dt.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)
            : raw;

    private static MetricCard UnavailableCard(string key, string label, int minimumSample) =>
        new(key, label, "—", Status: "unavailable",
            Definition: $"Requires captured observations; minimum sample {minimumSample}.");

    private static string MetricStatus(long sample) => sample >= AnalyticsLimits.MinimumProjectSample ? "neutral" : "insufficient";

    private static string? SortValue(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string? SortValue(decimal? value) => value?.ToString(CultureInfo.InvariantCulture);
    private static string? SortValue(double? value) => value?.ToString("R", CultureInfo.InvariantCulture);

    private static string FormatMoney(double? value, string currency, long sample)
    {
        if (value is null || sample < AnalyticsLimits.MinimumProjectSample)
        {
            return "—";
        }

        return $"{value.Value.ToString("#,##0.##", CultureInfo.InvariantCulture)} {currency}";
    }

    private static string FormatThreshold(double? value, long sample, string suffix = "")
    {
        if (value is null || sample < AnalyticsLimits.MinimumProjectSample)
        {
            return "—";
        }

        return $"{value.Value.ToString("#,##0.##", CultureInfo.InvariantCulture)}{suffix}";
    }

    private static string SourceLabel(SourceRegistry registry, string source) =>
        SourceId.TryFrom(PlainString.From(source), out var id) && registry.TryGet(id, out var descriptor)
            ? descriptor.DisplayNameLatin
            : source;

    private static string Currency(SourceRegistry registry, string source) =>
        SourceId.TryFrom(PlainString.From(source), out var id) && registry.TryGet(id, out var descriptor)
            ? descriptor.CurrencySuffix
            : "source currency";

    private static string BandLabel(string band) =>
        BudgetBandKey.TryFrom(PlainString.From(band), out BudgetBandKey bandKey)
        && BudgetBandProfile.Profiles.Any(profile => profile.BandKey == bandKey)
            ? BudgetBandProfile.ResolveLabel(bandKey, LanguageTag.English).Value
            : "Unknown";

    private static string BriefBucketLabel(string bucket) => bucket switch
    {
        "lt_30" => "<30 words",
        "30_99" => "30–99 words",
        "100_299" => "100–299 words",
        "300_plus" => "300+ words",
        _ => "Unknown",
    };

    private static string WeekdayLabel(int day) => day switch
    {
        0 => "Sun",
        1 => "Mon",
        2 => "Tue",
        3 => "Wed",
        4 => "Thu",
        5 => "Fri",
        6 => "Sat",
        _ => day.ToString(CultureInfo.InvariantCulture),
    };
}

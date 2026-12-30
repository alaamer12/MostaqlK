using System.Globalization;
using MostaqlK.Admin.Contracts;
using MostaqlK.Core;
using MostaqlK.Core.Business;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using static MostaqlK.Admin.Analytics.TypedArgs;

namespace MostaqlK.Admin.Analytics;

public sealed record DashboardPageResult(
    DashboardPayload Payload,
    NonEmptyString Definition,
    IReadOnlyList<NonEmptyString> Warnings,
    IReadOnlyList<NonEmptyString> Insights,
    PlainBool IsPartial = default,
    PlainBool IsUnavailable = default);

public sealed class DashboardPageReader(IAnalyticsProjection projection, AnalyticsReadLease readLease)
{
    private const string FixedBudgetFilter = "p.budget_shape IN ('exact', 'range') AND p.budget_mid IS NOT NULL";
    private const string HourlyBudgetFilter = "p.budget_shape = 'hourly_range' AND p.budget_mid IS NOT NULL";
    public async Task<Result<DashboardPageResult>> ReadAsync(
        AnalyticsScope scope,
        NonNegativeInt sampleCount,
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
            var insights = new List<NonEmptyString>();
            var warnings = new List<NonEmptyString>();
            DataTable? table;
            string definition;
            var isPartial = false;
            var isUnavailable = false;

            switch (scope.Page.ToString())
            {
                case "overview":
                    (table, definition, isPartial) = await ReadOverviewAsync(scope, sampleCount.Value, cards, series, categories, insights, registry).ConfigureAwait(false);
                    break;
                case "lifecycle":
                    (table, definition, isPartial) = await ReadLifecycleAsync(scope, sampleCount.Value, cards, series, insights).ConfigureAwait(false);
                    warnings.Add(Text("Lifecycle history contains immutable Admin snapshot observations and recorded status transitions."));
                    break;
                case "economics":
                    (table, definition, isPartial) = await ReadEconomicsAsync(scope, cards, series, categories, registry).ConfigureAwait(false);
                    warnings.Add(Text("GMV is estimated posted/awarded budget midpoint. Amounts remain separated by source currency."));
                    break;
                case "skills":
                    (table, definition, isPartial) = await ReadSkillsAsync(scope, cards, series, categories, insights).ConfigureAwait(false);
                    warnings.Add(Text($"Skill groups below {AnalyticsLimits.MinimumProjectSample} distinct projects are suppressed."));
                    break;
                case "clients":
                    (table, definition, isPartial) = await ReadClientsAsync(scope, cards, series, insights).ConfigureAwait(false);
                    warnings.Add(Text("Client views are aggregate and pseudonymous; names, profile URLs, and avatars are not projected or exported."));
                    warnings.Add(Text($"Owner groups below {AnalyticsLimits.MinimumProjectSample} distinct projects are suppressed."));
                    break;
                case "freelancers":
                    (table, definition, isPartial, isUnavailable) = await ReadFreelancersAsync(scope, cards, series, insights).ConfigureAwait(false);
                    if (isUnavailable)
                    {
                        warnings.Add(Text("No bidder observations exist in the current scope yet."));
                    }
                    else
                    {
                        warnings.Add(Text("Bidder views are aggregate and pseudonymous; identifiable profile links are not exposed."));
                    }

                    break;
                case "timing":
                    (table, definition, isPartial) = await ReadTimingAsync(scope, cards, series, insights).ConfigureAwait(false);
                    warnings.Add(Text("Heatmaps use UTC first-observation time (discovered_at)."));
                    break;
                case "content":
                    (table, definition, isPartial) = await ReadContentAsync(scope, cards, series, categories, insights).ConfigureAwait(false);
                    warnings.Add(Text("Brief word counts are computed from at most the first 100,000 description characters."));
                    break;
                case "scoring":
                    (table, definition, isPartial) = await ReadScoringAsync(scope, sampleCount.Value, cards, series, insights).ConfigureAwait(false);
                    warnings.Add(Text("Evidence score reflects deterministic completeness criteria combined with observed fill calibration."));
                    break;
                case "telemetry":
                    (table, definition, isPartial) = await ReadTelemetryAsync(scope, projectionStatus, cards, series, insights).ConfigureAwait(false);
                    break;
                case "settings":
                    (table, definition, isPartial) = await ReadSettingsAsync(projectionStatus, resources, cards, series, warnings).ConfigureAwait(false);
                    break;
                default:
                    return Result<DashboardPageResult>.Err(AnalyticsErrors.InvalidPage(scope.Page.AsPlain()));
            }

            if (sampleCount.Value == 0 && scope.Page != AdminPageKey.Settings && scope.Page != AdminPageKey.Freelancers)
            {
                insights.Add(Text("No authoritative project rows match this source, date range, cohort, and filter set."));
            }

            return Result<DashboardPageResult>.Ok(new DashboardPageResult(
                new DashboardPayload(cards, series, categories, table, insights),
                Text(definition), warnings, insights, PlainBool.From(isPartial), PlainBool.From(isUnavailable)));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Result<DashboardPageResult>.Err(AnalyticsErrors.ProjectionUnavailable(Text("Dashboard page query"), exception));
        }
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadOverviewAsync(
        AnalyticsScope scope,
        int sampleCount,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<CategoryValue> categories,
        List<NonEmptyString> insights,
        SourceRegistry registry)
    {
        var predicate = scope.ProjectPredicate(PS("p"));
        var rows = await QueryAsync($"""
            SELECT p.source_id,
                   CAST(COUNT(*) AS BIGINT) AS projects,
                   CAST(COUNT(*) FILTER (WHERE {FixedBudgetFilter}) AS BIGINT) AS budget_known,
                   CAST(COUNT(*) FILTER (WHERE {HourlyBudgetFilter}) AS BIGINT) AS hourly_known,
                   CAST(COUNT(*) FILTER (WHERE p.budget_shape = 'unset') AS BIGINT) AS unset_budget_count,
                   CAST(COUNT(*) FILTER (WHERE lower(p.enrichment_status) = 'enriched') AS BIGINT) AS enriched,
                   CAST(COUNT(*) FILTER (WHERE p.proposal_count IS NOT NULL) AS BIGINT) AS proposals_known,
                   CAST(COUNT(*) FILTER (WHERE lower(COALESCE(p.project_status, '')) IN ('in_progress', 'completed', 'awarded', 'closed')) AS BIGINT) AS awarded_like,
                   CAST(MEDIAN(p.budget_mid) FILTER (WHERE {FixedBudgetFilter}) AS DOUBLE) AS median_budget,
                   CAST(MEDIAN(p.budget_mid) FILTER (WHERE {HourlyBudgetFilter}) AS DOUBLE) AS median_hourly_rate,
                   CAST(MEDIAN(p.proposal_count) AS DOUBLE) AS median_proposals
            FROM projection_projects p
            WHERE {predicate}
            GROUP BY p.source_id ORDER BY p.source_id;
            """, scope.Parameters()).ConfigureAwait(false);

        var fixedByCurrency = await QueryAsync($"""
            SELECT p.source_id,
                   COALESCE(NULLIF(p.budget_currency_iso, ''), 'unknown') AS currency,
                   CAST(COUNT(*) AS BIGINT) AS budget_known,
                   CAST(MEDIAN(p.budget_mid) AS DOUBLE) AS median_budget
            FROM projection_projects p
            WHERE {predicate} AND {FixedBudgetFilter}
            GROUP BY p.source_id, currency
            ORDER BY p.source_id, currency;
            """, scope.Parameters()).ConfigureAwait(false);

        var hourlyByCurrency = await QueryAsync($"""
            SELECT p.source_id,
                   COALESCE(NULLIF(p.budget_currency_iso, ''), 'unknown') AS currency,
                   CAST(COUNT(*) AS BIGINT) AS hourly_known,
                   CAST(MEDIAN(p.budget_mid) AS DOUBLE) AS median_hourly
            FROM projection_projects p
            WHERE {predicate} AND {HourlyBudgetFilter}
            GROUP BY p.source_id, currency
            ORDER BY p.source_id, currency;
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

        var nAwards = timeToHireRows.FirstOrDefault()?.Long(K("n_awards")).Value ?? 0;
        var medianHireHours = timeToHireRows.FirstOrDefault()?.NullableDouble(K("median_hours"))?.Value;
        var totalAwardedLike = rows.Sum(r => r.Long(K("awarded_like")).Value);
        var fillRate = sampleCount > 0 ? Math.Round((double)totalAwardedLike * 100d / sampleCount, 1) : 0d;

        cards.Add(Card("projects", "Projects in scope", sampleCount.ToString(CultureInfo.InvariantCulture),
            Definition: "Count of distinct composite source/site project rows matching all filters."));
        cards.Add(Card("fill_rate", "Observed fill rate",
            sampleCount > 0 ? $"{fillRate:0.0}%" : Placeholder.Unknown,
            Status: sampleCount >= AnalyticsLimits.MinimumProjectSample ? MetricStatus.Positive : MetricStatus.Neutral,
            Definition: "Percentage of projects in scope that reached awarded, in-progress, or completed state."));
        cards.Add(Card("median_time_to_hire", "Median time-to-hire",
            medianHireHours.HasValue && nAwards > 0 ? $"{medianHireHours.Value:0.0} hrs" : Placeholder.Unknown,
            Status: nAwards > 0 ? MetricStatus.Neutral : MetricStatus.Insufficient,
            Definition: "Median elapsed hours from first discovery to first observed award transition."));

        foreach (var row in fixedByCurrency)
        {
            var source = row.Text(K("source_id"));
            var label = SourceLabel(registry, source);
            var cur = row.Text(K("currency")).Value;
            var budgetSample = row.Long(K("budget_known")).Value;
            cards.Add(Card($"median_budget_{source}_{cur}", $"{label} median fixed budget ({cur})",
                FormatMoney(row.NullableDouble(K("median_budget"))?.Value, cur, budgetSample),
                Status: SampleStatus(budgetSample),
                Definition: $"Median of fixed project budget midpoints (exact/range only) in {cur}; excludes hourly rates and unset/qualitative shapes. Minimum {AnalyticsLimits.MinimumProjectSample} projects."));
        }

        foreach (var row in hourlyByCurrency)
        {
            var source = row.Text(K("source_id"));
            var label = SourceLabel(registry, source);
            var cur = row.Text(K("currency")).Value;
            var hourlySample = row.Long(K("hourly_known")).Value;
            cards.Add(Card($"median_hourly_{source}_{cur}", $"{label} median hourly rate ({cur}/hr)",
                FormatMoney(row.NullableDouble(K("median_hourly"))?.Value, $"{cur}/hr", hourlySample),
                Status: SampleStatus(hourlySample),
                Definition: $"Median of hourly_range rate midpoints in {cur}/hr; separated from fixed project budgets. Minimum {AnalyticsLimits.MinimumProjectSample} projects."));
        }

        foreach (var row in rows)
        {
            var source = row.Text(K("source_id"));
            var label = SourceLabel(registry, source);
            cards.Add(Card($"enriched_{source}", $"{label} enriched", row.Long(K("enriched")).ToString(),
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
            var label = FormatDateBucket(row.Text(K("bucket")));
            var total = row.Decimal(K("projects")).Value;
            var awards = row.Decimal(K("awards")).Value;
            var sameDay = row.Decimal(K("same_day_awards")).Value;
            var rate = total > 0 ? Math.Round(sameDay * 100m / total, 1) : 0m;
            postedPoints.Add(Point(label, total));
            awardPoints.Add(Point(label, awards));
            sameDayRatePoints.Add(Point(label, rate));
        }

        series.Add(Series("First-observed projects", postedPoints));
        series.Add(Series("Awards occurring", awardPoints));
        series.Add(Series("Same-day award rate (%)", sameDayRatePoints));

        var statuses = await QueryAsync($"""
            SELECT p.source_id, COALESCE(NULLIF(p.project_status, ''), 'unknown') AS status,
                   CAST(COUNT(*) AS BIGINT) AS projects
            FROM projection_projects p WHERE {predicate}
            GROUP BY p.source_id, status ORDER BY projects DESC LIMIT 20;
            """, scope.Parameters()).ConfigureAwait(false);
        categories.AddRange(statuses.Select(row => Cat(
            $"{SourceLabel(registry, row.Text(K("source_id")))} · {row.Text(K("status"))}", row.Decimal(K("projects")))));
        if (rows.Count > 0)
        {
            var largest = rows.OrderByDescending(row => row.Long(K("projects")).Value).First();
            insights.Add(Text($"{SourceLabel(registry, largest.Text(K("source_id")))} contributes {largest.Long(K("projects"))} of {sampleCount} matching projects."));
        }

        var table = Table(
            [
                Col("source", "Source"), Col("projects", "Projects", "numeric"),
                Col("budget_known", "Budget known", "numeric"), Col("enriched", "Enriched", "numeric"),
                Col("median_budget", "Median budget", "numeric"), Col("median_proposals", "Median proposals", "numeric"),
            ],
            rows.Select(row => Row(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["source"] = SourceLabel(registry, row.Text(K("source_id"))),
                ["projects"] = row.Long(K("projects")).ToString(),
                ["budget_known"] = row.Long(K("budget_known")).ToString(),
                ["unset_budget_count"] = row.Long(K("unset_budget_count")).ToString(),
                ["enriched"] = row.Long(K("enriched")).ToString(),
                ["median_budget"] = FormatMoney(row.NullableDouble(K("median_budget"))?.Value, Currency(registry, row.Text(K("source_id"))), row.Long(K("budget_known")).Value),
                ["median_proposals"] = FormatThreshold(row.NullableDouble(K("median_proposals"))?.Value, row.Long(K("proposals_known")).Value),
                ["sort:projects"] = SortValue(row.Long(K("projects")).Value),
                ["sort:budget_known"] = SortValue(row.Long(K("budget_known")).Value),
                ["sort:enriched"] = SortValue(row.Long(K("enriched")).Value),
                ["sort:median_budget"] = row.Long(K("budget_known")).Value >= AnalyticsLimits.MinimumProjectSample ? SortValue(row.NullableDouble(K("median_budget"))?.Value) : null,
                ["sort:median_proposals"] = row.Long(K("proposals_known")).Value >= AnalyticsLimits.MinimumProjectSample ? SortValue(row.NullableDouble(K("median_proposals"))?.Value) : null,
            })).ToArray(), rows.Count, Math.Min(20, AnalyticsLimits.MaxDashboardRows));

        var isPartial = sampleCount > 0 && postedPoints.Count == 0;
        return (table, "Overview counts, award velocity, and per-source descriptive medians. Financial values are never summed across currencies.", isPartial);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadLifecycleAsync(
        AnalyticsScope scope,
        int sampleCount,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<NonEmptyString> insights)
    {
        var obsPredicate = scope.ProjectPredicate(PS("o"));
        var projPredicate = scope.ProjectPredicate(PS("p"));
        var observations = await QueryAsync($"""
            SELECT CAST(COUNT(*) AS BIGINT) AS observations,
                   CAST(COUNT(DISTINCT project_key) AS BIGINT) AS observed_projects,
                   CAST(MEDIAN(proposal_count) AS DOUBLE) AS median_proposals
            FROM analytics_observations o WHERE {obsPredicate};
            """, scope.Parameters()).ConfigureAwait(false);
        var obsRow = observations.FirstOrDefault();
        var observationCount = obsRow?.Long(K("observations")).Value ?? 0;
        var observedProjects = obsRow?.Long(K("observed_projects")).Value ?? 0;

        var awardStats = await QueryAsync($"""
            WITH award_events AS (
                SELECT e.source_id, e.project_key, MIN(e.observed_at) AS awarded_at
                FROM projection_lifecycle_events e
                WHERE lower(COALESCE(e.new_status, '')) IN ('in_progress', 'completed', 'awarded')
                GROUP BY e.source_id, e.project_key
            )
            SELECT CASE WHEN p.budget_mid IS NULL OR p.budget_shape NOT IN ('exact', 'range') THEN 'unset'
                        WHEN p.budget_mid < 200 THEN '<200'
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
            WHERE {projPredicate} AND {FixedBudgetFilter} AND a.awarded_at >= p.discovered_at
            GROUP BY tier ORDER BY MIN(p.budget_mid);
            """, scope.Parameters()).ConfigureAwait(false);

        var validAwardMedians = awardStats
            .Select(r => r.NullableDouble(K("med_h"))?.Value)
            .Where(v => v.HasValue)
            .Select(v => v!.Value)
            .ToArray();
        var overallMedianHours = validAwardMedians.Length > 0 ? validAwardMedians.Average() : (double?)null;

        cards.Add(Card("observations", "Projection observations", observationCount.ToString(CultureInfo.InvariantCulture),
            Definition: "Distinct immutable snapshot events recorded by the authoritative Admin store."));
        cards.Add(Card("observed_projects", "Projects with observations", observedProjects.ToString(CultureInfo.InvariantCulture),
            Definition: "Distinct composite project keys in the observation view."));
        cards.Add(Card("median_proposals", "Median observed proposals",
            FormatThreshold(obsRow?.NullableDouble(K("median_proposals"))?.Value, observedProjects),
            Status: SampleStatus(observedProjects),
            Definition: $"Median proposal_count across observations; minimum {AnalyticsLimits.MinimumProjectSample} distinct projects."));
        cards.Add(Card("time_to_hire", "Median time-to-hire",
            overallMedianHours.HasValue ? $"{overallMedianHours.Value:0.0} hrs" : Placeholder.Unknown,
            Status: overallMedianHours.HasValue ? MetricStatus.Positive : MetricStatus.Insufficient,
            Definition: "Median hours from discovery to recorded award event across tiered projects."));

        // 1. Survival curve (4 stepline series: Low <500, Mid 500-999, High 1000+, Unset/Unknown)
        var survivalData = await QueryAsync($"""
            WITH project_end AS (
                SELECT p.project_key,
                       p.discovered_at,
                       CASE WHEN p.budget_mid IS NULL OR p.budget_shape NOT IN ('exact', 'range') THEN 'Unset / Unknown'
                            WHEN p.budget_mid < 500 THEN 'Budget <500'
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
        string[] tiers = ["Budget <500", "Budget 500–999", "Budget 1000+", "Unset / Unknown"];
        foreach (var tier in tiers)
        {
            var match = survivalData.FirstOrDefault(r => string.Equals(r.Text(K("tier")).Value, tier, StringComparison.Ordinal));
            var total = match?.Long(K("total")).Value ?? 0;
            var points = ageLabels.Select((lbl, idx) =>
            {
                decimal? pct = total > 0 ? Math.Round((decimal)match!.Long(K(ageCols[idx])).Value * 100m / total, 1) : null;
                return Point(lbl, pct);
            }).ToArray();
            series.Add(Series($"{tier} survival (%)", points));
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
            var r = velocityRows.FirstOrDefault(row => row.Int(K("age_idx")).Value == b.Idx);
            return Point(b.Label, r?.NullableDecimal(K("med_p"))?.Value);
        }).ToArray();
        var p75Points = velocityBuckets.Select(b =>
        {
            var r = velocityRows.FirstOrDefault(row => row.Int(K("age_idx")).Value == b.Idx);
            return Point(b.Label, r?.NullableDecimal(K("p75_p"))?.Value);
        }).ToArray();
        series.Add(Series("Median cumulative proposals", medPoints));
        series.Add(Series("P75 cumulative proposals", p75Points));

        // 3. Status Outcomes (1 outcome bar series)
        var outcomeRows = await QueryAsync($"""
            SELECT COALESCE(NULLIF(lower(p.project_status), ''), 'unknown') AS status,
                   CAST(COUNT(*) AS BIGINT) AS projects
            FROM projection_projects p
            WHERE {projPredicate}
            GROUP BY status ORDER BY projects DESC;
            """, scope.Parameters()).ConfigureAwait(false);
        series.Add(Series("Status outcomes", outcomeRows.Select(r =>
            Point(r.Text(K("status")).Value, r.Decimal(K("projects")).Value)).ToArray()));

        // 4. Time-to-Hire Distribution BoxPlot (1 boxplot series)
        var boxPoints = awardStats.Select(r =>
            Point(
                r.Text(K("tier")).Value,
                Math.Round(r.Decimal(K("med_h")).Value, 1),
                Min: Math.Round(r.Decimal(K("min_h")).Value, 1),
                Q1: Math.Round(r.Decimal(K("q1_h")).Value, 1),
                Q3: Math.Round(r.Decimal(K("q3_h")).Value, 1),
                Max: Math.Round(r.Decimal(K("max_h")).Value, 1))).ToArray();
        series.Add(Series("Time-to-hire hours", boxPoints));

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
            insights.Add(Text($"{observationCount} immutable snapshot observations cover {observedProjects} composite project keys."));
        }

        var table = Table(
            [
                Col("project_key", "Project key"), Col("source", "Source"),
                Col("observed_at", "Observed at (UTC)"), Col("status", "Status"),
                Col("proposals", "Proposals", "numeric"), Col("budget_mid", "Budget midpoint (source currency)", "numeric"),
                Col("enrichment", "Enrichment"),
            ],
            latest.Select(row => Row(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["project_key"] = row.Text(K("project_key")).Value,
                ["source"] = row.Text(K("source_id")).Value,
                ["observed_at"] = row.NullableUtcDateTime(K("observed_at")) is { } observed ? CanonicalTimestamp.FormatUtc(observed.Primitive) : null,
                ["status"] = row.NullableText(K("project_status"))?.Value,
                ["proposals"] = row.Long(K("proposal_count")).ToString(),
                ["budget_mid"] = row.NullableDecimal(K("budget_mid"))?.Value.ToString(CultureInfo.InvariantCulture),
                ["enrichment"] = row.Text(K("enrichment_status")).Value,
                ["sort:proposals"] = SortValue(row.Long(K("proposal_count")).Value),
                ["sort:budget_mid"] = SortValue(row.NullableDecimal(K("budget_mid"))?.Value),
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
        var predicate = scope.ProjectPredicate(PS("p"));
        var rows = await QueryAsync($"""
            SELECT p.source_id,
                   COALESCE(NULLIF(p.budget_currency_iso, ''), 'unknown') AS currency,
                   CAST(COUNT(*) FILTER (WHERE {FixedBudgetFilter}) AS BIGINT) AS budget_known,
                   CAST(COUNT(*) FILTER (WHERE p.budget_shape = 'unset') AS BIGINT) AS unset_budget_count,
                   CAST(MEDIAN(p.budget_mid) FILTER (WHERE {FixedBudgetFilter}) AS DOUBLE) AS median_budget,
                   CAST(SUM(p.budget_mid) FILTER (WHERE {FixedBudgetFilter}) AS DOUBLE) AS estimated_gmv,
                   CAST(COUNT(*) FILTER (WHERE p.delivery_days IS NOT NULL) AS BIGINT) AS delivery_known,
                   CAST(MEDIAN(p.delivery_days) AS DOUBLE) AS median_delivery_days
            FROM projection_projects p WHERE {predicate}
            GROUP BY p.source_id, currency
            ORDER BY p.source_id, currency;
            """, scope.Parameters()).ConfigureAwait(false);
        var hourlyRows = await QueryAsync($"""
            SELECT p.source_id,
                   COALESCE(NULLIF(p.budget_currency_iso, ''), 'unknown') AS currency,
                   CAST(COUNT(*) AS BIGINT) AS hourly_known,
                   CAST(MEDIAN(p.budget_mid) AS DOUBLE) AS median_hourly_rate
            FROM projection_projects p
            WHERE {predicate} AND {HourlyBudgetFilter}
            GROUP BY p.source_id, currency
            ORDER BY p.source_id, currency;
            """, scope.Parameters()).ConfigureAwait(false);
        foreach (var row in rows)
        {
            var source = row.Text(K("source_id"));
            var known = row.Long(K("budget_known")).Value;
            var currency = row.Text(K("currency")).Value;
            if (known > 0)
            {
                cards.Add(Card($"estimated_gmv_{source}_{currency}", $"{SourceLabel(registry, source)} estimated posted GMV ({currency})",
                    FormatMoney(row.NullableDouble(K("estimated_gmv"))?.Value, currency, known),
                    Status: SampleStatus(known),
                    Definition: $"Sum of fixed project budget midpoints (exact/range only) in {currency}; excludes hourly rates and unset/qualitative shapes. Minimum {AnalyticsLimits.MinimumProjectSample} projects. Never realized revenue."));
            }

            cards.Add(Card($"median_delivery_{source}_{currency}", $"{SourceLabel(registry, source)} median delivery ({currency})",
                FormatThreshold(row.NullableDouble(K("median_delivery_days"))?.Value, row.Long(K("delivery_known")).Value, " days"),
                Status: SampleStatus(row.Long(K("delivery_known")).Value),
                Definition: $"Median requested delivery_days; minimum {AnalyticsLimits.MinimumProjectSample} projects with a known delivery duration."));
        }
        foreach (var row in hourlyRows)
        {
            var source = row.Text(K("source_id"));
            var known = row.Long(K("hourly_known")).Value;
            var currency = row.Text(K("currency")).Value;
            cards.Add(Card($"median_hourly_{source}_{currency}", $"{SourceLabel(registry, source)} median hourly rate ({currency}/hr)",
                FormatMoney(row.NullableDouble(K("median_hourly_rate"))?.Value, $"{currency}/hr", known),
                Status: SampleStatus(known),
                Definition: $"Median hourly_range rate midpoint in {currency}/hr; separated from fixed project GMV. Minimum {AnalyticsLimits.MinimumProjectSample} projects."));
        }

        // 1. Calendar Estimated GMV Flow (3 grouped bar series: Posted, Awarded, Completed — fixed budgets only)
        var gmvWeekly = await QueryAsync($"""
            SELECT CAST(date_trunc('week', p.discovered_at) AS DATE) AS bucket,
                   CAST(SUM(p.budget_mid) AS DOUBLE) AS posted_gmv,
                   CAST(SUM(p.budget_mid) FILTER (WHERE lower(COALESCE(p.project_status, '')) IN ('in_progress', 'completed', 'awarded')) AS DOUBLE) AS awarded_gmv,
                   CAST(SUM(p.budget_mid) FILTER (WHERE lower(COALESCE(p.project_status, '')) = 'completed') AS DOUBLE) AS completed_gmv
            FROM projection_projects p
            WHERE {predicate} AND {FixedBudgetFilter}
            GROUP BY bucket ORDER BY bucket LIMIT 512;
            """, scope.Parameters()).ConfigureAwait(false);

        series.Add(Series("Posted estimated GMV", gmvWeekly.Select(r => Point(FormatDateBucket(r.Text(K("bucket"))), r.NullableDecimal(K("posted_gmv")) is { } v ? Math.Round(v.Value, 0) : null)).ToArray()));
        series.Add(Series("Awarded estimated GMV", gmvWeekly.Select(r => Point(FormatDateBucket(r.Text(K("bucket"))), r.NullableDecimal(K("awarded_gmv")) is { } v ? Math.Round(v.Value, 0) : null)).ToArray()));
        series.Add(Series("Completed estimated GMV", gmvWeekly.Select(r => Point(FormatDateBucket(r.Text(K("bucket"))), r.NullableDecimal(K("completed_gmv")) is { } v ? Math.Round(v.Value, 0) : null)).ToArray()));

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
            var tot = r.Decimal(K("total")).Value;
            return Point(FormatDateBucket(r.Text(K("bucket"))), tot > 0 ? Math.Round(r.Decimal(K(col)).Value * 100m / tot, 1) : 0m);
        }).ToArray();

        series.Add(Series($"Tier {BudgetBandProfile.ResolveLabel(BudgetBandKey.Lt100, LanguageTag.English)} (%)", SharePoints("lt_100")));
        series.Add(Series($"Tier {BudgetBandProfile.ResolveLabel(BudgetBandKey.Band100To499, LanguageTag.English)} (%)", SharePoints("b_100_499")));
        series.Add(Series($"Tier {BudgetBandProfile.ResolveLabel(BudgetBandKey.Band500To999, LanguageTag.English)} (%)", SharePoints("b_500_999")));
        series.Add(Series($"Tier {BudgetBandProfile.ResolveLabel(BudgetBandKey.Gte1000, LanguageTag.English)} (%)", SharePoints("gte_1000")));
        series.Add(Series("Tier Unknown (%)", SharePoints("unk")));

        var bands = await QueryAsync($"""
            SELECT p.source_id, COALESCE(p.budget_band, 'unknown') AS band,
                   CAST(COUNT(*) AS BIGINT) AS projects
            FROM projection_projects p WHERE {predicate}
            GROUP BY p.source_id, band ORDER BY projects DESC LIMIT 20;
            """, scope.Parameters()).ConfigureAwait(false);
        categories.AddRange(bands.Select(row => Cat(
            $"{SourceLabel(registry, row.Text(K("source_id")))} · {BandLabel(row.Text(K("band")))}", row.Decimal(K("projects")))));

        var table = Table(
            [Col("source", "Source"), Col("currency", "Currency"), Col("budget_known", "Fixed budgets", "numeric"),
                Col("median_budget", "Median midpoint", "numeric"), Col("estimated_gmv", "Estimated posted GMV", "numeric"),
                Col("median_delivery_days", "Median delivery days", "numeric")],
            rows.Select(row => Row(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["source"] = SourceLabel(registry, row.Text(K("source_id"))),
                ["currency"] = row.Text(K("currency")).Value,
                ["budget_known"] = row.Long(K("budget_known")).ToString(),
                ["unset_budget_count"] = row.Long(K("unset_budget_count")).ToString(),
                ["median_budget"] = FormatMoney(row.NullableDouble(K("median_budget"))?.Value, row.Text(K("currency")).Value, row.Long(K("budget_known")).Value),
                ["estimated_gmv"] = FormatMoney(row.NullableDouble(K("estimated_gmv"))?.Value, row.Text(K("currency")).Value, row.Long(K("budget_known")).Value),
                ["median_delivery_days"] = FormatThreshold(row.NullableDouble(K("median_delivery_days"))?.Value, row.Long(K("delivery_known")).Value),
                ["sort:budget_known"] = SortValue(row.Long(K("budget_known")).Value),
                ["sort:median_budget"] = row.Long(K("budget_known")).Value >= AnalyticsLimits.MinimumProjectSample ? SortValue(row.NullableDouble(K("median_budget"))?.Value) : null,
                ["sort:estimated_gmv"] = row.Long(K("budget_known")).Value >= AnalyticsLimits.MinimumProjectSample ? SortValue(row.NullableDouble(K("estimated_gmv"))?.Value) : null,
                ["sort:median_delivery_days"] = row.Long(K("delivery_known")).Value >= AnalyticsLimits.MinimumProjectSample ? SortValue(row.NullableDouble(K("median_delivery_days"))?.Value) : null,
            })).ToArray(), rows.Count, Math.Min(20, AnalyticsLimits.MaxDashboardRows));
        return (table, "Per-source budget midpoint economics and weekly GMV/tier composition.", gmvWeekly.Count == 0 && rows.Count > 0);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadSkillsAsync(
        AnalyticsScope scope,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<CategoryValue> categories,
        List<NonEmptyString> insights)
    {
        var predicate = scope.ProjectPredicate(PS("p"));
        var rows = await QueryAsync($"""
            SELECT p.source_id, sk.skill_name,
                   COALESCE(NULLIF(p.budget_currency_iso, ''), 'unknown') AS currency,
                   CAST(COUNT(DISTINCT p.project_key) AS BIGINT) AS projects,
                   CAST(COUNT(DISTINCT p.project_key) FILTER (WHERE {FixedBudgetFilter}) AS BIGINT) AS budget_known,
                   CAST(COUNT(DISTINCT p.project_key) FILTER (WHERE p.proposal_count IS NOT NULL) AS BIGINT) AS proposals_known,
                   CAST(MEDIAN(p.budget_mid) FILTER (WHERE {FixedBudgetFilter}) AS DOUBLE) AS median_budget,
                   CAST(MEDIAN(p.proposal_count) AS DOUBLE) AS median_proposals
            FROM projection_projects p JOIN projection_project_skills sk ON sk.project_key = p.project_key
            WHERE {predicate}
            GROUP BY p.source_id, sk.skill_name, currency
            HAVING COUNT(DISTINCT p.project_key) >= $minimum
            ORDER BY projects DESC, median_budget DESC LIMIT 100;
            """, [.. scope.Parameters(), new(Text("$minimum"), AnalyticsLimits.MinimumProjectSample)]).ConfigureAwait(false);
        var suppressed = await QueryAsync($"""
            WITH grouped AS (
                SELECT p.source_id, sk.skill_name, COUNT(DISTINCT p.project_key) AS projects
                FROM projection_projects p JOIN projection_project_skills sk ON sk.project_key = p.project_key
                WHERE {predicate} GROUP BY p.source_id, sk.skill_name
            ) SELECT CAST(COUNT(*) AS BIGINT) AS groups FROM grouped WHERE projects < $minimum;
            """, [.. scope.Parameters(), new(Text("$minimum"), AnalyticsLimits.MinimumProjectSample)]).ConfigureAwait(false);

        cards.Add(Card("eligible_skills", "Displayed eligible skill groups", rows.Count.ToString(CultureInfo.InvariantCulture),
            Definition: $"Up to 100 source/skill groups with at least {AnalyticsLimits.MinimumProjectSample} distinct matching projects."));
        cards.Add(Card("suppressed_skills", "Suppressed small groups", (suppressed.FirstOrDefault()?.Long(K("groups")).Value ?? 0).ToString(CultureInfo.InvariantCulture),
            Status: MetricStatus.Warning, Definition: "Groups below the minimum sample are counted but their metrics are not displayed."));
        categories.AddRange(rows.Take(20).Select(row => Cat($"{row.Text(K("source_id"))} · {row.Text(K("skill_name"))}", row.Decimal(K("projects")))));

        // 1. Opportunity Matrix Bubble series (1 series carrying X=bids/100, Y=median_budget, Z=projects, Group=Ocean)
        var matrixRows = rows.Where(r => r.NullableDecimal(K("median_budget")) is { } mb && mb.Value > 0m).ToArray();
        var midBudgetThreshold = matrixRows.Length > 0
            ? matrixRows.Select(r => r.Decimal(K("median_budget")).Value).OrderBy(v => v).ElementAt(matrixRows.Length / 2)
            : 300m;
        var bubblePoints = matrixRows.Select(row =>
        {
            var budget = row.Decimal(K("median_budget")).Value;
            var proposals = row.NullableDecimal(K("median_proposals"))?.Value ?? 0m;
            var competition = budget > 0 ? Math.Round(proposals * 100m / budget, 2) : 0m;
            var volume = row.Decimal(K("projects")).Value;
            var ocean = competition <= 6m && budget >= midBudgetThreshold
                ? "Blue Ocean"
                : competition >= 12m ? "Red Ocean" : "Balanced";
            return Point(
                row.Text(K("skill_name")).Value,
                Math.Round(budget, 2),
                X: competition,
                Z: volume,
                Group: ocean);
        }).ToArray();
        series.Add(Series("Skill opportunity matrix", bubblePoints));

        // 2. Co-occurrence Price Bridge (2 series: Standalone median & Bundled median)
        var pairRows = await QueryAsync($"""
            WITH skill_medians AS (
                SELECT p.source_id,
                       COALESCE(NULLIF(p.budget_currency_iso, ''), 'unknown') AS currency,
                       sk.skill_name,
                       CAST(MEDIAN(p.budget_mid) AS DOUBLE) AS standalone_med
                FROM projection_projects p
                JOIN projection_project_skills sk ON sk.project_key = p.project_key
                WHERE {predicate} AND {FixedBudgetFilter}
                GROUP BY p.source_id, currency, sk.skill_name
            ),
            pairs AS (
                SELECT p.source_id,
                       COALESCE(NULLIF(p.budget_currency_iso, ''), 'unknown') AS currency,
                       a.skill_name AS skill_a, b.skill_name AS skill_b,
                       CAST(COUNT(DISTINCT p.project_key) AS BIGINT) AS pair_count,
                       CAST(MEDIAN(p.budget_mid) AS DOUBLE) AS bundle_med
                FROM projection_projects p
                JOIN projection_project_skills a ON a.project_key = p.project_key
                JOIN projection_project_skills b ON b.project_key = p.project_key AND a.skill_name < b.skill_name
                WHERE {predicate} AND {FixedBudgetFilter}
                GROUP BY p.source_id, currency, a.skill_name, b.skill_name
                HAVING COUNT(DISTINCT p.project_key) >= 2
            )
            SELECT pr.skill_a, pr.skill_b, pr.pair_count, pr.bundle_med,
                   LEAST(sa.standalone_med, sb.standalone_med) AS base_med,
                   GREATEST(sa.standalone_med, sb.standalone_med) AS max_single_med
            FROM pairs pr
            JOIN skill_medians sa ON sa.source_id = pr.source_id AND sa.currency = pr.currency AND sa.skill_name = pr.skill_a
            JOIN skill_medians sb ON sb.source_id = pr.source_id AND sb.currency = pr.currency AND sb.skill_name = pr.skill_b
            ORDER BY pr.pair_count DESC, (pr.bundle_med - sa.standalone_med) DESC
            LIMIT 8;
            """, scope.Parameters()).ConfigureAwait(false);

        var standalonePoints = new List<SeriesPoint>();
        var bundlePoints = new List<SeriesPoint>();
        foreach (var pr in pairRows)
        {
            var label = $"{pr.Text(K("skill_a"))} + {pr.Text(K("skill_b"))}";
            var baseMed = Math.Round(pr.Decimal(K("base_med")).Value, 0);
            var bundleMed = Math.Round(pr.Decimal(K("bundle_med")).Value, 0);
            standalonePoints.Add(Point(label, baseMed, Low: baseMed, High: bundleMed));
            bundlePoints.Add(Point(label, bundleMed, Low: baseMed, High: bundleMed));
        }

        series.Add(Series("Standalone skill median", standalonePoints));
        series.Add(Series("Bundled co-occurrence median", bundlePoints));

        if (rows.Count > 0)
        {
            var top = rows.OrderByDescending(row => row.Long(K("projects")).Value).First();
            insights.Add(Text($"{top.Text(K("skill_name"))} is the largest eligible {top.Text(K("source_id"))} skill group with {top.Long(K("projects"))} projects."));
        }

        var table = Table(
            [Col("source", "Source"), Col("skill", "Skill"), Col("projects", "Projects", "numeric"),
                Col("median_budget", "Median budget (source currency)", "numeric"), Col("median_proposals", "Median proposals", "numeric")],
            rows.Select(row => Row(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["source"] = row.Text(K("source_id")).Value,
                ["skill"] = row.Text(K("skill_name")).Value,
                ["projects"] = row.Long(K("projects")).ToString(),
                ["median_budget"] = row.Long(K("budget_known")).Value >= AnalyticsLimits.MinimumProjectSample
                    ? row.NullableDecimal(K("median_budget"))?.Value.ToString(CultureInfo.InvariantCulture)
                    : Placeholder.Unknown,
                ["median_proposals"] = FormatThreshold(row.NullableDouble(K("median_proposals"))?.Value, row.Long(K("proposals_known")).Value),
                ["sort:projects"] = SortValue(row.Long(K("projects")).Value),
                ["sort:median_budget"] = row.Long(K("budget_known")).Value >= AnalyticsLimits.MinimumProjectSample ? SortValue(row.NullableDecimal(K("median_budget"))?.Value) : null,
                ["sort:median_proposals"] = row.Long(K("proposals_known")).Value >= AnalyticsLimits.MinimumProjectSample ? SortValue(row.NullableDouble(K("median_proposals"))?.Value) : null,
            })).ToArray(), rows.Count, Math.Min(100, AnalyticsLimits.MaxDashboardRows));
        return (table, $"Distinct-project skill aggregates with a hard {AnalyticsLimits.MinimumProjectSample}-project minimum plus co-occurrence bundle lifts.", rows.Count > 0 && pairRows.Count == 0);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadClientsAsync(
        AnalyticsScope scope,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<NonEmptyString> insights)
    {
        var predicate = scope.ProjectPredicate(PS("p"));
        var rows = await QueryAsync($"""
            SELECT p.source_id, p.owner_key,
                   COALESCE(NULLIF(p.budget_currency_iso, ''), 'unknown') AS currency,
                   CAST(COUNT(DISTINCT p.project_key) AS BIGINT) AS projects,
                   CAST(MEDIAN(p.budget_mid) FILTER (WHERE {FixedBudgetFilter}) AS DOUBLE) AS median_budget,
                   CAST(MAX(o.hiring_rate_percent) AS DOUBLE) AS hiring_rate,
                   CAST(MAX(o.completed_projects_count) AS BIGINT) AS completed_projects
            FROM projection_projects p
            LEFT JOIN projection_owners o ON o.source_id = p.source_id AND o.owner_key = p.owner_key
            WHERE {predicate} AND p.owner_key IS NOT NULL
            GROUP BY p.source_id, p.owner_key, currency
            HAVING COUNT(DISTINCT p.project_key) >= $minimum
            ORDER BY projects DESC LIMIT 100;
            """, [.. scope.Parameters(), new(Text("$minimum"), AnalyticsLimits.MinimumProjectSample)]).ConfigureAwait(false);
        var totalOwners = await QueryAsync($"""
            SELECT CAST(COUNT(DISTINCT p.owner_key) AS BIGINT) AS owners
            FROM projection_projects p WHERE {predicate} AND p.owner_key IS NOT NULL;
            """, scope.Parameters()).ConfigureAwait(false);

        var segmentRows = await QueryAsync($"""
            WITH owner_stats AS (
                SELECT p.owner_key,
                       COUNT(DISTINCT p.project_key) AS project_count,
                       COALESCE(SUM(p.budget_mid) FILTER (WHERE {FixedBudgetFilter} AND lower(COALESCE(p.project_status, '')) IN ('in_progress', 'completed', 'awarded')), COALESCE(SUM(p.budget_mid) FILTER (WHERE {FixedBudgetFilter}), 0)) AS gmv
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

        var totalAccounts = segmentRows.Sum(r => r.Decimal(K("accounts")).Value);
        var totalGmv = segmentRows.Sum(r => r.Decimal(K("segment_gmv")).Value);
        string[] segOrder = ["One-off (1)", "Repeat (2–4)", "Regular (5–9)", "Whale (10+)"];
        var accountShares = segOrder.Select(seg =>
        {
            var match = segmentRows.FirstOrDefault(r => string.Equals(r.Text(K("segment")).Value, seg, StringComparison.Ordinal));
            var val = totalAccounts > 0 && match is not null ? Math.Round(match.Decimal(K("accounts")).Value * 100m / totalAccounts, 1) : 0m;
            return Point(seg, val);
        }).ToArray();
        var gmvShares = segOrder.Select(seg =>
        {
            var match = segmentRows.FirstOrDefault(r => string.Equals(r.Text(K("segment")).Value, seg, StringComparison.Ordinal));
            var val = totalGmv > 0 && match is not null ? Math.Round(match.Decimal(K("segment_gmv")).Value * 100m / totalGmv, 1) : 0m;
            return Point(seg, val);
        }).ToArray();

        series.Add(Series("Account share (%)", accountShares));
        series.Add(Series("Awarded GMV share (%)", gmvShares));

        cards.Add(Card("profiled_owners", "Pseudonymous owners", (totalOwners.FirstOrDefault()?.Long(K("owners")).Value ?? 0).ToString(CultureInfo.InvariantCulture),
            Definition: "Distinct source-scoped owner keys; a missing owner is not synthesized."));
        cards.Add(Card("eligible_owners", "Displayed eligible owner cohorts", rows.Count.ToString(CultureInfo.InvariantCulture),
            Definition: $"Up to 100 owner groups with at least {AnalyticsLimits.MinimumProjectSample} distinct matching projects."));
        if (rows.Count > 0)
        {
            var top = rows.OrderByDescending(row => row.Long(K("projects")).Value).First();
            insights.Add(Text($"The largest eligible owner cohort has {top.Long(K("projects"))} matching projects; identity remains pseudonymous."));
        }

        var table = Table(
            [Col("owner_key", "Owner key"), Col("source", "Source"), Col("projects", "Projects", "numeric"),
                Col("median_budget", "Median budget (source currency)", "numeric"), Col("hiring_rate", "Hiring rate %", "numeric"),
                Col("completed_projects", "Completed projects", "numeric")],
            rows.Select(row => Row(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["owner_key"] = row.Text(K("owner_key")).Value,
                ["source"] = row.Text(K("source_id")).Value,
                ["projects"] = row.Long(K("projects")).ToString(),
                ["median_budget"] = row.NullableDecimal(K("median_budget"))?.Value.ToString(CultureInfo.InvariantCulture),
                ["hiring_rate"] = FormatThreshold(row.NullableDouble(K("hiring_rate"))?.Value, row.Long(K("projects")).Value, "%"),
                ["completed_projects"] = row.NullableDecimal(K("completed_projects"))?.Value.ToString("0", CultureInfo.InvariantCulture),
                ["sort:projects"] = SortValue(row.Long(K("projects")).Value),
                ["sort:median_budget"] = SortValue(row.NullableDecimal(K("median_budget"))?.Value),
                ["sort:hiring_rate"] = row.Long(K("projects")).Value >= AnalyticsLimits.MinimumProjectSample ? SortValue(row.NullableDouble(K("hiring_rate"))?.Value) : null,
                ["sort:completed_projects"] = SortValue(row.NullableDecimal(K("completed_projects"))?.Value),
            })).ToArray(), rows.Count, Math.Min(100, AnalyticsLimits.MaxDashboardRows));
        return (table, $"Aggregate owner cohorts only, minimum {AnalyticsLimits.MinimumProjectSample} projects. Owner names and profile URLs are excluded.", false);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial, bool IsUnavailable)> ReadFreelancersAsync(
        AnalyticsScope scope,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<NonEmptyString> insights)
    {
        var predicate = scope.ProjectPredicate(PS("p"));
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
        var totalBids = summary?.Long(K("bids")).Value ?? 0;
        if (totalBids == 0)
        {
            var emptyTable = Table([Col("availability", "Availability")], [], 0);
            cards.Add(UnavailableCard("bidder_sample", "Observed bidders", AnalyticsLimits.MinimumBidSample));
            return (emptyTable, "Freelancer and bidder metrics populate once bid observations are captured for projects in scope.", false, true);
        }

        var uniqueBidders = summary!.Long(K("bidders"));
        var belowFloor = totalBids < AnalyticsLimits.MinimumBidSample;
        cards.Add(Card("observed_bids", "Observed bids", totalBids.ToString(CultureInfo.InvariantCulture),
            Status: belowFloor ? MetricStatus.Insufficient : MetricStatus.Positive,
            Definition: $"Total bid observations recorded across projects in scope (recommended sample >= {AnalyticsLimits.MinimumBidSample})."));
        cards.Add(Card("unique_bidders", "Unique performers", uniqueBidders.Value.ToString(CultureInfo.InvariantCulture),
            Definition: "Distinct pseudonymous performer keys observed across matching bids."));
        cards.Add(Card("median_bid_amount", "Median bid amount",
            summary.NullableDouble(K("median_bid"))?.Value.ToString("#,##0.##", CultureInfo.InvariantCulture) ?? Placeholder.Unknown,
            Definition: "Median quoted bid amount across observed offers in scope."));
        cards.Add(Card("five_star_share", "5.0★ bidder share",
            summary.NullableDouble(K("five_star_pct")) is { } fs ? $"{fs.Value:0.0}%" : Placeholder.Unknown,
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
            var r = mixRows.FirstOrDefault(row => string.Equals(row.Text(K("band")).Value, profile.BandKey.ToString(), StringComparison.Ordinal));
            var tot = r?.Decimal(K("total")).Value ?? 0m;
            string label = BudgetBandProfile.ResolveLabel(profile.BandKey, LanguageTag.English).Value;
            return Point(label, tot > 0 ? Math.Round(r!.Decimal(K(col)).Value * 100m / tot, 1) : 0m);
        }).ToArray();

        series.Add(Series("5.0★ rating (%)", MixSeries("star_5")));
        series.Add(Series("4.5–4.9★ rating (%)", MixSeries("star_45")));
        series.Add(Series("<4.5★ rating (%)", MixSeries("star_low")));
        series.Add(Series("Unrated rating (%)", MixSeries("unrated")));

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

        series.Add(Series("Median arrival (min)", cadenceRows.Select(r => Point($"Bid #{r.Int(K("bid_rank"))}", Math.Round(r.Decimal(K("med_min")).Value, 1))).ToArray()));
        series.Add(Series("P25 arrival (min)", cadenceRows.Select(r => Point($"Bid #{r.Int(K("bid_rank"))}", Math.Round(r.Decimal(K("p25_min")).Value, 1))).ToArray()));
        series.Add(Series("P75 arrival (min)", cadenceRows.Select(r => Point($"Bid #{r.Int(K("bid_rank"))}", Math.Round(r.Decimal(K("p75_min")).Value, 1))).ToArray()));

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

        insights.Add(Text($"{totalBids} observed bids across {uniqueBidders} pseudonymous performers in scope."));

        var table = Table(
            [
                Col("performer_key", "Performer key"), Col("source", "Source"),
                Col("bids", "Observed bids", "numeric"), Col("median_bid", "Median bid", "numeric"),
                Col("median_days", "Median days", "numeric"), Col("rating", "Rating", "numeric"),
                Col("completed_projects", "Completed", "numeric"),
            ],
            tableRows.Select(r => Row(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["performer_key"] = r.Text(K("performer_key")).Value,
                ["source"] = r.Text(K("source_id")).Value,
                ["bids"] = r.Long(K("bids")).ToString(),
                ["median_bid"] = r.NullableDouble(K("median_bid"))?.Value.ToString("#,##0.##", CultureInfo.InvariantCulture) ?? Placeholder.Unknown,
                ["median_days"] = r.NullableDouble(K("median_days"))?.Value.ToString("0.#", CultureInfo.InvariantCulture) ?? Placeholder.Unknown,
                ["rating"] = r.NullableDouble(K("rating"))?.Value.ToString("0.0", CultureInfo.InvariantCulture) ?? Placeholder.Unknown,
                ["completed_projects"] = r.NullableDecimal(K("completed_projects"))?.Value.ToString("0", CultureInfo.InvariantCulture) ?? Placeholder.Unknown,
                ["sort:bids"] = SortValue(r.Long(K("bids")).Value),
                ["sort:median_bid"] = SortValue(r.NullableDouble(K("median_bid"))?.Value),
                ["sort:median_days"] = SortValue(r.NullableDouble(K("median_days"))?.Value),
                ["sort:rating"] = SortValue(r.NullableDouble(K("rating"))?.Value),
                ["sort:completed_projects"] = SortValue(r.NullableDecimal(K("completed_projects"))?.Value),
            })).ToArray(), tableRows.Count, 100);

        return (table, "Aggregate pseudonymous bidder rating mix, arrival cadence, and offer medians.", belowFloor, false);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadTimingAsync(
        AnalyticsScope scope,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<NonEmptyString> insights)
    {
        var predicate = scope.ProjectPredicate(PS("p"));
        var rows = await QueryAsync($"""
            SELECT p.source_id,
                   CAST(date_part('dow', p.discovered_at) AS INTEGER) AS weekday,
                   CAST(date_part('hour', p.discovered_at) AS INTEGER) AS hour,
                   CAST(COUNT(*) AS BIGINT) AS projects
            FROM projection_projects p WHERE {predicate}
            GROUP BY p.source_id, weekday, hour ORDER BY projects DESC LIMIT 512;
            """, scope.Parameters()).ConfigureAwait(false);
        var peak = rows.OrderByDescending(row => row.Long(K("projects")).Value).FirstOrDefault();
        cards.Add(Card("active_cells", "Displayed active UTC hour cells", rows.Count.ToString(CultureInfo.InvariantCulture),
            Definition: "Up to 512 source/day/hour cells with at least one matching first observation, highest volume first."));
        cards.Add(Card("peak_hour", "Peak observed hour",
            peak is null ? Placeholder.Unknown : $"{peak.Int(K("hour")).Value:00}:00 UTC · {peak.Long(K("projects"))} projects",
            Status: peak is null ? MetricStatus.Neutral : MetricStatus.Positive,
            Definition: "Highest observed first-observation count in one UTC day/hour cell; descriptive, no significance claim."));

        // 1. Weekly Activity Heatmap (7 series: Sun..Sat x 24h)
        var hourMap = rows
            .GroupBy(r => (r.Int(K("weekday")).Value, r.Int(K("hour")).Value))
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Decimal(K("projects")).Value));
        for (var dow = 0; dow < 7; dow++)
        {
            var points = Enumerable.Range(0, 24).Select(hour =>
            {
                var label = $"{hour:00}:00";
                var val = hourMap.TryGetValue((dow, hour), out var c) ? c : 0m;
                return Point(label, val);
            }).ToArray();
            series.Add(Series($"{WeekdayLabel(dow)} heatmap", points));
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
                       CASE WHEN {FixedBudgetFilter} THEN p.budget_mid ELSE NULL END AS budget_mid
                FROM projection_projects p WHERE {predicate}
            )
            SELECT bucket_idx,
                   CAST(COUNT(*) AS BIGINT) AS postings,
                   CAST(MEDIAN(budget_mid) AS DOUBLE) AS med_budget
            FROM dom GROUP BY bucket_idx ORDER BY bucket_idx;
            """, scope.Parameters()).ConfigureAwait(false);

        (int Idx, string Label)[] domBuckets = [(0, "1–5"), (1, "6–10"), (2, "11–15"), (3, "16–20"), (4, "21–25"), (5, "26–31")];
        series.Add(Series("Payday postings", domBuckets.Select(b =>
            Point(b.Label, paydayRows.FirstOrDefault(r => r.Int(K("bucket_idx")).Value == b.Idx)?.Decimal(K("postings")).Value ?? 0m)).ToArray()));
        series.Add(Series("Payday median budget", domBuckets.Select(b =>
            Point(b.Label, paydayRows.FirstOrDefault(r => r.Int(K("bucket_idx")).Value == b.Idx)?.NullableDecimal(K("med_budget")) is { } med ? Math.Round(med.Value, 0) : null)).ToArray()));

        if (peak is not null)
        {
            insights.Add(Text($"{peak.Text(K("source_id"))} peaks at {peak.Int(K("hour")).Value:00}:00 UTC in the selected first-observation window."));
        }

        var table = Table(
            [Col("source", "Source"), Col("weekday", "Weekday (UTC)"),
                Col("hour", "Hour (UTC)", "numeric"), Col("projects", "Projects", "numeric")],
            rows.Select(row => Row(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["source"] = row.Text(K("source_id")).Value,
                ["weekday"] = WeekdayLabel(row.Int(K("weekday")).Value),
                ["hour"] = $"{row.Int(K("hour")):00}:00",
                ["projects"] = row.Long(K("projects")).ToString(),
                ["sort:hour"] = SortValue(row.Int(K("hour")).Value),
                ["sort:projects"] = SortValue(row.Long(K("projects")).Value),
            })).ToArray(), rows.Count, Math.Min(512, AnalyticsLimits.MaxDashboardRows));
        return (table, "UTC first-observation heatmap and monthly payday posting/budget cycle.", false);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadContentAsync(
        AnalyticsScope scope,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<CategoryValue> categories,
        List<NonEmptyString> insights)
    {
        var predicate = scope.ProjectPredicate(PS("p"));
        var stats = await QueryAsync($"""
            SELECT CAST(COUNT(*) FILTER (WHERE p.description_word_count IS NOT NULL) AS BIGINT) AS described,
                   CAST(MEDIAN(p.description_word_count) AS DOUBLE) AS median_words,
                   CAST(COUNT(*) FILTER (WHERE EXISTS (
                       SELECT 1 FROM projection_assets a WHERE a.project_key = p.project_key
                   )) AS BIGINT) AS with_assets
            FROM projection_projects p WHERE {predicate};
            """, scope.Parameters()).ConfigureAwait(false);
        var stat = stats.FirstOrDefault();
        var described = stat?.Long(K("described")).Value ?? 0;
        cards.Add(Card("median_words", "Median brief words", FormatThreshold(stat?.NullableDouble(K("median_words"))?.Value, described, " words"),
            Status: SampleStatus(described), Definition: $"Median whitespace-delimited description words; minimum {AnalyticsLimits.MinimumProjectSample} non-empty briefs."));
        cards.Add(Card("with_assets", "Projects with attachments", (stat?.Long(K("with_assets")).Value ?? 0).ToString(CultureInfo.InvariantCulture),
            Definition: "Projects having at least one projected attachment metadata row."));

        // 1. Attachment Conversion (2 series: fill rate % & median budget by attachment class)
        var attachRows = await QueryAsync($"""
            WITH project_attach AS (
                SELECT p.project_key,
                       CASE WHEN {FixedBudgetFilter} THEN p.budget_mid ELSE NULL END AS budget_mid,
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
                   CAST(MEDIAN(budget_mid) AS DOUBLE) AS med_budget
            FROM project_attach
            GROUP BY attach_class;
            """, scope.Parameters()).ConfigureAwait(false);

        string[] attachClasses = ["No attachments", "PDF / Docs", "Images / Design", "Archives / Code"];
        series.Add(Series("Attachment fill rate (%)", attachClasses.Select(cls =>
            Point(cls, Math.Round(attachRows.FirstOrDefault(r => string.Equals(r.Text(K("attach_class")).Value, cls, StringComparison.Ordinal))?.Decimal(K("fill_pct")).Value ?? 0m, 1))).ToArray()));
        series.Add(Series("Attachment median budget", attachClasses.Select(cls =>
            Point(cls, attachRows.FirstOrDefault(r => string.Equals(r.Text(K("attach_class")).Value, cls, StringComparison.Ordinal))?.NullableDecimal(K("med_budget")) is { } med ? Math.Round(med.Value, 0) : null)).ToArray()));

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
        series.Add(Series("Brief length projects", bucketOrder.Select(b =>
            Point(BriefBucketLabel(PS(b)), buckets.Where(r => string.Equals(r.Text(K("bucket")).Value, b, StringComparison.Ordinal)).Sum(r => r.Decimal(K("projects")).Value))).ToArray()));
        series.Add(Series("Brief length with attachments", bucketOrder.Select(b =>
            Point(BriefBucketLabel(PS(b)), buckets.Where(r => string.Equals(r.Text(K("bucket")).Value, b, StringComparison.Ordinal)).Sum(r => r.Decimal(K("with_assets")).Value))).ToArray()));

        var extensions = await QueryAsync($"""
            SELECT p.source_id, COALESCE(NULLIF(a.extension, ''), 'unknown') AS extension,
                   CAST(COUNT(DISTINCT p.project_key) AS BIGINT) AS projects
            FROM projection_projects p JOIN projection_assets a ON a.project_key = p.project_key
            WHERE {predicate} GROUP BY p.source_id, extension ORDER BY projects DESC LIMIT 20;
            """, scope.Parameters()).ConfigureAwait(false);
        categories.AddRange(buckets.Select(row => Cat($"{row.Text(K("source_id"))} · {BriefBucketLabel(row.Text(K("bucket")))}", row.Decimal(K("projects")))));
        categories.AddRange(extensions.Take(10).Select(row => Cat($"{row.Text(K("source_id"))} · attachment {row.Text(K("extension"))}", row.Decimal(K("projects")))));
        var table = Table(
            [Col("source", "Source"), Col("brief_bucket", "Brief bucket"),
                Col("projects", "Projects", "numeric"), Col("attachment_projects", "Projects with attachments", "numeric")],
            buckets.Select(row => Row(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["source"] = row.Text(K("source_id")).Value,
                ["brief_bucket"] = BriefBucketLabel(row.Text(K("bucket"))),
                ["projects"] = row.Long(K("projects")).ToString(),
                ["attachment_projects"] = row.Long(K("with_assets")).ToString(),
                ["sort:projects"] = SortValue(row.Long(K("projects")).Value),
                ["sort:attachment_projects"] = SortValue(row.Long(K("with_assets")).Value),
            })).ToArray(), buckets.Count, AnalyticsLimits.MaxDashboardRows);
        if (described > 0)
        {
            insights.Add(Text($"{described} matching projects have a countable brief; {stat?.Long(K("with_assets")).Value ?? 0} have attachment metadata."));
        }

        return (table, "Brief-length and attachment coverage across observed projects.", false);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadScoringAsync(
        AnalyticsScope scope,
        int sampleCount,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<NonEmptyString> insights)
    {
        var predicate = scope.ProjectPredicate(PS("p"));
        var scoreExpression = """
            (CASE WHEN p.description_word_count >= 100 THEN 20 ELSE 0 END) +
            (CASE WHEN p.budget_shape IN ('exact', 'range', 'hourly_range') AND p.budget_mid IS NOT NULL THEN 20 ELSE 0 END) +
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
        cards.Add(Card("scored_projects", "Projects scored", (stat?.Long(K("scored")).Value ?? 0).ToString(CultureInfo.InvariantCulture),
            Definition: "Every matching project receives a deterministic evidence-completeness score from available facts."));
        cards.Add(Card("median_score", "Median evidence score", FormatThreshold(stat?.NullableDouble(K("median_score"))?.Value, sampleCount, "/100"),
            Status: SampleStatus(sampleCount), Definition: $"Median evidence-completeness score; minimum {AnalyticsLimits.MinimumProjectSample} projects."));
        cards.Add(Card("high_evidence", "High evidence (≥70)", (stat?.Long(K("high_evidence")).Value ?? 0).ToString(CultureInfo.InvariantCulture),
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
            Point(bin.Label, rows.Count(r => r.Decimal(K("score")).Value >= bin.Min && r.Decimal(K("score")).Value <= bin.Max))).ToArray();
        var observedCalibPoints = bins.Select(bin =>
        {
            var inBin = rows.Where(r => r.Decimal(K("score")).Value >= bin.Min && r.Decimal(K("score")).Value <= bin.Max).ToArray();
            var pct = inBin.Length > 0
                ? Math.Round(inBin.Count(r => TextNormalization.CanonicalKey(PlainString.From(r.NullableText(K("project_status"))?.Value)).Value is "in_progress" or "completed" or "awarded") * 100m / inBin.Length, 1)
                : 0m;
            return Point(bin.Label, pct);
        }).ToArray();
        var refCalibPoints = bins.Select(bin => Point(bin.Label, bin.RefMid)).ToArray();

        series.Add(Series("Seriousness & evidence distribution", histPoints));
        series.Add(Series("Observed fill calibration (%)", observedCalibPoints));
        series.Add(Series("Reference calibration (%)", refCalibPoints));

        if (rows.Count > 0)
        {
            insights.Add(Text($"The highest evidence-completeness score in this result window is {rows[0].Decimal(K("score")).Value:0}/100."));
        }

        var table = Table(
            [Col("project_key", "Project key"), Col("source", "Source"), Col("title", "Title"),
                Col("observed_at", "First observed (UTC)"), Col("budget_mid", "Budget midpoint (source currency)", "numeric"),
                Col("proposals", "Proposals", "numeric"), Col("evidence_score", "Evidence score", "numeric")],
            rows.Select(row => Row(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["project_key"] = row.Text(K("project_key")).Value,
                ["source"] = row.Text(K("source_id")).Value,
                ["title"] = row.Text(K("title")).Value,
                ["observed_at"] = row.NullableUtcDateTime(K("discovered_at")) is { } discovered ? CanonicalTimestamp.FormatUtc(discovered.Primitive) : null,
                ["budget_mid"] = row.NullableDecimal(K("budget_mid"))?.Value.ToString(CultureInfo.InvariantCulture),
                ["proposals"] = row.Long(K("proposal_count")).ToString(),
                ["evidence_score"] = row.Decimal(K("score")).Value.ToString("0", CultureInfo.InvariantCulture),
                ["sort:budget_mid"] = SortValue(row.NullableDecimal(K("budget_mid"))?.Value),
                ["sort:proposals"] = SortValue(row.Long(K("proposal_count")).Value),
                ["sort:evidence_score"] = SortValue(row.Decimal(K("score")).Value),
            })).ToArray(), rows.Count, Math.Min(100, AnalyticsLimits.MaxDashboardRows));
        return (table, "Evidence-completeness queue and observed score calibration against award outcomes.", false);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadTelemetryAsync(
        AnalyticsScope scope,
        ProjectionStatus status,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<NonEmptyString> insights)
    {
        var backlogPredicate = scope.BacklogPredicate(PS("b"));
        var rows = await QueryAsync($"""
            SELECT b.source_id, COALESCE(NULLIF(b.status, ''), 'unknown') AS status,
                   CAST(COUNT(*) AS BIGINT) AS items
            FROM projection_backlog b WHERE {backlogPredicate}
            GROUP BY b.source_id, status ORDER BY items DESC;
            """, scope.Parameters()).ConfigureAwait(false);
        var pending = rows.Where(row => row.Text(K("status")).Value is "pending" or "retryable").Sum(row => row.Long(K("items")).Value);
        var failed = rows.Where(row => row.Text(K("status")).Value.Equals("failed", StringComparison.OrdinalIgnoreCase)).Sum(row => row.Long(K("items")).Value);

        var telFilter = scope.SourcePredicate(PS("t")) is { } telSource ? $"WHERE {telSource}" : string.Empty;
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

        var orderedTel = telRows.OrderBy(r => r.Text(K("bucket")).Value, StringComparer.Ordinal).ToArray();
        if (orderedTel.Length > 0)
        {
            series.Add(Series("Title fallback (%)", orderedTel.Select(r => Point(FormatHourBucket(r.Text(K("bucket"))), Math.Round(r.Decimal(K("title_fb")).Value, 1))).ToArray()));
            series.Add(Series("Budget fallback (%)", orderedTel.Select(r => Point(FormatHourBucket(r.Text(K("bucket"))), Math.Round(r.Decimal(K("budget_fb")).Value, 1))).ToArray()));
            series.Add(Series("Skills fallback (%)", orderedTel.Select(r => Point(FormatHourBucket(r.Text(K("bucket"))), Math.Round(r.Decimal(K("skills_fb")).Value, 1))).ToArray()));
            series.Add(Series("Proposals fallback (%)", orderedTel.Select(r => Point(FormatHourBucket(r.Text(K("bucket"))), Math.Round(r.Decimal(K("proposals_fb")).Value, 1))).ToArray()));
        }
        else
        {
            // Fallback to persisted backlog distribution when no telemetry_events exist yet so chart keeps real backlog facts
            var totalItems = Math.Max(1m, rows.Sum(r => r.Decimal(K("items")).Value));
            var statusPoints = rows.Select(r => Point($"{r.Text(K("source_id"))} · {r.Text(K("status"))}", Math.Round(r.Decimal(K("items")).Value * 100m / totalItems, 1))).ToArray();
            series.Add(Series("Queue fallback share (%)", statusPoints));
        }

        cards.Add(Card("projected_projects", "Projected projects", status.ProjectedProjects.Value.ToString(CultureInfo.InvariantCulture),
            Definition: "Current composite project rows in the rebuildable DuckDB projection."));
        cards.Add(Card("pending_backlog", "Pending/retryable backlog", pending.ToString(CultureInfo.InvariantCulture),
            Status: pending > 0 ? MetricStatus.Warning : MetricStatus.Neutral, Definition: "Count of persisted pending or retryable backlog rows matching filters."));
        cards.Add(Card("failed_backlog", "Failed backlog", failed.ToString(CultureInfo.InvariantCulture),
            Status: failed > 0 ? MetricStatus.Warning : MetricStatus.Neutral, Definition: "Count of persisted failed backlog rows."));
        cards.Add(Card("projection_observations", "Projection observations", status.ProjectedObservations.Value.ToString(CultureInfo.InvariantCulture),
            Definition: "Live plus archived immutable snapshot observation rows."));

        var table = Table(
            [Col("source", "Source"), Col("status", "Backlog status"), Col("items", "Items", "numeric")],
            rows.Select(row => Row(new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["source"] = row.Text(K("source_id")).Value,
                ["status"] = row.Text(K("status")).Value,
                ["items"] = row.Long(K("items")).ToString(),
                ["sort:items"] = SortValue(row.Long(K("items")).Value),
            })).ToArray(), rows.Count, AnalyticsLimits.MaxDashboardRows);
        if (status.LastErrorCode is not null)
        {
            insights.Add(Text($"Projection warning code: {status.LastErrorCode}."));
        }

        return (table, "Persisted Admin work items, HTTP telemetry, and parser field fallback rates.", false);
    }

    private async Task<(DataTable Table, string Definition, bool IsPartial)> ReadSettingsAsync(
        ProjectionStatus status,
        AnalyticsResourceSnapshot resources,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<NonEmptyString> warnings)
    {
        cards.Add(Card("schema_version", "Projection schema", status.SchemaVersion.Value.ToString(CultureInfo.InvariantCulture),
            Definition: "DuckDB projection schema version; SQLite remains authoritative."));
        cards.Add(Card("archive_partitions", "Verified Parquet partitions", status.ArchivePartitions.Value.ToString(CultureInfo.InvariantCulture),
            Definition: "Manifested ZSTD Parquet partitions available to the observation view."));
        cards.Add(Card("memory_ratio", "Container memory usage", resources.MemoryUsageRatio.Value.ToString("P1", CultureInfo.InvariantCulture),
            Status: resources.HardMemoryPressure.Value ? MetricStatus.Warning : MetricStatus.Neutral,
            Definition: "Cgroup memory.current/memory.max when available; otherwise working-set fallback. Hard pressure begins at 88%."));
        cards.Add(Card("disk_free", "Disk free", resources.DiskFreeRatio.Value.ToString("P1", CultureInfo.InvariantCulture),
            Status: resources.CriticalDiskPressure.Value ? MetricStatus.Warning : MetricStatus.Neutral,
            Definition: "Available bytes divided by total bytes on the data-root volume. Critical pressure begins at 10% free."));

        var storageRows = await QueryAsync("""
            SELECT recorded_at, sqlite_mb, duckdb_mb, archive_mb
            FROM projection_storage_history
            ORDER BY recorded_at ASC
            LIMIT 60;
            """, []).ConfigureAwait(false);
        if (storageRows.Count > 0)
        {
            series.Add(Series("SQLite storage (MB)", storageRows.Select(r => Point(FormatHourBucket(r.Text(K("recorded_at"))), Math.Round(r.Decimal(K("sqlite_mb")).Value, 2))).ToArray()));
            series.Add(Series("DuckDB storage (MB)", storageRows.Select(r => Point(FormatHourBucket(r.Text(K("recorded_at"))), Math.Round(r.Decimal(K("duckdb_mb")).Value, 2))).ToArray()));
            series.Add(Series("Archive storage (MB)", storageRows.Select(r => Point(FormatHourBucket(r.Text(K("recorded_at"))), Math.Round(r.Decimal(K("archive_mb")).Value, 2))).ToArray()));
        }

        if (resources.HardMemoryPressure.Value)
        {
            warnings.Add(Text("Hard memory pressure is active; optional exports are refused."));
        }

        if (resources.CriticalDiskPressure.Value)
        {
            warnings.Add(Text("Critical disk pressure is active; optional exports and maintenance writes are refused."));
        }

        var rows = new[]
        {
            Row(new Dictionary<string, string?>(StringComparer.Ordinal) { ["setting"] = "Analytics engine", ["value"] = "DuckDB rebuildable projection" }),
            Row(new Dictionary<string, string?>(StringComparer.Ordinal) { ["setting"] = "Authoritative store", ["value"] = "SQLite admin_live.db" }),
            Row(new Dictionary<string, string?>(StringComparer.Ordinal) { ["setting"] = "DuckDB memory limit", ["value"] = AnalyticsLimits.DuckDbMemoryLimit }),
            Row(new Dictionary<string, string?>(StringComparer.Ordinal) { ["setting"] = "DuckDB threads", ["value"] = AnalyticsLimits.DuckDbThreads.ToString(CultureInfo.InvariantCulture) }),
            Row(new Dictionary<string, string?>(StringComparer.Ordinal) { ["setting"] = "Projection batch rows", ["value"] = AnalyticsLimits.ProjectionBatchSize.ToString(CultureInfo.InvariantCulture) }),
            Row(new Dictionary<string, string?>(StringComparer.Ordinal) { ["setting"] = "Export row limit", ["value"] = AnalyticsLimits.MaxExportRows.ToString(CultureInfo.InvariantCulture) }),
            Row(new Dictionary<string, string?>(StringComparer.Ordinal) { ["setting"] = "Export byte limit", ["value"] = AnalyticsLimits.MaxExportBytes.ToString(CultureInfo.InvariantCulture) }),
            Row(new Dictionary<string, string?>(StringComparer.Ordinal) { ["setting"] = "Archive retention days", ["value"] = AnalyticsLimits.ArchiveRetentionDays.ToString(CultureInfo.InvariantCulture) }),
            Row(new Dictionary<string, string?>(StringComparer.Ordinal) { ["setting"] = "Last projection error", ["value"] = status.LastErrorCode?.ToString() ?? "none" }),
        };
        return (Table([Col("setting", "Setting"), Col("value", "Value")], rows, rows.Length),
            "Non-secret storage and resource configuration.", false);
    }

    private async Task<IReadOnlyList<AnalyticsRow>> QueryAsync(
        string sql,
        IReadOnlyList<AnalyticsParameter> parameters,
        int maximumRows = AnalyticsLimits.MaxDashboardRows,
        CancellationToken cancellationToken = default)
    {
        var result = await projection.QueryRowsAsync(NES(sql), parameters, PositiveInt.From(PlainInt.From(maximumRows)), cancellationToken, readLease).ConfigureAwait(false);
        return result.Match(value => value, error => throw new InvalidOperationException(error.Code.Value));
    }

    private static string FormatDateBucket(PlainString raw) =>
        CanonicalTimestamp.TryParseUtc(raw.Value, out DateTimeOffset dt)
            ? dt.ToString("MMM dd", CultureInfo.InvariantCulture)
            : raw.Value;

    private static string FormatHourBucket(PlainString raw) =>
        CanonicalTimestamp.TryParseUtc(raw.Value, out DateTimeOffset dt)
            ? dt.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)
            : raw.Value;

    private static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

    private static NonEmptyString? OptText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : NonEmptyString.From(PlainString.From(value));

    private static PlainString? Plain(string? value) =>
        value is null ? null : PlainString.From(value);

    private static MetricCard Card(
        string key,
        string label,
        string value,
        string? Delta = null,
        MetricStatus Status = MetricStatus.Neutral,
        string? Definition = null) =>
        new(Text(key), Text(label), Text(value), OptText(Delta), Status, OptText(Definition));

    private static TableColumn Col(string key, string label, string? format = null) =>
        new(Text(key), Text(label), OptText(format));

    private static DataTable Table(
        IReadOnlyList<TableColumn> columns,
        IReadOnlyList<TableRow> rows,
        int totalCount,
        int loadedCap = 0) =>
        new(columns, rows, NonNegativeInt.From(PlainInt.From(Math.Max(0, totalCount))), NonNegativeInt.From(PlainInt.From(Math.Max(0, loadedCap))));

    private static CategoryValue Cat(string label, PlainDecimal value) =>
        new(Text(label), value);

    private static SeriesDataset Series(string label, IReadOnlyList<SeriesPoint> points) =>
        new(Text(label), points);

    private static SeriesPoint Point(
        string label,
        decimal? value,
        decimal? Low = null,
        decimal? High = null,
        decimal? Min = null,
        decimal? Q1 = null,
        decimal? Q3 = null,
        decimal? Max = null,
        decimal? X = null,
        decimal? Z = null,
        string? Group = null) =>
        new(
            Text(label),
            value is { } v ? PlainDecimal.From(v) : null,
            Low is { } l ? PlainDecimal.From(l) : null,
            High is { } h ? PlainDecimal.From(h) : null,
            Min is { } mn ? PlainDecimal.From(mn) : null,
            Q1 is { } q1 ? PlainDecimal.From(q1) : null,
            Q3 is { } q3 ? PlainDecimal.From(q3) : null,
            Max is { } mx ? PlainDecimal.From(mx) : null,
            X is { } x ? PlainDecimal.From(x) : null,
            Z is { } z ? PlainDecimal.From(z) : null,
            OptText(Group));

    private static TableRow Row(IReadOnlyDictionary<string, string?> values) =>
        new(values.ToDictionary(kv => Text(kv.Key), kv => Plain(kv.Value)));

    private static MetricCard UnavailableCard(string key, string label, int minimumSample) =>
        Card(key, label, Placeholder.Unknown, Status: MetricStatus.Unavailable,
            Definition: $"Requires captured observations; minimum sample {minimumSample}.");

    private static MetricStatus SampleStatus(long sample) =>
        sample >= AnalyticsLimits.MinimumProjectSample ? MetricStatus.Neutral : MetricStatus.Insufficient;

    private static string? SortValue(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string? SortValue(decimal? value) => value?.ToString(CultureInfo.InvariantCulture);
    private static string? SortValue(double? value) => value?.ToString("R", CultureInfo.InvariantCulture);

    private static string FormatMoney(double? value, string currency, long sample)
    {
        if (value is null || sample < AnalyticsLimits.MinimumProjectSample)
        {
            return Placeholder.Unknown;
        }

        return $"{value.Value.ToString("#,##0.##", CultureInfo.InvariantCulture)} {currency}";
    }

    private static string FormatThreshold(double? value, long sample, string suffix = "")
    {
        if (value is null || sample < AnalyticsLimits.MinimumProjectSample)
        {
            return Placeholder.Unknown;
        }

        return $"{value.Value.ToString("#,##0.##", CultureInfo.InvariantCulture)}{suffix}";
    }

    private static string SourceLabel(SourceRegistry registry, PlainString source) =>
        SourceId.TryFrom(source, out var id) && registry.TryGet(id, out var descriptor).Value
            ? descriptor.DisplayNameLatin.Value
            : source.Value;

    private static string Currency(SourceRegistry registry, PlainString source) =>
        SourceId.TryFrom(source, out var id) && registry.TryGet(id, out var descriptor).Value
            ? descriptor.CurrencySuffix.Value
            : "source currency";

    private static string BandLabel(PlainString band) =>
        BudgetBandKey.TryFrom(band, out BudgetBandKey bandKey)
        && BudgetBandProfile.Profiles.Any(profile => profile.BandKey == bandKey)
            ? BudgetBandProfile.ResolveLabel(bandKey, LanguageTag.English).Value
            : "Unknown";

    private static string BriefBucketLabel(PlainString bucket) => bucket.Value switch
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

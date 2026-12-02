using System.Globalization;
using MostaqlK.Admin.Contracts;
using MostaqlK.Core;
using MostaqlK.Core.Sources;

namespace MostaqlK.Admin.Analytics;

public sealed record DashboardPageResult(
    DashboardPayload Payload,
    string Definition,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Insights);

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

            switch (scope.Page)
            {
                case "overview":
                    (table, definition) = await ReadOverviewAsync(scope, sampleCount, cards, series, categories, insights, registry, cancellationToken).ConfigureAwait(false);
                    warnings.Add("Fill rate, awards, and time-to-hire are unavailable: exact publication and award events are not stored.");
                    break;
                case "lifecycle":
                    (table, definition) = await ReadLifecycleAsync(scope, sampleCount, cards, series, insights, cancellationToken).ConfigureAwait(false);
                    warnings.Add("Lifecycle history contains immutable Admin snapshot observations; a stable current-row fallback is used only for legacy projects without snapshots.");
                    warnings.Add("Skill, asset, and owner filters use current projected relations, not point-in-time historical relations.");
                    warnings.Add("Time-to-hire, survival, ghost rate, and fill rate require exact publication/award/close facts and are not computed.");
                    break;
                case "economics":
                    (table, definition) = await ReadEconomicsAsync(scope, cards, series, categories, registry, cancellationToken).ConfigureAwait(false);
                    warnings.Add("GMV is estimated posted budget midpoint, never realized or completed revenue. Amounts remain separated by source currency.");
                    break;
                case "skills":
                    (table, definition) = await ReadSkillsAsync(scope, cards, categories, insights, cancellationToken).ConfigureAwait(false);
                    warnings.Add($"Skill groups below {AnalyticsLimits.MinimumProjectSample} distinct projects are suppressed.");
                    break;
                case "clients":
                    (table, definition) = await ReadClientsAsync(scope, cards, insights, cancellationToken).ConfigureAwait(false);
                    warnings.Add("Client views are aggregate and pseudonymous; names, profile URLs, and avatars are not projected or exported.");
                    warnings.Add($"Owner groups below {AnalyticsLimits.MinimumProjectSample} distinct projects are suppressed.");
                    break;
                case "freelancers":
                    table = new DataTable(
                        [new TableColumn("availability", "Availability")], [], 0);
                    definition = "Freelancer and bidder metrics require at least 30 observed bids. The Engine schema exposes neither bidders nor bid timestamps, amounts, ratings, or freelancer profiles.";
                    warnings.Add("Unavailable: no bidder/freelancer facts exist in the authoritative schema. No proxy metrics are fabricated.");
                    cards.Add(UnavailableCard("bidder_sample", "Observed bidders", AnalyticsLimits.MinimumBidSample));
                    break;
                case "timing":
                    (table, definition) = await ReadTimingAsync(scope, cards, series, insights, cancellationToken).ConfigureAwait(false);
                    warnings.Add("Heatmaps use UTC first-observation time (discovered_at), not exact source publication time.");
                    break;
                case "content":
                    (table, definition) = await ReadContentAsync(scope, cards, categories, insights, cancellationToken).ConfigureAwait(false);
                    warnings.Add("Brief word counts are computed from at most the first 100,000 description characters; longer briefs are left unknown.");
                    break;
                case "scoring":
                    (table, definition) = await ReadScoringAsync(scope, sampleCount, cards, insights, cancellationToken).ConfigureAwait(false);
                    warnings.Add("The displayed score is deterministic evidence completeness, not a fill-probability, sniper, or bidder-quality prediction.");
                    break;
                case "telemetry":
                    (table, definition) = await ReadTelemetryAsync(scope, projectionStatus, cards, series, insights, cancellationToken).ConfigureAwait(false);
                    warnings.Add("HTTP status, parser drift, worker concurrency, and RPM telemetry are not present in the current schema and are not inferred.");
                    break;
                case "settings":
                    (table, definition) = ReadSettings(projectionStatus, resources, cards, warnings);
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
                definition, warnings, insights));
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

    private async Task<(DataTable Table, string Definition)> ReadOverviewAsync(
        AnalyticsScope scope,
        int sampleCount,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<CategoryValue> categories,
        List<string> insights,
        SourceRegistry registry,
        CancellationToken cancellationToken)
    {
        var predicate = scope.ProjectPredicate("p");
        var rows = await QueryAsync($"""
            SELECT p.source_id,
                   CAST(COUNT(*) AS BIGINT) AS projects,
                   CAST(COUNT(*) FILTER (WHERE p.budget_mid IS NOT NULL) AS BIGINT) AS budget_known,
                   CAST(COUNT(*) FILTER (WHERE lower(p.enrichment_status) = 'enriched') AS BIGINT) AS enriched,
                   CAST(COUNT(*) FILTER (WHERE p.proposal_count IS NOT NULL) AS BIGINT) AS proposals_known,
                   CAST(MEDIAN(p.budget_mid) AS DOUBLE) AS median_budget,
                   CAST(MEDIAN(p.proposal_count) AS DOUBLE) AS median_proposals
            FROM projection_projects p
            WHERE {predicate}
            GROUP BY p.source_id ORDER BY p.source_id;
            """, scope.Parameters()).ConfigureAwait(false);

        cards.Add(new MetricCard("projects", "Projects in scope", sampleCount.ToString(CultureInfo.InvariantCulture),
            Definition: "Count of distinct composite source/site project rows matching all filters."));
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
            SELECT p.source_id, CAST(date_trunc('week', p.discovered_at) AS DATE) AS bucket,
                   CAST(COUNT(*) AS BIGINT) AS projects
            FROM projection_projects p WHERE {predicate}
            GROUP BY p.source_id, bucket ORDER BY bucket, p.source_id LIMIT 512;
            """, scope.Parameters()).ConfigureAwait(false);
        series.AddRange(BuildSeries(weekly, "bucket", "projects", "First-observed projects"));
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
        return (table, "Overview counts and per-source descriptive medians. Financial values are never summed across currencies; all date and cohort filters use first-observed project rows.");
    }

    private async Task<(DataTable Table, string Definition)> ReadLifecycleAsync(
        AnalyticsScope scope,
        int sampleCount,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<string> insights,
        CancellationToken cancellationToken)
    {
        var predicate = scope.ProjectPredicate("o");
        var observations = await QueryAsync($"""
            SELECT CAST(COUNT(*) AS BIGINT) AS observations,
                   CAST(COUNT(DISTINCT project_key) AS BIGINT) AS observed_projects,
                   CAST(MEDIAN(proposal_count) AS DOUBLE) AS median_proposals
            FROM analytics_observations o WHERE {predicate};
            """, scope.Parameters()).ConfigureAwait(false);
        var row = observations.FirstOrDefault();
        var observationCount = row?.Long("observations") ?? 0;
        var observedProjects = row?.Long("observed_projects") ?? 0;
        cards.Add(new MetricCard("observations", "Projection observations", observationCount.ToString(CultureInfo.InvariantCulture),
            Definition: "Distinct immutable snapshot events recorded by the authoritative Admin store. Stable event IDs make replay idempotent."));
        cards.Add(new MetricCard("observed_projects", "Projects with observations", observedProjects.ToString(CultureInfo.InvariantCulture),
            Definition: "Distinct composite project keys in the live-plus-verified-Parquet observation view."));
        cards.Add(new MetricCard("median_proposals", "Median observed proposals",
            FormatThreshold(row?.NullableDouble("median_proposals"), observedProjects),
            Status: MetricStatus(observedProjects),
            Definition: $"Median proposal_count across observations; minimum {AnalyticsLimits.MinimumProjectSample} distinct projects."));
        cards.Add(UnavailableCard("time_to_hire", "Median time-to-hire", AnalyticsLimits.MinimumProjectSample));

        var weekly = await QueryAsync($"""
            SELECT o.source_id, CAST(date_trunc('week', o.observed_at) AS DATE) AS bucket,
                   CAST(COUNT(*) AS BIGINT) AS observations
            FROM analytics_observations o WHERE {predicate}
            GROUP BY o.source_id, bucket ORDER BY bucket, o.source_id LIMIT 512;
            """, scope.Parameters()).ConfigureAwait(false);
        series.AddRange(BuildSeries(weekly, "bucket", "observations", "Immutable snapshot observations"));
        var latest = await QueryAsync($"""
            SELECT project_key, source_id, observed_at, project_status, proposal_count,
                   budget_mid, enrichment_status
            FROM (
                SELECT o.*, ROW_NUMBER() OVER (PARTITION BY o.project_key ORDER BY o.observed_at DESC) AS position
                FROM analytics_observations o WHERE {predicate}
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
                ["observed_at"] = row.NullableUtcDateTime("observed_at")?.ToString("O", CultureInfo.InvariantCulture),
                ["status"] = row.NullableText("project_status"),
                ["proposals"] = row.Long("proposal_count").ToString(CultureInfo.InvariantCulture),
                ["budget_mid"] = row.NullableDecimal("budget_mid")?.ToString(CultureInfo.InvariantCulture),
                ["enrichment"] = row.Text("enrichment_status"),
                ["sort:proposals"] = SortValue(row.Long("proposal_count")),
                ["sort:budget_mid"] = SortValue(row.NullableDecimal("budget_mid")),
            })).ToArray(), latest.Count, 100);
        return (table, "Up to 100 latest immutable snapshot observations per composite project key. observed_at preserves the authoritative observed_at_utc value and is never a claimed source event time.");
    }

    private async Task<(DataTable Table, string Definition)> ReadEconomicsAsync(
        AnalyticsScope scope,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<CategoryValue> categories,
        SourceRegistry registry,
        CancellationToken cancellationToken)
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

        var weekly = await QueryAsync($"""
            SELECT p.source_id, CAST(date_trunc('week', p.discovered_at) AS DATE) AS bucket,
                   CAST(MEDIAN(p.budget_mid) AS DOUBLE) AS median_budget
            FROM projection_projects p WHERE {predicate} AND p.budget_mid IS NOT NULL
            GROUP BY p.source_id, bucket ORDER BY bucket, p.source_id LIMIT 512;
            """, scope.Parameters()).ConfigureAwait(false);
        series.AddRange(BuildSeries(weekly, "bucket", "median_budget", "Median budget midpoint"));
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
        return (table, "Per-source budget midpoint economics. Bands are source-currency units (<100, 100–499, 500–999, 1000+), not USD tiers and not FX-converted.");
    }

    private async Task<(DataTable Table, string Definition)> ReadSkillsAsync(
        AnalyticsScope scope,
        List<MetricCard> cards,
        List<CategoryValue> categories,
        List<string> insights,
        CancellationToken cancellationToken)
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
        return (table, $"Distinct-project skill aggregates with a hard {AnalyticsLimits.MinimumProjectSample}-project minimum. Budget medians additionally require {AnalyticsLimits.MinimumProjectSample} parseable budgets, use each row's source currency, and are not cross-source ranked.");
    }

    private async Task<(DataTable Table, string Definition)> ReadClientsAsync(
        AnalyticsScope scope,
        List<MetricCard> cards,
        List<string> insights,
        CancellationToken cancellationToken)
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
        return (table, $"Aggregate owner cohorts only, minimum {AnalyticsLimits.MinimumProjectSample} projects. Owner names and profile URLs are deliberately excluded; hiring rate is the latest stored owner fact, not longitudinal history.");
    }

    private async Task<(DataTable Table, string Definition)> ReadTimingAsync(
        AnalyticsScope scope,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<string> insights,
        CancellationToken cancellationToken)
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
        var weekday = await QueryAsync($"""
            SELECT p.source_id, CAST(date_part('dow', p.discovered_at) AS INTEGER) AS weekday,
                   CAST(COUNT(*) AS BIGINT) AS projects
            FROM projection_projects p WHERE {predicate}
            GROUP BY p.source_id, weekday ORDER BY weekday, p.source_id;
            """, scope.Parameters()).ConfigureAwait(false);
        series.AddRange(BuildSeries(weekday, "weekday", "projects", "First-observed projects by UTC weekday", WeekdayLabel));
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
        return (table, "UTC first-observation heatmap (Sunday=0). This is operational discovery timing, not source posting seasonality or bidder response timing.");
    }

    private async Task<(DataTable Table, string Definition)> ReadContentAsync(
        AnalyticsScope scope,
        List<MetricCard> cards,
        List<CategoryValue> categories,
        List<string> insights,
        CancellationToken cancellationToken)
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
            Definition: "Projects having at least one projected attachment metadata row; attachment availability is not conversion evidence."));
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

        return (table, "Brief-length and attachment metadata distributions. Word counts are bounded to 100,000 characters; no NLP intent, semantic cluster, or conversion lift is claimed.");
    }

    private async Task<(DataTable Table, string Definition)> ReadScoringAsync(
        AnalyticsScope scope,
        int sampleCount,
        List<MetricCard> cards,
        List<string> insights,
        CancellationToken cancellationToken)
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
            Definition: "Every matching project receives a deterministic evidence-completeness score from available facts; missing facts contribute zero."));
        cards.Add(new MetricCard("median_score", "Median evidence score", FormatThreshold(stat?.NullableDouble("median_score"), sampleCount, "/100"),
            Status: MetricStatus(sampleCount), Definition: $"Median evidence-completeness score; minimum {AnalyticsLimits.MinimumProjectSample} projects. Not predictive."));
        cards.Add(new MetricCard("high_evidence", "High evidence (≥70)", (stat?.Long("high_evidence") ?? 0).ToString(CultureInfo.InvariantCulture),
            Definition: "Count with evidence-completeness score at least 70; threshold is a display rule, not a calibrated probability."));
        var rows = await QueryAsync($"""
            SELECT p.project_key, p.source_id, p.title, p.discovered_at, p.budget_mid,
                   p.proposal_count, {scoreExpression} AS score
            FROM projection_projects p WHERE {predicate}
            ORDER BY score DESC, p.discovered_at DESC LIMIT 100;
            """, scope.Parameters(), 100).ConfigureAwait(false);
        if (rows.Count > 0)
        {
            insights.Add($"The highest evidence-completeness score in this result window is {rows[0].Decimal("score"):0}; it is not a win probability.");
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
                ["observed_at"] = row.NullableUtcDateTime("discovered_at")?.ToString("O", CultureInfo.InvariantCulture),
                ["budget_mid"] = row.NullableDecimal("budget_mid")?.ToString(CultureInfo.InvariantCulture),
                ["proposals"] = row.Long("proposal_count").ToString(CultureInfo.InvariantCulture),
                ["evidence_score"] = row.Decimal("score").ToString("0", CultureInfo.InvariantCulture),
                ["sort:budget_mid"] = SortValue(row.NullableDecimal("budget_mid")),
                ["sort:proposals"] = SortValue(row.Long("proposal_count")),
                ["sort:evidence_score"] = SortValue(row.Decimal("score")),
            })).ToArray(), rows.Count, Math.Min(100, AnalyticsLimits.MaxDashboardRows));
        return (table, "Up to 100 highest evidence-completeness matches. Evidence score = brief≥100 words (20) + parseable budget (20) + delivery days (15) + ≥2 skills (20) + enriched (15) + owner key (10). No bidder, award, or predictive signal is available.");
    }

    private async Task<(DataTable Table, string Definition)> ReadTelemetryAsync(
        AnalyticsScope scope,
        ProjectionStatus status,
        List<MetricCard> cards,
        List<SeriesDataset> series,
        List<string> insights,
        CancellationToken cancellationToken)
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
        cards.Add(new MetricCard("projected_projects", "Projected projects", status.ProjectedProjects.ToString(CultureInfo.InvariantCulture),
            Definition: "Current composite project rows in the rebuildable DuckDB projection."));
        cards.Add(new MetricCard("pending_backlog", "Pending/retryable backlog", pending.ToString(CultureInfo.InvariantCulture),
            Status: pending > 0 ? "warning" : "neutral", Definition: "Count of persisted pending or retryable backlog rows matching source/date/status filters."));
        cards.Add(new MetricCard("failed_backlog", "Failed backlog", failed.ToString(CultureInfo.InvariantCulture),
            Status: failed > 0 ? "warning" : "neutral", Definition: "Count of persisted failed backlog rows; no error details or user rows are exposed."));
        cards.Add(new MetricCard("projection_observations", "Projection observations", status.ProjectedObservations.ToString(CultureInfo.InvariantCulture),
            Definition: "Live plus archived immutable snapshot observation rows represented by the projection status."));
        series.AddRange(BuildSeries(rows, "status", "items", "Backlog items"));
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

        return (table, "Persisted Admin work items and discovery-backlog counters only. HTTP, parser, RPM, and worker telemetry are unavailable in the current authoritative schema.");
    }

    private (DataTable Table, string Definition) ReadSettings(
        ProjectionStatus status,
        AnalyticsResourceSnapshot resources,
        List<MetricCard> cards,
        List<string> warnings)
    {
        cards.Add(new MetricCard("schema_version", "Projection schema", status.SchemaVersion.ToString(CultureInfo.InvariantCulture),
            Definition: "DuckDB projection schema version; SQLite remains authoritative."));
        cards.Add(new MetricCard("archive_partitions", "Verified Parquet partitions", status.ArchivePartitions.ToString(CultureInfo.InvariantCulture),
            Definition: "Manifested ZSTD Parquet partitions available to the observation view."));
        cards.Add(new MetricCard("memory_ratio", "Container memory usage", resources.MemoryUsageRatio.ToString("P1", CultureInfo.InvariantCulture),
            Status: resources.HardMemoryPressure ? "warning" : "neutral",
            Definition: "Cgroup memory.current/memory.max when available; otherwise working-set/heuristic fallback. Hard pressure begins at 88%."));
        cards.Add(new MetricCard("disk_free", "Disk free", resources.DiskFreeRatio.ToString("P1", CultureInfo.InvariantCulture),
            Status: resources.CriticalDiskPressure ? "warning" : "neutral",
            Definition: "Available bytes divided by total bytes on the data-root volume. Critical pressure begins at 10% free."));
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
            "Non-secret storage and resource configuration. Administrator credentials, cookies, keys, connection strings, and personal rows are never returned.");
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

    private static IReadOnlyList<SeriesDataset> BuildSeries(
        IReadOnlyList<AnalyticsRow> rows,
        string bucketColumn,
        string valueColumn,
        string label,
        Func<int, string>? bucketFormatter = null)
    {
        var grouped = new Dictionary<string, Dictionary<string, decimal>>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var source = row.Text("source_id");
            if (!grouped.TryGetValue(source, out var points))
            {
                points = new Dictionary<string, decimal>(StringComparer.Ordinal);
                grouped[source] = points;
            }

            var bucket = bucketFormatter is null ? row.Text(bucketColumn) : bucketFormatter(row.Int(bucketColumn));
            points[bucket] = row.Decimal(valueColumn);
        }

        return grouped.Select(group => new SeriesDataset($"{label} · {group.Key}",
            group.Value.Select(point => new SeriesPoint(point.Key, point.Value)).ToArray())).ToArray();
    }

    private static MetricCard UnavailableCard(string key, string label, int minimumSample) =>
        new(key, label, "—", Status: "unavailable",
            Definition: $"Unavailable until the required source facts exist; minimum sample {minimumSample}. No substitute metric is shown.");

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
        SourceId.TryFrom(source, out var id) && registry.TryGet(id, out var descriptor)
            ? descriptor.DisplayNameLatin
            : source;

    private static string Currency(SourceRegistry registry, string source) =>
        SourceId.TryFrom(source, out var id) && registry.TryGet(id, out var descriptor)
            ? descriptor.CurrencySuffix
            : "source currency";

    private static string BandLabel(string band) => band switch
    {
        "lt_100" => "<100",
        "100_499" => "100–499",
        "500_999" => "500–999",
        "gte_1000" => "1000+",
        _ => "Unknown",
    };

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

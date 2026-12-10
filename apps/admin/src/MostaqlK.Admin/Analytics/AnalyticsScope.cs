using System.Globalization;
using MostaqlK.Admin.Contracts;
using MostaqlK.Core;
using MostaqlK.Core.Business;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Analytics;

public sealed record ExportPolicy(int MaximumRows, long MaximumBytes);

public sealed record AnalyticsScope(
    string Page,
    IReadOnlyList<SourceId> Sources,
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc,
    string Cohort,
    DateTimeOffset? CohortCutoffUtc,
    IReadOnlyDictionary<string, string> Filters,
    DateTimeOffset EvaluatedAtUtc)
{
    public AnalyticsScope(
        string Page,
        SourceId? Source,
        DateTimeOffset FromUtc,
        DateTimeOffset ToUtc,
        string Cohort,
        DateTimeOffset? CohortCutoffUtc,
        IReadOnlyDictionary<string, string> Filters,
        DateTimeOffset EvaluatedAtUtc)
        : this(
            Page,
            Source is { } single ? [single] : [],
            FromUtc,
            ToUtc,
            Cohort,
            CohortCutoffUtc,
            Filters,
            EvaluatedAtUtc)
    {
    }

    public SourceId? Source => Sources.Count == 1 ? Sources[0] : null;

    public string SourceValue => Sources.Count == 0
        ? "all"
        : string.Join(",", Sources.Select(source => source.ToString()));

    public IReadOnlyList<AnalyticsParameter> Parameters()
    {
        var parameters = new List<AnalyticsParameter>
        {
            new("$from", FromUtc.UtcDateTime),
            new("$to", ToUtc.UtcDateTime),
        };
        for (int index = 0; index < Sources.Count; index++)
        {
            parameters.Add(new($"$source_{index}", Sources[index].ToString()));
        }

        if (CohortCutoffUtc is { } cutoff)
        {
            parameters.Add(new("$cohort_cutoff", cutoff.UtcDateTime));
        }

        foreach (var (key, value) in Filters)
        {
            var name = "$filter_" + key;
            object? typed = key switch
            {
                "min_proposals" or "max_proposals" or "min_delivery_days" or "max_delivery_days" or "min_skills" or "hour" or "weekday"
                    => int.Parse(value, CultureInfo.InvariantCulture),
                "min_budget" or "max_budget" => decimal.Parse(value, CultureInfo.InvariantCulture),
                "has_assets" or "has_description" => bool.Parse(value),
                _ => value,
            };
            parameters.Add(new(name, typed));
        }

        return parameters;
    }

    public string? SourcePredicate(string alias) => Sources.Count switch
    {
        0 => null,
        1 => $"{alias}.source_id = $source_0",
        _ => $"{alias}.source_id IN ({string.Join(", ", Enumerable.Range(0, Sources.Count).Select(index => $"$source_{index}"))})",
    };

    public string ProjectPredicate(string alias)
    {
        var clauses = new List<string>
        {
            $"{alias}.discovered_at >= $from",
            $"{alias}.discovered_at < $to",
        };
        if (SourcePredicate(alias) is { } sourceClause)
        {
            clauses.Add(sourceClause);
        }

        if (CohortCutoffUtc is not null)
        {
            clauses.Add($"{alias}.discovered_at <= $cohort_cutoff");
        }

        AppendFilters(clauses, alias);
        return string.Join(" AND ", clauses);
    }

    public string BacklogPredicate(string alias)
    {
        var clauses = new List<string>
        {
            $"{alias}.discovered_at >= $from",
            $"{alias}.discovered_at < $to",
        };
        if (SourcePredicate(alias) is { } sourceClause)
        {
            clauses.Add(sourceClause);
        }

        if (Filters.TryGetValue("status", out var status))
        {
            clauses.Add($"lower({alias}.status) = lower($filter_status)");
        }

        return string.Join(" AND ", clauses);
    }

    private void AppendFilters(List<string> clauses, string alias)
    {
        if (Filters.TryGetValue("status", out var status))
        {
            clauses.Add($"lower({alias}.project_status) = lower($filter_status)");
        }

        if (Filters.TryGetValue("enrichment", out var enrichment))
        {
            clauses.Add($"lower({alias}.enrichment_status) = lower($filter_enrichment)");
        }

        if (Filters.TryGetValue("skill", out var skill))
        {
            clauses.Add($"EXISTS (SELECT 1 FROM projection_project_skills sk WHERE sk.project_key = {alias}.project_key AND lower(sk.skill_name) = lower($filter_skill))");
        }

        if (Filters.TryGetValue("owner_key", out var owner))
        {
            clauses.Add($"{alias}.owner_key = $filter_owner_key");
        }

        if (Filters.TryGetValue("budget_band", out var band))
        {
            clauses.Add($"{alias}.budget_band = $filter_budget_band");
        }

        AddNumeric(clauses, alias, "proposal_count", "min_proposals", ">=");
        AddNumeric(clauses, alias, "proposal_count", "max_proposals", "<=");
        AddNumeric(clauses, alias, "budget_mid", "min_budget", ">=");
        AddNumeric(clauses, alias, "budget_mid", "max_budget", "<=");
        AddNumeric(clauses, alias, "delivery_days", "min_delivery_days", ">=");
        AddNumeric(clauses, alias, "delivery_days", "max_delivery_days", "<=");
        AddNumeric(clauses, alias, "skill_count", "min_skills", ">=");

        if (Filters.TryGetValue("has_assets", out var hasAssets))
        {
            clauses.Add(hasAssets == "true"
                ? $"EXISTS (SELECT 1 FROM projection_assets aa WHERE aa.project_key = {alias}.project_key)"
                : $"NOT EXISTS (SELECT 1 FROM projection_assets aa WHERE aa.project_key = {alias}.project_key)");
        }

        if (Filters.TryGetValue("has_description", out var hasDescription))
        {
            clauses.Add(hasDescription == "true"
                ? $"{alias}.description_word_count IS NOT NULL"
                : $"{alias}.description_word_count IS NULL");
        }

        if (Filters.TryGetValue("hour", out var hour))
        {
            clauses.Add($"CAST(date_part('hour', {alias}.discovered_at) AS INTEGER) = $filter_hour");
        }

        if (Filters.TryGetValue("weekday", out var weekday))
        {
            clauses.Add($"CAST(date_part('dow', {alias}.discovered_at) AS INTEGER) = $filter_weekday");
        }
    }

    private void AddNumeric(List<string> clauses, string alias, string column, string filter, string op)
    {
        if (Filters.ContainsKey(filter))
        {
            clauses.Add($"{alias}.{column} {op} $filter_{filter}");
        }
    }
}

public static class AnalyticsQueryValidator
{
    private static readonly HashSet<string> FilterKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "status", "enrichment", "skill", "owner_key", "budget_band",
        "min_proposals", "max_proposals", "min_budget", "max_budget",
        "min_delivery_days", "max_delivery_days", "min_skills",
        "has_assets", "has_description", "hour", "weekday",
    };

    public static Result<AnalyticsScope> Validate(
        DashboardQuery query,
        SourceRegistry registry,
        DateTimeOffset nowUtc)
    {
        var pageResult = ValidatePage(query.Page);
        if (pageResult.IsError)
        {
            return Result<AnalyticsScope>.Err(pageResult.Error);
        }

        if (pageResult.Value == "settings" && HasProjectFilters(query))
        {
            return Result<AnalyticsScope>.Err(AnalyticsErrors.InvalidFilter(
                "Source, date, cohort, and project filters do not apply to Settings & Storage."));
        }

        var sourcesResult = ValidateSources(query.Source, query.Sources, registry);
        if (sourcesResult.IsError)
        {
            return Result<AnalyticsScope>.Err(sourcesResult.Error);
        }

        var datesResult = ValidateDates(query.FromUtc, query.ToUtc, nowUtc);
        if (datesResult.IsError)
        {
            return Result<AnalyticsScope>.Err(datesResult.Error);
        }

        if (!TryParseCohort(query.Cohort, out AnalyticsCohort parsedCohort))
        {
            return Result<AnalyticsScope>.Err(AnalyticsErrors.InvalidCohort(TextNormalization.CanonicalKey(query.Cohort)));
        }

        string cohort = parsedCohort.ToWire().Value;
        DateTimeOffset? cutoff = parsedCohort switch
        {
            AnalyticsCohort.All => null,
            AnalyticsCohort.Observed14 => nowUtc.AddDays(-14),
            AnalyticsCohort.Observed21 => nowUtc.AddDays(-21),
            _ => null,
        };

        var filtersResult = ValidateFilters(query.Filters);
        if (filtersResult.IsError)
        {
            return Result<AnalyticsScope>.Err(filtersResult.Error);
        }

        var dates = datesResult.Value;
        return Result<AnalyticsScope>.Ok(new AnalyticsScope(
            pageResult.Value,
            sourcesResult.Value,
            dates.From,
            dates.To,
            cohort,
            cutoff,
            filtersResult.Value,
            nowUtc));
    }

    public static Result<AnalyticsScope> Validate(
        ExportRequest request,
        SourceRegistry registry,
        DateTimeOffset nowUtc)
    {
        if (!string.Equals(request.Format?.Trim(), "csv", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(request.Format?.Trim(), "parquet", StringComparison.OrdinalIgnoreCase))
        {
            return Result<AnalyticsScope>.Err(AnalyticsErrors.InvalidFormat(request.Format ?? string.Empty));
        }

        return Validate(new DashboardQuery(request.Page, request.Source, request.FromUtc, request.ToUtc,
            request.Cohort, request.Filters, request.Sources), registry, nowUtc);
    }

    public static Result<ExportPolicy> ValidatePolicy(ExportPolicy policy)
    {
        if (policy.MaximumRows is < 1 or > AnalyticsLimits.MaxExportRows)
        {
            return Result<ExportPolicy>.Err(AnalyticsErrors.InvalidLimit("Row limit is outside the server bounds."));
        }

        if (policy.MaximumBytes is < 1024 or > AnalyticsLimits.MaxExportBytes)
        {
            return Result<ExportPolicy>.Err(AnalyticsErrors.InvalidLimit("Byte limit is outside the server bounds."));
        }

        return Result<ExportPolicy>.Ok(policy);
    }

    private static Result<string> ValidatePage(string? page)
    {
        if (!AdminPageKey.TryFrom(PlainString.From(page), out AdminPageKey pageKey))
        {
            return Result<string>.Err(AnalyticsErrors.InvalidPage(page ?? string.Empty));
        }

        return AdminPages.All.Any(definition => definition.Key == pageKey.ToString())
            ? Result<string>.Ok(pageKey.ToString())
            : Result<string>.Err(AnalyticsErrors.InvalidPage(page ?? string.Empty));
    }

    private static Result<IReadOnlyList<SourceId>> ValidateSources(
        string? legacySource,
        IReadOnlyList<string>? sources,
        SourceRegistry registry)
    {
        var seen = new HashSet<SourceId>();

        if (!Presence.IsBlank(legacySource))
        {
            if (!SourceId.TryFrom(PlainString.From(legacySource), out var sourceId) || !registry.Contains(sourceId))
            {
                return Result<IReadOnlyList<SourceId>>.Err(AnalyticsErrors.InvalidSource(legacySource!));
            }

            seen.Add(sourceId);
        }

        if (sources is not null)
        {
            foreach (string? raw in sources)
            {
                if (Presence.IsBlank(raw))
                {
                    continue;
                }

                if (!SourceId.TryFrom(PlainString.From(raw), out var sourceId) || !registry.Contains(sourceId))
                {
                    return Result<IReadOnlyList<SourceId>>.Err(AnalyticsErrors.InvalidSource(raw!));
                }

                seen.Add(sourceId);
            }
        }

        return Result<IReadOnlyList<SourceId>>.Ok(
            seen.OrderBy(id => id.ToString(), StringComparer.Ordinal).ToArray());
    }

    private static Result<(DateTimeOffset From, DateTimeOffset To)> ValidateDates(
        DateTimeOffset? from,
        DateTimeOffset? to,
        DateTimeOffset nowUtc)
    {
        var normalizedTo = to?.ToUniversalTime() ?? nowUtc;
        var normalizedFrom = from?.ToUniversalTime() ?? normalizedTo.AddDays(-90);
        if (normalizedFrom >= normalizedTo)
        {
            return Result<(DateTimeOffset, DateTimeOffset)>.Err(AnalyticsErrors.InvalidDateRange(
                "The start must be earlier than the exclusive end."));
        }

        if (normalizedTo > nowUtc.AddMinutes(1))
        {
            return Result<(DateTimeOffset, DateTimeOffset)>.Err(AnalyticsErrors.InvalidDateRange(
                "The end cannot be in the future."));
        }

        if (normalizedTo - normalizedFrom > TimeSpan.FromDays(AnalyticsLimits.MaxDateRangeDays))
        {
            return Result<(DateTimeOffset, DateTimeOffset)>.Err(AnalyticsErrors.InvalidDateRange(
                $"The requested range exceeds {AnalyticsLimits.MaxDateRangeDays} days."));
        }

        return Result<(DateTimeOffset, DateTimeOffset)>.Ok((normalizedFrom, normalizedTo));
    }

    private static Result<IReadOnlyDictionary<string, string>> ValidateFilters(
        IReadOnlyDictionary<string, string>? filters)
    {
        if (filters is null || filters.Count == 0)
        {
            return Result<IReadOnlyDictionary<string, string>>.Ok(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        }

        if (filters.Count > AnalyticsLimits.MaxFilters)
        {
            return Result<IReadOnlyDictionary<string, string>>.Err(AnalyticsErrors.InvalidFilter(
                $"At most {AnalyticsLimits.MaxFilters} filters are allowed."));
        }

        var normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (rawKey, rawValue) in filters)
        {
            string key = TextNormalization.CanonicalKey(rawKey);
            string value = (rawValue ?? string.Empty).Trim();
            if (key.Length == 0 || key.Length > AnalyticsLimits.MaxFilterKeyLength || !FilterKeys.Contains(key))
            {
                return Result<IReadOnlyDictionary<string, string>>.Err(AnalyticsErrors.InvalidFilter(
                    $"Filter key '{rawKey}' is not allowlisted."));
            }

            if (value.Length == 0 || value.Length > AnalyticsLimits.MaxFilterValueLength)
            {
                return Result<IReadOnlyDictionary<string, string>>.Err(AnalyticsErrors.InvalidFilter(
                    $"Filter '{key}' must contain 1..{AnalyticsLimits.MaxFilterValueLength} characters."));
            }

            if (!ValidateFilterValue(key, value, out var reason))
            {
                return Result<IReadOnlyDictionary<string, string>>.Err(AnalyticsErrors.InvalidFilter(reason));
            }

            normalized[key] = key is "has_assets" or "has_description" or "budget_band" ? TextNormalization.CanonicalKey(value) : value;
        }

        if (normalized.TryGetValue("min_proposals", out var minProposals)
            && normalized.TryGetValue("max_proposals", out var maxProposals)
            && int.Parse(minProposals, CultureInfo.InvariantCulture) > int.Parse(maxProposals, CultureInfo.InvariantCulture))
        {
            return Result<IReadOnlyDictionary<string, string>>.Err(AnalyticsErrors.InvalidFilter(
                "min_proposals cannot exceed max_proposals."));
        }

        if (normalized.TryGetValue("min_budget", out var minBudget)
            && normalized.TryGetValue("max_budget", out var maxBudget)
            && decimal.Parse(minBudget, CultureInfo.InvariantCulture) > decimal.Parse(maxBudget, CultureInfo.InvariantCulture))
        {
            return Result<IReadOnlyDictionary<string, string>>.Err(AnalyticsErrors.InvalidFilter(
                "min_budget cannot exceed max_budget."));
        }

        if (normalized.TryGetValue("min_delivery_days", out var minDelivery)
            && normalized.TryGetValue("max_delivery_days", out var maxDelivery)
            && int.Parse(minDelivery, CultureInfo.InvariantCulture) > int.Parse(maxDelivery, CultureInfo.InvariantCulture))
        {
            return Result<IReadOnlyDictionary<string, string>>.Err(AnalyticsErrors.InvalidFilter(
                "min_delivery_days cannot exceed max_delivery_days."));
        }

        return Result<IReadOnlyDictionary<string, string>>.Ok(normalized);
    }

    private static bool ValidateFilterValue(string key, string value, out string reason)
    {
        reason = string.Empty;
        if (key is "min_proposals" or "max_proposals" or "min_delivery_days" or "max_delivery_days" or "min_skills")
        {
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number is < 0 or > 1_000_000)
            {
                reason = $"Filter '{key}' must be an integer from 0 to 1,000,000.";
                return false;
            }
        }
        else if (key is "min_budget" or "max_budget")
        {
            if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number) || number is < 0 or > 1_000_000_000_000m)
            {
                reason = $"Filter '{key}' must be a non-negative bounded number in the source currency.";
                return false;
            }
        }
        else if (key is "has_assets" or "has_description")
        {
            if (!bool.TryParse(value, out _))
            {
                reason = $"Filter '{key}' must be true or false.";
                return false;
            }
        }
        else if (key == "hour")
        {
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hour) || hour is < 0 or > 23)
            {
                reason = "Filter 'hour' must be from 0 to 23 UTC.";
                return false;
            }
        }
        else if (key == "weekday")
        {
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var day) || day is < 0 or > 6)
            {
                reason = "Filter 'weekday' must be from 0 (Sunday) to 6 (Saturday).";
                return false;
            }
        }
        else if (key == "budget_band")
        {
            if (!BudgetBandKey.TryFrom(PlainString.From(value), out BudgetBandKey bandKey)
                || !BudgetBandProfile.Profiles.Any(profile => profile.BandKey == bandKey))
            {
                reason = $"Filter 'budget_band' must be {BudgetBandKey.Lt100}, {BudgetBandKey.Band100To499}, {BudgetBandKey.Band500To999}, or {BudgetBandKey.Gte1000}.";
                return false;
            }
        }

        return true;
    }

    private static bool TryParseCohort(string? rawCohort, out AnalyticsCohort cohort)
    {
        if (rawCohort is null)
        {
            cohort = AnalyticsCohort.All;
            return true;
        }

        if (Presence.IsBlank(rawCohort) || char.IsDigit(rawCohort.Trim()[0]))
        {
            cohort = default;
            return false;
        }

        return CanonicalEnum.TryParse(rawCohort, out cohort, ignoreCase: true);
    }

    private static bool HasProjectFilters(DashboardQuery query) =>
        !Presence.IsBlank(query.Source)
        || (query.Sources is { Count: > 0 } && query.Sources.Any(source => !Presence.IsBlank(source)))
        || query.FromUtc is not null
        || query.ToUtc is not null
        || (query.Cohort is not null && (!TryParseCohort(query.Cohort, out AnalyticsCohort cohort) || cohort != AnalyticsCohort.All))
        || query.Filters is { Count: > 0 };
}

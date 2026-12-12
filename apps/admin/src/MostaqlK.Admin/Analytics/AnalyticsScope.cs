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

public sealed record ExportPolicy(PositiveInt MaximumRows, PositiveLong MaximumBytes);

public sealed record AnalyticsScope(
    AdminPageKey Page,
    IReadOnlyList<SourceId> Sources,
    UtcTimestamp FromUtc,
    UtcTimestamp ToUtc,
    AnalyticsCohort Cohort,
    UtcTimestamp? CohortCutoffUtc,
    IReadOnlyDictionary<FilterKey, NonEmptyString> Filters,
    UtcTimestamp EvaluatedAtUtc)
{
    public AnalyticsScope(
        AdminPageKey Page,
        SourceId? Source,
        UtcTimestamp FromUtc,
        UtcTimestamp ToUtc,
        AnalyticsCohort Cohort,
        UtcTimestamp? CohortCutoffUtc,
        IReadOnlyDictionary<FilterKey, NonEmptyString> Filters,
        UtcTimestamp EvaluatedAtUtc)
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

    public NonEmptyString SourceValue => NonEmptyString.From(PlainString.From(
        Sources.Count == 0
            ? "all"
            : string.Join(",", Sources.Select(source => source.ToString()))));

    public IReadOnlyList<AnalyticsParameter> Parameters()
    {
        var parameters = new List<AnalyticsParameter>
        {
            new(NonEmptyString.From(PlainString.From("$from")), FromUtc.Primitive.Value.UtcDateTime),
            new(NonEmptyString.From(PlainString.From("$to")), ToUtc.Primitive.Value.UtcDateTime),
        };
        for (int index = 0; index < Sources.Count; index++)
        {
            parameters.Add(new(NonEmptyString.From(PlainString.From($"$source_{index}")), Sources[index].ToString()));
        }

        if (CohortCutoffUtc is { } cutoff)
        {
            parameters.Add(new(NonEmptyString.From(PlainString.From("$cohort_cutoff")), cutoff.Primitive.Value.UtcDateTime));
        }

        foreach (var (key, value) in Filters)
        {
            var name = NonEmptyString.From(PlainString.From("$filter_" + key));
            object? typed = key.ToString() switch
            {
                "min_proposals" or "max_proposals" or "min_delivery_days" or "max_delivery_days" or "min_skills" or "hour" or "weekday"
                    => int.Parse(value.Value, CultureInfo.InvariantCulture),
                "min_budget" or "max_budget" => decimal.Parse(value.Value, CultureInfo.InvariantCulture),
                "has_assets" or "has_description" => bool.Parse(value.Value),
                _ => value.Value,
            };
            parameters.Add(new(name, typed));
        }

        return parameters;
    }

    public PlainString? SourcePredicate(PlainString alias) => Sources.Count switch
    {
        0 => null,
        1 => PlainString.From($"{alias}.source_id = $source_0"),
        _ => PlainString.From($"{alias}.source_id IN ({string.Join(", ", Enumerable.Range(0, Sources.Count).Select(index => $"$source_{index}"))})"),
    };

    public PlainString ProjectPredicate(PlainString alias)
    {
        var clauses = new List<string>
        {
            $"{alias}.discovered_at >= $from",
            $"{alias}.discovered_at < $to",
        };
        if (SourcePredicate(alias) is { } sourceClause)
        {
            clauses.Add(sourceClause.Value);
        }

        if (CohortCutoffUtc is not null)
        {
            clauses.Add($"{alias}.discovered_at <= $cohort_cutoff");
        }

        AppendFilters(clauses, alias.Value);
        return PlainString.From(string.Join(" AND ", clauses));
    }

    public PlainString BacklogPredicate(PlainString alias)
    {
        var clauses = new List<string>
        {
            $"{alias}.discovered_at >= $from",
            $"{alias}.discovered_at < $to",
        };
        if (SourcePredicate(alias) is { } sourceClause)
        {
            clauses.Add(sourceClause.Value);
        }

        if (Filters.TryGetValue(FilterKey.Status, out _))
        {
            clauses.Add($"lower({alias}.status) = lower($filter_status)");
        }

        return PlainString.From(string.Join(" AND ", clauses));
    }

    private void AppendFilters(List<string> clauses, string alias)
    {
        if (Filters.TryGetValue(FilterKey.Status, out _))
        {
            clauses.Add($"lower({alias}.project_status) = lower($filter_status)");
        }

        if (Filters.TryGetValue(FilterKey.Enrichment, out _))
        {
            clauses.Add($"lower({alias}.enrichment_status) = lower($filter_enrichment)");
        }

        if (Filters.TryGetValue(FilterKey.Skill, out _))
        {
            clauses.Add($"EXISTS (SELECT 1 FROM projection_project_skills sk WHERE sk.project_key = {alias}.project_key AND lower(sk.skill_name) = lower($filter_skill))");
        }

        if (Filters.TryGetValue(FilterKey.OwnerKey, out _))
        {
            clauses.Add($"{alias}.owner_key = $filter_owner_key");
        }

        if (Filters.TryGetValue(FilterKey.BudgetBand, out _))
        {
            clauses.Add($"{alias}.budget_band = $filter_budget_band");
        }

        AddNumeric(clauses, alias, "proposal_count", FilterKey.MinProposals, ">=");
        AddNumeric(clauses, alias, "proposal_count", FilterKey.MaxProposals, "<=");
        AddNumeric(clauses, alias, "budget_mid", FilterKey.MinBudget, ">=");
        AddNumeric(clauses, alias, "budget_mid", FilterKey.MaxBudget, "<=");
        AddNumeric(clauses, alias, "delivery_days", FilterKey.MinDeliveryDays, ">=");
        AddNumeric(clauses, alias, "delivery_days", FilterKey.MaxDeliveryDays, "<=");
        AddNumeric(clauses, alias, "skill_count", FilterKey.MinSkills, ">=");

        if (Filters.TryGetValue(FilterKey.HasAssets, out var hasAssets))
        {
            clauses.Add(string.Equals(hasAssets.Value, "true"
, StringComparison.Ordinal) ? $"EXISTS (SELECT 1 FROM projection_assets aa WHERE aa.project_key = {alias}.project_key)"
                : $"NOT EXISTS (SELECT 1 FROM projection_assets aa WHERE aa.project_key = {alias}.project_key)");
        }

        if (Filters.TryGetValue(FilterKey.HasDescription, out var hasDescription))
        {
            clauses.Add(string.Equals(hasDescription.Value, "true"
, StringComparison.Ordinal) ? $"{alias}.description_word_count IS NOT NULL"
                : $"{alias}.description_word_count IS NULL");
        }

        if (Filters.TryGetValue(FilterKey.Hour, out _))
        {
            clauses.Add($"CAST(date_part('hour', {alias}.discovered_at) AS INTEGER) = $filter_hour");
        }

        if (Filters.TryGetValue(FilterKey.Weekday, out _))
        {
            clauses.Add($"CAST(date_part('dow', {alias}.discovered_at) AS INTEGER) = $filter_weekday");
        }
    }

    private void AddNumeric(List<string> clauses, string alias, string column, FilterKey filter, string op)
    {
        if (Filters.ContainsKey(filter))
        {
            clauses.Add($"{alias}.{column} {op} $filter_{filter}");
        }
    }
}

public static class AnalyticsQueryValidator
{
    private static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

    public static Result<AnalyticsScope> Validate(
        DashboardQuery query,
        SourceRegistry registry,
        UtcTimestamp nowUtc)
    {
        var pageResult = ValidatePage(query.Page);
        if (pageResult.IsError.Value)
        {
            return Result<AnalyticsScope>.Err(pageResult.Error);
        }

        if (pageResult.Value == AdminPageKey.Settings && HasProjectFilters(query))
        {
            return Result<AnalyticsScope>.Err(AnalyticsErrors.InvalidFilter(
                Text("Source, date, cohort, and project filters do not apply to Settings & Storage.")));
        }

        var sourcesResult = ValidateSources(query.Source, query.Sources, registry);
        if (sourcesResult.IsError.Value)
        {
            return Result<AnalyticsScope>.Err(sourcesResult.Error);
        }

        var datesResult = ValidateDates(query.FromUtc, query.ToUtc, nowUtc);
        if (datesResult.IsError.Value)
        {
            return Result<AnalyticsScope>.Err(datesResult.Error);
        }

        if (!Enum.IsDefined(query.Cohort))
        {
            return Result<AnalyticsScope>.Err(AnalyticsErrors.InvalidCohort(PlainString.From(query.Cohort.ToString())));
        }

        UtcTimestamp? cutoff = query.Cohort switch
        {
            AnalyticsCohort.All => null,
            AnalyticsCohort.Observed14 => UtcTimestamp.From(UtcInstant.From(nowUtc.Primitive.Value.AddDays(-14))),
            AnalyticsCohort.Observed21 => UtcTimestamp.From(UtcInstant.From(nowUtc.Primitive.Value.AddDays(-21))),
            _ => null,
        };

        var filtersResult = ValidateFilters(query.Filters);
        if (filtersResult.IsError.Value)
        {
            return Result<AnalyticsScope>.Err(filtersResult.Error);
        }

        var dates = datesResult.Value;
        return Result<AnalyticsScope>.Ok(new AnalyticsScope(
            pageResult.Value,
            sourcesResult.Value,
            dates.From,
            dates.To,
            query.Cohort,
            cutoff,
            filtersResult.Value,
            nowUtc));
    }

    public static Result<AnalyticsScope> Validate(
        ExportRequest request,
        SourceRegistry registry,
        UtcTimestamp nowUtc)
    {
        if (!Enum.IsDefined(request.Format))
        {
            return Result<AnalyticsScope>.Err(AnalyticsErrors.InvalidFormat(PlainString.From(request.Format.ToString())));
        }

        return Validate(new DashboardQuery(request.Page, request.Source, request.FromUtc, request.ToUtc,
            request.Cohort, request.Filters, request.Sources), registry, nowUtc);
    }

    public static Result<ExportPolicy> ValidatePolicy(ExportPolicy policy)
    {
        if (policy.MaximumRows.Value > AnalyticsLimits.MaxExportRows)
        {
            return Result<ExportPolicy>.Err(AnalyticsErrors.InvalidLimit(Text("Row limit is outside the server bounds.")));
        }

        if (policy.MaximumBytes.Value is < 1024 or > AnalyticsLimits.MaxExportBytes)
        {
            return Result<ExportPolicy>.Err(AnalyticsErrors.InvalidLimit(Text("Byte limit is outside the server bounds.")));
        }

        return Result<ExportPolicy>.Ok(policy);
    }

    private static Result<AdminPageKey> ValidatePage(AdminPageKey page) =>
        AdminPages.All.Any(definition => definition.Key == page)
            ? Result<AdminPageKey>.Ok(page)
            : Result<AdminPageKey>.Err(AnalyticsErrors.InvalidPage(page.AsPlain()));

    private static Result<IReadOnlyList<SourceId>> ValidateSources(
        SourceId? legacySource,
        IReadOnlyList<SourceId>? sources,
        SourceRegistry registry)
    {
        var seen = new HashSet<SourceId>();

        if (legacySource is { } single)
        {
            if (!registry.Contains(single).Value)
            {
                return Result<IReadOnlyList<SourceId>>.Err(AnalyticsErrors.InvalidSource(single.AsPlain()));
            }

            seen.Add(single);
        }

        if (sources is not null)
        {
            foreach (SourceId sourceId in sources)
            {
                if (!registry.Contains(sourceId).Value)
                {
                    return Result<IReadOnlyList<SourceId>>.Err(AnalyticsErrors.InvalidSource(sourceId.AsPlain()));
                }

                seen.Add(sourceId);
            }
        }

        return Result<IReadOnlyList<SourceId>>.Ok(
            seen.OrderBy(id => id.ToString(), StringComparer.Ordinal).ToArray());
    }

    private static Result<(UtcTimestamp From, UtcTimestamp To)> ValidateDates(
        UtcTimestamp? from,
        UtcTimestamp? to,
        UtcTimestamp nowUtc)
    {
        var nowDto = nowUtc.Primitive.Value;
        var normalizedTo = to?.Primitive.Value.ToUniversalTime() ?? nowDto;
        var normalizedFrom = from?.Primitive.Value.ToUniversalTime() ?? normalizedTo.AddDays(-90);
        if (normalizedFrom >= normalizedTo)
        {
            return Result<(UtcTimestamp, UtcTimestamp)>.Err(AnalyticsErrors.InvalidDateRange(
                Text("The start must be earlier than the exclusive end.")));
        }

        if (normalizedTo > nowDto.AddMinutes(1))
        {
            return Result<(UtcTimestamp, UtcTimestamp)>.Err(AnalyticsErrors.InvalidDateRange(
                Text("The end cannot be in the future.")));
        }

        if (normalizedTo - normalizedFrom > TimeSpan.FromDays(AnalyticsLimits.MaxDateRangeDays))
        {
            return Result<(UtcTimestamp, UtcTimestamp)>.Err(AnalyticsErrors.InvalidDateRange(
                Text($"The requested range exceeds {AnalyticsLimits.MaxDateRangeDays} days.")));
        }

        return Result<(UtcTimestamp, UtcTimestamp)>.Ok((
            UtcTimestamp.From(UtcInstant.From(normalizedFrom)),
            UtcTimestamp.From(UtcInstant.From(normalizedTo))));
    }

    private static Result<IReadOnlyDictionary<FilterKey, NonEmptyString>> ValidateFilters(
        IReadOnlyDictionary<FilterKey, NonEmptyString>? filters)
    {
        if (filters is null || filters.Count == 0)
        {
            return Result<IReadOnlyDictionary<FilterKey, NonEmptyString>>.Ok(new Dictionary<FilterKey, NonEmptyString>());
        }

        if (filters.Count > AnalyticsLimits.MaxFilters)
        {
            return Result<IReadOnlyDictionary<FilterKey, NonEmptyString>>.Err(AnalyticsErrors.InvalidFilter(
                Text($"At most {AnalyticsLimits.MaxFilters} filters are allowed.")));
        }

        var normalized = new Dictionary<FilterKey, NonEmptyString>();
        foreach (var (key, rawValue) in filters)
        {
            string value = rawValue.Value.Trim();
            if (value.Length == 0 || value.Length > AnalyticsLimits.MaxFilterValueLength)
            {
                return Result<IReadOnlyDictionary<FilterKey, NonEmptyString>>.Err(AnalyticsErrors.InvalidFilter(
                    Text($"Filter '{key}' must contain 1..{AnalyticsLimits.MaxFilterValueLength} characters.")));
            }

            if (!ValidateFilterValue(key, value, out var reason))
            {
                return Result<IReadOnlyDictionary<FilterKey, NonEmptyString>>.Err(AnalyticsErrors.InvalidFilter(Text(reason)));
            }

            string storedValue = key == FilterKey.HasAssets || key == FilterKey.HasDescription || key == FilterKey.BudgetBand
                ? TextNormalization.CanonicalKey(PlainString.From(value)).Value
                : value;
            normalized[key] = NonEmptyString.From(PlainString.From(storedValue));
        }

        if (normalized.TryGetValue(FilterKey.MinProposals, out var minProposals)
            && normalized.TryGetValue(FilterKey.MaxProposals, out var maxProposals)
            && int.Parse(minProposals.Value, CultureInfo.InvariantCulture) > int.Parse(maxProposals.Value, CultureInfo.InvariantCulture))
        {
            return Result<IReadOnlyDictionary<FilterKey, NonEmptyString>>.Err(AnalyticsErrors.InvalidFilter(
                Text("min_proposals cannot exceed max_proposals.")));
        }

        if (normalized.TryGetValue(FilterKey.MinBudget, out var minBudget)
            && normalized.TryGetValue(FilterKey.MaxBudget, out var maxBudget)
            && decimal.Parse(minBudget.Value, CultureInfo.InvariantCulture) > decimal.Parse(maxBudget.Value, CultureInfo.InvariantCulture))
        {
            return Result<IReadOnlyDictionary<FilterKey, NonEmptyString>>.Err(AnalyticsErrors.InvalidFilter(
                Text("min_budget cannot exceed max_budget.")));
        }

        if (normalized.TryGetValue(FilterKey.MinDeliveryDays, out var minDelivery)
            && normalized.TryGetValue(FilterKey.MaxDeliveryDays, out var maxDelivery)
            && int.Parse(minDelivery.Value, CultureInfo.InvariantCulture) > int.Parse(maxDelivery.Value, CultureInfo.InvariantCulture))
        {
            return Result<IReadOnlyDictionary<FilterKey, NonEmptyString>>.Err(AnalyticsErrors.InvalidFilter(
                Text("min_delivery_days cannot exceed max_delivery_days.")));
        }

        return Result<IReadOnlyDictionary<FilterKey, NonEmptyString>>.Ok(normalized);
    }

#pragma warning disable S1066 // Each else-if isolates its own out-variable scope (number/day/hour/bandKey); merging would collide declarations.
    private static bool ValidateFilterValue(FilterKey key, string value, out string reason)
    {
        reason = string.Empty;
        if (key == FilterKey.MinProposals || key == FilterKey.MaxProposals || key == FilterKey.MinDeliveryDays || key == FilterKey.MaxDeliveryDays || key == FilterKey.MinSkills)
        {
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number is < 0 or > 1_000_000)
            {
                reason = $"Filter '{key}' must be an integer from 0 to 1,000,000.";
                return false;
            }
        }
        else if (key == FilterKey.MinBudget || key == FilterKey.MaxBudget)
        {
            if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number) || number is < 0 or > 1_000_000_000_000m)
            {
                reason = $"Filter '{key}' must be a non-negative bounded number in the source currency.";
                return false;
            }
        }
        else if (key == FilterKey.HasAssets || key == FilterKey.HasDescription)
        {
            if (!bool.TryParse(value, out _))
            {
                reason = $"Filter '{key}' must be true or false.";
                return false;
            }
        }
        else if (key == FilterKey.Hour)
        {
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hour) || hour is < 0 or > 23)
            {
                reason = "Filter 'hour' must be from 0 to 23 UTC.";
                return false;
            }
        }
        else if (key == FilterKey.Weekday)
        {
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var day) || day is < 0 or > 6)
            {
                reason = "Filter 'weekday' must be from 0 (Sunday) to 6 (Saturday).";
                return false;
            }
        }
        else if (key == FilterKey.BudgetBand)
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
#pragma warning restore S1066

    private static bool HasProjectFilters(DashboardQuery query) =>
        query.Source is not null
        || query.Sources is { Count: > 0 }
        || query.FromUtc is not null
        || query.ToUtc is not null
        || query.Cohort != AnalyticsCohort.All
        || query.Filters is { Count: > 0 };
}

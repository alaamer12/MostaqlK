using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Upwork;

/// <summary>
/// Upwork's query-facet vocabulary as immutable module data (backend-ui-contract §8). The
/// search route is <c>/nx/search/jobs/</c>; the facet parameter names are Upwork's own public
/// search grammar. Authored best-effort — no capture manifest exists yet.
/// </summary>
public static class UpworkQueryVocabulary
{
    private static FilterFacetKey K(string value) => FilterFacetKey.From(PlainString.From(value));
    private static FilterFacetValue V(string value) => FilterFacetValue.From(PlainString.From(value));
    private static NonEmptyString N(string value) => NonEmptyString.From(PlainString.From(value));

    public static NonEmptyString ListingPath { get; } = N("/nx/search/jobs/");

    public static FilterFacetKey ExperienceLevelParam { get; } = K("experience_level");
    public static FilterFacetKey JobTypeParam { get; } = K("job_type");
    public static FilterFacetKey HourlyRateParam { get; } = K("hourly_rate");
    public static FilterFacetKey DurationParam { get; } = K("duration");
    public static FilterFacetKey PageParam { get; } = K("page");

    /// <summary>One experience-level facet: the slug Upwork's search expects and its label.</summary>
    public sealed record LevelFacet(FilterFacetValue Slug, NonEmptyString LabelAr, NonEmptyString LabelEn);

    public static IReadOnlyList<LevelFacet> ExperienceLevelFacets { get; } =
    [
        new(V("entry_level"), N("مستوى مبتدئ"), N("Entry level")),
        new(V("intermediate"), N("مستوى متوسط"), N("Intermediate")),
        new(V("expert"), N("مستوى خبير"), N("Expert")),
    ];

    public static IReadOnlyList<LevelFacet> JobTypeFacets { get; } =
    [
        new(V("hourly"), N("بالساعة"), N("Hourly")),
        new(V("fixed"), N("سعر ثابت"), N("Fixed-price")),
    ];

    public static IReadOnlyList<LevelFacet> DurationFacets { get; } =
    [
        new(V("less_than_1_month"), N("أقل من شهر"), N("Less than 1 month")),
        new(V("1_to_3_months"), N("من شهر إلى 3 أشهر"), N("1 to 3 months")),
        new(V("3_to_6_months"), N("من 3 إلى 6 أشهر"), N("3 to 6 months")),
        new(V("more_than_6_months"), N("أكثر من 6 أشهر"), N("More than 6 months")),
    ];

    /// <summary>
    /// Compose the query string Upwork's search expects. Multi-value facets are repeated params
    /// (Upwork echoes <c>experience_level=a&amp;experience_level=b</c>), ranges are
    /// <c>min-max</c>, and <c>page</c> trails.
    /// </summary>
    public static QueryString BuildQuery(
        IReadOnlyList<FilterFacetValue>? experienceLevel,
        IReadOnlyList<FilterFacetValue>? jobType,
        IReadOnlyList<FilterFacetValue>? duration,
        (NonNegativeLong Min, NonNegativeLong Max)? hourlyRate,
        PositiveInt? page)
    {
        var parts = new List<string>();
        if (experienceLevel is { Count: > 0 })
        {
            parts.AddRange(experienceLevel.Select(v => $"{ExperienceLevelParam}={Uri.EscapeDataString(v.AsPlain().Value)}"));
        }

        if (jobType is { Count: > 0 })
        {
            parts.AddRange(jobType.Select(v => $"{JobTypeParam}={Uri.EscapeDataString(v.AsPlain().Value)}"));
        }

        if (duration is { Count: > 0 })
        {
            parts.AddRange(duration.Select(v => $"{DurationParam}={Uri.EscapeDataString(v.AsPlain().Value)}"));
        }

        if (hourlyRate is { } band)
        {
            parts.Add($"{HourlyRateParam}={band.Min.Value}-{band.Max.Value}");
        }

        if (page is { } p)
        {
            parts.Add($"{PageParam}={p.Value}");
        }

        return parts.Count == 0
            ? QueryString.Empty
            : QueryString.From(PlainString.From("?" + string.Join("&", parts)));
    }

    public static IReadOnlyList<FilterFacetSpec> FacetSpecs { get; } =
    [
        new(
            ExperienceLevelParam,
            FilterFacetKind.MultiChoice,
            N("مستوى الخبرة"),
            [.. ExperienceLevelFacets.Select(f => new FilterFacetOption(f.Slug, f.LabelAr, f.LabelEn))]),
        new(
            JobTypeParam,
            FilterFacetKind.MultiChoice,
            N("نوع التوظيف"),
            [.. JobTypeFacets.Select(f => new FilterFacetOption(f.Slug, f.LabelAr, f.LabelEn))]),
        new(
            DurationParam,
            FilterFacetKind.MultiChoice,
            N("المدة"),
            [.. DurationFacets.Select(f => new FilterFacetOption(f.Slug, f.LabelAr, f.LabelEn))]),
        new(
            HourlyRateParam,
            FilterFacetKind.Range,
            N("الأجر بالساعة"),
            []),
    ];

    public static QueryString BuildQueryFromFacetSelection(IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> selections)
    {
        var known = new HashSet<FilterFacetKey> { ExperienceLevelParam, JobTypeParam, DurationParam, HourlyRateParam, PageParam };

        IReadOnlyList<FilterFacetValue>? experienceLevel = Take(ExperienceLevelParam), jobType = Take(JobTypeParam), duration = Take(DurationParam);
        (NonNegativeLong Min, NonNegativeLong Max)? hourlyRate = null;
        if (selections.TryGetValue(HourlyRateParam, out var band) && band.Count >= 2
            && long.TryParse(band[0].AsPlain().Value, System.Globalization.CultureInfo.InvariantCulture, out var minRaw)
            && long.TryParse(band[1].AsPlain().Value, System.Globalization.CultureInfo.InvariantCulture, out var maxRaw)
            && NonNegativeLong.TryFrom(PlainLong.From(minRaw), out var min)
            && NonNegativeLong.TryFrom(PlainLong.From(maxRaw), out var max))
        {
            hourlyRate = (min, max);
        }

        PositiveInt? page = null;
        if (selections.TryGetValue(PageParam, out var pageNo) && pageNo.Count > 0
            && int.TryParse(pageNo[0].AsPlain().Value, System.Globalization.CultureInfo.InvariantCulture, out var parsedPage)
            && PositiveInt.TryFrom(PlainInt.From(parsedPage), out var positivePage))
        {
            page = positivePage;
        }

        IReadOnlyList<FilterFacetValue>? Take(FilterFacetKey key) =>
            selections.TryGetValue(key, out var values) && values.Count > 0 ? values : null;

        var extras = selections
            .Where(kv => !known.Contains(kv.Key))
            .Select(kv => kv.Value.Count > 0
                ? $"{Uri.EscapeDataString(kv.Key.ToString())}={Uri.EscapeDataString(string.Join(",", kv.Value.Select(v => v.AsPlain().Value)))}"
                : Uri.EscapeDataString(kv.Key.ToString()))
            .ToList();

        var baseQuery = BuildQuery(experienceLevel, jobType, duration, hourlyRate, page);
        if (extras.Count == 0)
        {
            return baseQuery;
        }

        var extrasQuery = string.Join("&", extras);
        return baseQuery.Primitive.IsEmpty
            ? QueryString.From(PlainString.From("?" + extrasQuery))
            : QueryString.From(PlainString.From(baseQuery.Primitive.Value + "&" + extrasQuery));
    }

    public static IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> ParseFacetSelection(QueryString? queryParams)
    {
        var result = new Dictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>>();
        var raw = queryParams?.Primitive.Value.Trim() ?? string.Empty;
        if (raw.Length == 0)
        {
            return result;
        }

        if (raw[0] == '?')
        {
            raw = raw[1..];
        }

        foreach (var segment in raw.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = segment.IndexOf('=');
            var rawKey = separator < 0 ? segment : segment[..separator];
            if (!FilterFacetKey.TryFrom(PlainString.From(rawKey), out var key))
            {
                continue;
            }

            var valueText = separator < 0 ? string.Empty : segment[(separator + 1)..];

            IReadOnlyList<FilterFacetValue> values = [];
            if (valueText.Length > 0)
            {
                var parsed = new List<FilterFacetValue>();
                foreach (var piece in SplitValues(Uri.UnescapeDataString(valueText)))
                {
                    // A value the brand refuses is dropped, never stored as default(FilterFacetValue).
                    if (FilterFacetValue.TryFrom(PlainString.From(piece), out var fv))
                    {
                        parsed.Add(fv);
                    }
                }

                values = parsed;
            }

            result[key] = result.TryGetValue(key, out var existing)
                ? [.. existing, .. values]
                : values;
        }

        return result;
    }

    private static IEnumerable<string> SplitValues(string decoded) => decoded.Split(',');
}

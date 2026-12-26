using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Nafezly;

/// <summary>
/// Nafezly's OWN query-facet vocabulary as immutable module data (backend-ui-contract §8, decision
/// 5): the URL path the poller hits, the seven <c>specialize</c> category slugs with the Arabic
/// labels the site itself prints next to each, and the facet parameter names + echoed order.
/// Shared code never names a facet — it hands the descriptor an opaque <c>QueryParams</c> string and
/// the nafezly UI (B3) would render this typed vocabulary; nothing here is a UI constant.
/// Every value is quoted from <c>tools/ParserTests/Fixtures/nafezly/capture-manifest.md</c> §3.
/// </summary>
public static class NafezlyQueryVocabulary
{
    private static FilterFacetKey K(string value) => FilterFacetKey.From(PlainString.From(value));
    private static FilterFacetValue V(string value) => FilterFacetValue.From(PlainString.From(value));
    private static NonEmptyString N(string value) => NonEmptyString.From(PlainString.From(value));

    /// <summary>The projects-listing route polled for this source.</summary>
    public static NonEmptyString ListingPath { get; } = N("/projects");

    /// <summary>Facet parameter names, in the exact order nafezly echoes them in paged URLs (§2).</summary>
    public static FilterFacetKey SpecializeParam { get; } = K("specialize");
    public static FilterFacetKey SkillsParam { get; } = K("skills");
    public static FilterFacetKey PricingParam { get; } = K("pricing");
    public static FilterFacetKey PageParam { get; } = K("page");

    /// <summary>
    /// One specialize facet: the slug that goes in the query and the Arabic label the site renders
    /// for it (capture-manifest §3, verbatim from each <c>&lt;label for="{slug}"&gt;</c>).
    /// </summary>
    public sealed record SpecializeFacet(FilterFacetValue Slug, NonEmptyString LabelAr, NonEmptyString LabelEn);

    /// <summary>The seven confirmed category slugs (§3), in the site's own sidebar order.</summary>
    public static IReadOnlyList<SpecializeFacet> SpecializeFacets { get; } =
    [
        new(V("business"), N("أعمال وخدمات استشارية وإدارية"), N("Business, consulting & administrative services")),
        new(V("development"), N("برمجة، تطوير المواقع والتطبيقات"), N("Programming, websites & app development")),
        new(V("design"), N("تصميم وأعمال فنية وإبداعية"), N("Design, art & creative work")),
        new(V("marketing"), N("تسويق الكتروني ومبيعات"), N("E-marketing & sales")),
        new(V("writing-translation"), N("كتابة، صناعة محتوى، ترجمة ولغات"), N("Writing, content creation, translation & languages")),
        new(V("training"), N("تدريب، تعليم ومساعدة عن بعد"), N("Training, education & remote assistance")),
        new(V("other"), N("أمور أخرى"), N("Other")),
    ];

    /// <summary>The slug set a filter builder validates a chosen <c>specialize</c> value against.</summary>
    public static IReadOnlySet<FilterFacetValue> SpecializeSlugs { get; } =
        new HashSet<FilterFacetValue>(SpecializeFacets.Select(f => f.Slug));

    /// <summary>
    /// Compose the query string nafezly expects: <c>specialize</c>/<c>skills</c> are comma-joined
    /// (the site encodes commas as <c>%2C</c>), <c>pricing</c> is <c>min,max</c>, <c>page</c> last.
    /// Empty/null facet parts are omitted, matching how the site's own JS builds the URL (§3).
    /// </summary>
    public static QueryString BuildQuery(
        IReadOnlyList<FilterFacetValue>? specialize,
        IReadOnlyList<FilterFacetValue>? skills,
        (NonNegativeLong Min, NonNegativeLong Max)? pricing,
        PositiveInt? page)
    {
        var parts = new List<string>();
        if (specialize is { Count: > 0 })
        {
            parts.Add($"{SpecializeParam}={string.Join(",", specialize.Select(s => s.AsPlain().Value))}");
        }

        if (skills is { Count: > 0 })
        {
            parts.Add($"{SkillsParam}={string.Join(",", skills.Select(s => s.AsPlain().Value))}");
        }

        if (pricing is { } band)
        {
            parts.Add($"{PricingParam}={band.Min.Value},{band.Max.Value}");
        }

        if (page is { } p)
        {
            parts.Add($"{PageParam}={p.Value}");
        }

        return parts.Count == 0
            ? QueryString.Empty
            : QueryString.From(PlainString.From("?" + string.Join("&", parts)));
    }

    /// <summary>
    /// The typed facet vocabulary the shared FilterModal renders for this source (B3; contract §8):
    /// the <c>specialize</c> chips straight from <see cref="SpecializeFacets"/> (no duplicated slugs
    /// or labels), the <c>skills</c> facet as a choice kind with NO options — the site's skill list is
    /// search/session-driven and has no anonymous option vocabulary (capture-manifest §3), so the UI
    /// honestly shows nothing for it while its values still round-trip — and the <c>pricing</c>
    /// slider as a range. Captions are the site's OWN sidebar group headings, verbatim from the
    /// fixtures: <c>التصنيفات</c> / <c>المهارات</c> / <c>الميزانية</c>. <c>page</c> is pagination,
    /// not a user facet, so it is parse/build-preserved but never rendered.
    /// </summary>
    public static IReadOnlyList<FilterFacetSpec> FacetSpecs { get; } =
    [
        new(
            SpecializeParam,
            FilterFacetKind.MultiChoice,
            N("التصنيفات"),
            [.. SpecializeFacets.Select(f => new FilterFacetOption(f.Slug, f.LabelAr, f.LabelEn))]),
        new(
            SkillsParam,
            FilterFacetKind.MultiChoice,
            N("المهارات"),
            []),
        new(
            PricingParam,
            FilterFacetKind.Range,
            N("الميزانية"),
            []),
    ];

    /// <summary>
    /// Serialize a modal selection back into the query string, reusing <see cref="BuildQuery"/> for
    /// every recognized facet (single grammar site) and echoing any other parsed keys afterwards in
    /// their original order, so values the modal never rendered (skills slugs, <c>page</c>, unknown
    /// params) survive Apply untouched.
    /// </summary>
    public static QueryString BuildQueryFromFacetSelection(IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> selections)
    {
        var known = new HashSet<FilterFacetKey> { SpecializeParam, SkillsParam, PricingParam, PageParam };

        IReadOnlyList<FilterFacetValue>? specialize = Take(SpecializeParam), skills = Take(SkillsParam);
        (NonNegativeLong Min, NonNegativeLong Max)? pricing = null;
        if (selections.TryGetValue(PricingParam, out var band) && band.Count >= 2
            && long.TryParse(band[0].AsPlain().Value, System.Globalization.CultureInfo.InvariantCulture, out var minRaw)
            && long.TryParse(band[1].AsPlain().Value, System.Globalization.CultureInfo.InvariantCulture, out var maxRaw)
            && NonNegativeLong.TryFrom(PlainLong.From(minRaw), out var min)
            && NonNegativeLong.TryFrom(PlainLong.From(maxRaw), out var max))
        {
            pricing = (min, max);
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
                ? $"{kv.Key}={string.Join(",", kv.Value.Select(v => v.AsPlain().Value))}"
                : kv.Key.ToString())
            .ToList();

        var baseQuery = BuildQuery(specialize, skills, pricing, page);
        if (extras.Count == 0)
        {
            return baseQuery;
        }

        var extrasQuery = string.Join("&", extras);
        return baseQuery.Primitive.IsEmpty
            ? QueryString.From(PlainString.From("?" + extrasQuery))
            : QueryString.From(PlainString.From(baseQuery.Primitive.Value + "&" + extrasQuery));
    }

    /// <summary>
    /// Parse a stored query string into the facet-selection shape: every <c>key=value</c> segment
    /// becomes key → value list, comma-separated ("a,b") and site-echoed percent-encoded ("a%2Cb")
    /// forms alike — the <c>Uri.UnescapeDataString</c> decode happens before the split,
    /// so %2C is a value separator, never data. Positional commas are kept (a blank bound stays a
    /// blank entry, so <c>pricing=,100</c> parses min-blank/max-100), and everything after the first
    /// '=' stays raw. A leading '?' (which <see cref="BuildQuery"/> emits and Settings may omit) is
    /// not data and is dropped.
    /// </summary>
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

            IReadOnlyList<FilterFacetValue> values = valueText.Length == 0
                ? []
                : [.. SplitValues(Uri.UnescapeDataString(valueText))
                    .Select(v => FilterFacetValue.TryFrom(PlainString.From(v), out var fv) ? fv : default)];

            result[key] = result.TryGetValue(key, out var existing)
                ? [.. existing, .. values]
                : values;
        }

        return result;
    }

    /// <summary>Comma split that keeps blank positions ("100," → ["100",""]), unlike RemoveEmptyEntries.</summary>
    private static IEnumerable<string> SplitValues(string decoded) => decoded.Split(',');
}

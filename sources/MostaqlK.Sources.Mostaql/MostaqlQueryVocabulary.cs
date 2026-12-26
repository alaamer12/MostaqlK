using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Mostaql;

/// <summary>
/// Mostaql's OWN query-facet vocabulary as immutable module data (backend-ui-contract §8, decision 5),
/// mirroring <see cref="Sources.Nafezly.NafezlyQueryVocabulary"/>: the nine <c>category</c> slugs the
/// site's own filter sidebar emits (the slugs are exactly those in the site's category-filter URLs,
/// e.g. <c>mostaql.com/projects?category=business,development,...</c>) with the Arabic labels the site
/// prints next to each.
/// <para>
/// Unlike nafezly, mostaql must never break the byte-identical legacy passthrough that is its spec
/// today (<c>TestB3MostaqlLegacyPassthrough</c>): free-text suffixes, unknown slugs, duplicate
/// segments and a leading <c>?</c> all keep flowing through the source's echo parse/build. This
/// vocabulary therefore recognizes ONLY its own canonical typed shape — an optional leading
/// <c>?</c>-less <c>category=</c> segment of known slugs plus an optional <c>sort=latest</c> — and
/// hands everything else back as "not typed" so the caller falls through to the echo.
/// </para>
/// </summary>
public static class MostaqlQueryVocabulary
{
    /// <summary>Facet parameter names the site uses in its listing URLs.</summary>
    public static readonly FilterFacetKey CategoryParam = FilterFacetKey.From(PlainString.From("category"));
    public static readonly FilterFacetKey SortParam = FilterFacetKey.From(PlainString.From("sort"));

    /// <summary>The only sort value the typed builder emits; anything else is legacy free text.</summary>
    public static readonly FilterFacetValue SortLatest = FilterFacetValue.From(PlainString.From("latest"));

    /// <summary>One category facet: the slug that goes in the query and the site's own labels.</summary>
    public sealed record CategoryFacet(FilterFacetValue Slug, NonEmptyString LabelAr, NonEmptyString LabelEn);

    /// <summary>The nine confirmed category slugs, in the site's own sidebar order.</summary>
    public static IReadOnlyList<CategoryFacet> CategoryFacets { get; } =
    [
        new(FilterFacetValue.From(PlainString.From("business")), NonEmptyString.From(PlainString.From("أعمال وخدمات استشارية وإدارية")), NonEmptyString.From(PlainString.From("Business, consulting & administrative services"))),
        new(FilterFacetValue.From(PlainString.From("development")), NonEmptyString.From(PlainString.From("برمجة وتطوير المواقع والتطبيقات")), NonEmptyString.From(PlainString.From("Programming, websites & app development"))),
        new(FilterFacetValue.From(PlainString.From("ai-machine-learning")), NonEmptyString.From(PlainString.From("ذكاء اصطناعي وتعلم الآلة")), NonEmptyString.From(PlainString.From("AI & machine learning"))),
        new(FilterFacetValue.From(PlainString.From("engineering-architecture")), NonEmptyString.From(PlainString.From("هندسة وعمارة")), NonEmptyString.From(PlainString.From("Engineering & architecture"))),
        new(FilterFacetValue.From(PlainString.From("design")), NonEmptyString.From(PlainString.From("تصميم وأعمال فنية وإبداعية")), NonEmptyString.From(PlainString.From("Design, art & creative work"))),
        new(FilterFacetValue.From(PlainString.From("marketing")), NonEmptyString.From(PlainString.From("تسويق إلكتروني ومبيعات")), NonEmptyString.From(PlainString.From("Digital marketing & sales"))),
        new(FilterFacetValue.From(PlainString.From("writing-translation")), NonEmptyString.From(PlainString.From("كتابة وترجمة ولغات")), NonEmptyString.From(PlainString.From("Writing, translation & languages"))),
        new(FilterFacetValue.From(PlainString.From("support")), NonEmptyString.From(PlainString.From("دعم ومساندة")), NonEmptyString.From(PlainString.From("Support & assistance"))),
        new(FilterFacetValue.From(PlainString.From("training")), NonEmptyString.From(PlainString.From("تدريب وتعليم")), NonEmptyString.From(PlainString.From("Training & education"))),
    ];

    /// <summary>The slug set a filter builder validates a chosen <c>category</c> value against.</summary>
    public static IReadOnlySet<FilterFacetValue> CategorySlugs { get; } =
        new HashSet<FilterFacetValue>(CategoryFacets.Select(f => f.Slug), OrdinalIgnoreCaseFacetValueComparer.Instance);

    private sealed class OrdinalIgnoreCaseFacetValueComparer : IEqualityComparer<FilterFacetValue>
    {
        public static OrdinalIgnoreCaseFacetValueComparer Instance { get; } = new();
        // boundary: IEqualityComparer<FilterFacetValue>.Equals - signature mandated by the interface.
        public bool Equals(FilterFacetValue x, FilterFacetValue y) =>
            string.Equals(x.Primitive.Value, y.Primitive.Value, StringComparison.OrdinalIgnoreCase);
        int IEqualityComparer<FilterFacetValue>.GetHashCode(FilterFacetValue obj) =>
            StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Primitive.Value);
    }

    /// <summary>
    /// The typed facet vocabulary the shared FilterModal renders for this source: one MultiChoice of
    /// the nine slugs, captioned with the site's own sidebar heading.
    /// </summary>
    public static IReadOnlyList<FilterFacetSpec> FacetSpecs { get; } =
    [
        new(
            CategoryParam,
            FilterFacetKind.MultiChoice,
            NonEmptyString.From(PlainString.From("التصنيفات")),
            [.. CategoryFacets.Select(f => new FilterFacetOption(f.Slug, f.LabelAr, f.LabelEn))]),
    ];

    /// <summary>
    /// True only for the canonical typed shape: at most one <c>category=</c> segment whose every
    /// comma-separated slug is known, optionally followed by one <c>sort=latest</c> segment, with no
    /// leading <c>?</c> (the app's own stored canonical form), no empty segments and no other keys.
    /// Everything else — legacy presets, free text, odd encodings — must stay on the echo path.
    /// </summary>
    public static PlainBool IsCanonicalTypedQuery(QueryString? rawQuery) =>
        PlainBool.From(TryParseTyped(rawQuery) is not null);

    /// <summary>
    /// Parses the canonical typed shape into the facet-selection form ({category:[slugs...],
    /// [sort:[latest]]}); returns null for anything that is not exactly that shape, so the caller
    /// falls through to the byte-identical legacy echo parse.
    /// </summary>
    public static IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>>? TryParseTyped(QueryString? queryParams)
    {
        var raw = queryParams?.Primitive.Value.Trim() ?? string.Empty;
        if (raw.Length == 0 || raw[0] is '?' or '&')
        {
            // Empty is the echo's "nothing to build"; a leading ?/& marks a hand-typed legacy string.
            return raw.Length == 0 ? new Dictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>>() : null;
        }

        var segments = raw.Split('&');
        List<FilterFacetValue>? categories = null;
        List<FilterFacetValue>? sorts = null;

        foreach (var segment in segments)
        {
            var separator = segment.IndexOf('=');
            if (separator <= 0)
            {
                return null; // keyless or "=weird" segments are legacy
            }

            var key = segment[..separator];
            var value = segment[(separator + 1)..];
            if (value.Length == 0)
            {
                return null; // empty values are legacy
            }

            if (key.Equals(CategoryParam.Primitive.Value, StringComparison.Ordinal))
            {
                if (categories is not null)
                {
                    return null; // duplicate category segments are legacy
                }

                var slugs = value.Split(',');
                var parsedSlugs = new List<FilterFacetValue>(slugs.Length);
                foreach (var slug in slugs)
                {
                    if (!FilterFacetValue.TryFrom(PlainString.From(slug), out var facetValue)
                        || !CategorySlugs.Contains(facetValue))
                    {
                        return null; // unknown slugs stay legacy free text
                    }

                    parsedSlugs.Add(facetValue);
                }

                categories = parsedSlugs;
            }
            else if (key.Equals(SortParam.Primitive.Value, StringComparison.Ordinal))
            {
                if (sorts is not null || !value.Equals(SortLatest.Primitive.Value, StringComparison.Ordinal))
                {
                    return null; // only sort=latest is typed
                }

                sorts = [SortLatest];
            }
            else
            {
                return null; // any other key (sub_category, skills, ...) is legacy
            }
        }

        if (categories is null && sorts is null)
        {
            return null; // a bare unknown-shaped string is legacy, not an empty selection
        }

        var result = new Dictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>>();
        if (categories is not null)
        {
            result[CategoryParam] = categories;
        }

        if (sorts is not null)
        {
            result[SortParam] = sorts;
        }

        return result;
    }

    /// <summary>
    /// Builds the canonical typed query from a selection: <c>category=&lt;comma-joined&gt;</c> then
    /// <c>sort=latest</c> when present; an empty selection builds the empty string (= all projects).
    /// Returns false when the selection carries any key outside the typed vocabulary (an echo-shaped
    /// dict from a legacy parse), so the caller keeps byte-echoing it.
    /// </summary>
    // boundary: Try* pattern with out parameter.
    public static bool TryBuildTyped(
        IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> selections,
        out QueryString query)
    {
        query = QueryString.Empty;
        var hasCategory = false;
        var parts = new List<string>();

        foreach (var (key, values) in selections)
        {
            if (key == CategoryParam)
            {
                if (hasCategory)
                {
                    return false;
                }

                hasCategory = true;
                if (values.Count > 0)
                {
                    parts.Add($"{CategoryParam.Primitive.Value}={string.Join(",", values.Select(v => v.Primitive.Value))}");
                }
            }
            else if (key == SortParam)
            {
                if (values.Count == 0)
                {
                    continue;
                }

                if (values.Count > 1 || values[0] != SortLatest)
                {
                    return false;
                }

                parts.Add($"{SortParam.Primitive.Value}={SortLatest.Primitive.Value}");
            }
            else
            {
                return false; // echo-shaped or foreign keys: not ours to rebuild
            }
        }

        query = QueryString.From(PlainString.From(string.Join("&", parts)));
        return true;
    }
}

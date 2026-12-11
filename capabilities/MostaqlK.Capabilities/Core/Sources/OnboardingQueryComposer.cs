using MostaqlK.Types.Brands;

namespace MostaqlK.Core.Sources;

/// <summary>
/// Turns the onboarding wizard's shared interest selection into each platform's own
/// <c>QueryParams</c> string — pure, headless-testable glue between the picker and the
/// descriptors. The UI hands only the slug list; every grammar decision stays module-side
/// (contract §8): the subset is taken from the descriptor's own facet options and serialized
/// by <see cref="ISourceDescriptor.BuildQueryFromFacets"/>. An empty selection (or a source
/// with no matching facet/vocabulary) composes the empty string = the unfiltered default listing.
/// </summary>
public static class OnboardingQueryComposer
{
    public static QueryString BuildQueryFor(ISourceDescriptor descriptor, IReadOnlyList<FilterFacetValue> selectedInterests)
    {
        if (selectedInterests.Count == 0)
        {
            return QueryString.Empty;
        }

        var facet = descriptor.FilterFacets.FirstOrDefault(f =>
            f.Kind == FilterFacetKind.MultiChoice && f.Options.Count > 0);
        if (facet is null)
        {
            return QueryString.Empty;
        }

        var selectedSet = new HashSet<string>(
            selectedInterests.Select(static s => s.ToString()),
            StringComparer.OrdinalIgnoreCase);

        var subset = facet.Options
            .Where(o => selectedSet.Contains(o.Value.ToString()))
            .Select(o => o.Value)
            .ToList();
        if (subset.Count == 0)
        {
            return QueryString.Empty;
        }

        var selection = new Dictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> { [facet.Key] = subset };
        return descriptor.BuildQueryFromFacets(selection);
    }
}

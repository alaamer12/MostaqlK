using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Components;

/// <summary>
/// Pure decision for the dashboard <c>?source=</c> query parameter: resolves the raw
/// parameter against the <see cref="SourceRegistry"/> without touching component or
/// shell state. The component applies the returned outcome.
/// </summary>
public static class DashboardSourceParameter
{
    /// <summary>
    /// Parses <paramref name="parameter"/> into a <see cref="DashboardSourceParameterResult"/>.
    /// A missing parameter inherits the shell source (<see cref="DashboardSourceParameterResult.UseShellSource"/>);
    /// a blank or <c>"all"</c> value clears the source; a registered id resolves; anything else is invalid.
    /// </summary>
    public static DashboardSourceParameterResult Parse(string? parameter, SourceRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        if (string.IsNullOrWhiteSpace(parameter) || parameter.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            return new DashboardSourceParameterResult(null, UseShellSource: parameter is null, null, null);
        }

        if (SourceId.TryFrom(PlainString.From(parameter.Trim()), out var sourceId) && registry.Contains(sourceId).Value)
        {
            return new DashboardSourceParameterResult(sourceId, UseShellSource: false, null, null);
        }

        return new DashboardSourceParameterResult(
            null,
            UseShellSource: false,
            $"Unknown source '{parameter.Trim()}'.",
            "analytics.invalid_source");
    }
}

/// <summary>Outcome of <see cref="DashboardSourceParameter.Parse"/>.</summary>
/// <param name="Source">The resolved source, or <see langword="null"/> when cleared or invalid.</param>
/// <param name="UseShellSource">When <see langword="true"/>, the component keeps the shell's current source.</param>
/// <param name="Error">User-facing error text for the invalid outcome; otherwise <see langword="null"/>.</param>
/// <param name="ErrorCode">Stable error code for the invalid outcome; otherwise <see langword="null"/>.</param>
public sealed record DashboardSourceParameterResult(
    SourceId? Source,
    bool UseShellSource,
    string? Error,
    string? ErrorCode);

/// <summary>
/// Pure builder for the dashboard page's query-string values. Produces the exact
/// dictionary <c>NavigationManager.GetUriWithQueryParameters</c> consumes; navigation
/// itself stays in the component.
/// </summary>
public static class DashboardUrlBuilder
{
    /// <summary>
    /// Builds the query values for the active dashboard scope: source, date range, cohort,
    /// and every non-default page filter.
    /// </summary>
    public static Dictionary<string, object?> QueryValues(
        SourceId? source,
        UtcTimestamp? fromUtc,
        UtcTimestamp? toUtc,
        AnalyticsCohort cohort,
        IReadOnlyDictionary<FilterKey, NonEmptyString> filters)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["source"] = source?.ToString(),
            ["from"] = fromUtc?.Primitive.Value,
            ["to"] = toUtc?.Primitive.Value,
            ["cohort"] = cohort == AnalyticsCohort.All ? null : cohort.ToWire().Value
        };
        foreach (var filter in filters.Where(f => !IsDefaultFilter(f.Key, f.Value)))
        {
            values[filter.Key.ToString()] = filter.Value.Value;
        }

        return values;
    }

    /// <summary>Whether a page filter carries no effective value and must not reach the URL.</summary>
    public static bool IsDefaultFilter(FilterKey key, NonEmptyString value) =>
        (key == FilterKey.Skill || key == FilterKey.OwnerKey) && string.IsNullOrWhiteSpace(value.Value);
}

/// <summary>
/// Maps service-supplied insight text to the admin page that owns the detail view.
/// The keyword matching is the shipped contract; it is intentionally literal.
/// </summary>
public static class InsightRouteResolver
{
    /// <summary>Resolves the target <see cref="AdminPageKey"/> for <paramref name="insight"/>, or <see langword="null"/>.</summary>
    public static AdminPageKey? Resolve(NonEmptyString insight)
    {
        if (insight.Value.Contains("parser", StringComparison.OrdinalIgnoreCase) || insight.Value.Contains("drift", StringComparison.OrdinalIgnoreCase)
            || insight.Value.Contains("pipeline", StringComparison.OrdinalIgnoreCase) || insight.Value.Contains("queue", StringComparison.OrdinalIgnoreCase))
        {
            return AdminPageKey.Telemetry;
        }

        if (insight.Value.Contains("anomaly", StringComparison.OrdinalIgnoreCase) || insight.Value.Contains("timing", StringComparison.OrdinalIgnoreCase)
            || insight.Value.Contains("volume", StringComparison.OrdinalIgnoreCase) || insight.Value.Contains("heatmap", StringComparison.OrdinalIgnoreCase))
        {
            return AdminPageKey.Timing;
        }

        return insight.Value.Contains("storage", StringComparison.OrdinalIgnoreCase) || insight.Value.Contains("disk", StringComparison.OrdinalIgnoreCase)
            ? AdminPageKey.Settings
            : null;
    }
}

using MostaqlK.Admin.Components;
using MostaqlK.Core.Sources;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using Xunit;
using Xunit.v3;

namespace MostaqlK.Admin.Tests;

public sealed class DashboardPageHelpersTests
{
    private static readonly SourceRegistry Registry = new([MostaqlSource.Instance]);

    private static NonEmptyString Insight(string text) => NonEmptyString.From(PlainString.From(text));

    [Fact]
    public void Source_parameter_missing_inherits_the_shell_source()
    {
        var result = DashboardSourceParameter.Parse(null, Registry);

        Assert.True(result.UseShellSource);
        Assert.Null(result.Source);
        Assert.Null(result.Error);
        Assert.Null(result.ErrorCode);
    }

    [Theory]
    [InlineData("all")]
    [InlineData("ALL")]
    [InlineData("  ")]
    public void Source_parameter_blank_or_all_clears_the_source(string parameter)
    {
        var result = DashboardSourceParameter.Parse(parameter, Registry);

        Assert.False(result.UseShellSource);
        Assert.Null(result.Source);
        Assert.Null(result.Error);
        Assert.Null(result.ErrorCode);
    }

    [Fact]
    public void Source_parameter_registered_id_resolves()
    {
        var result = DashboardSourceParameter.Parse("  mostaql  ", Registry);

        Assert.False(result.UseShellSource);
        Assert.Equal(SourceId.Mostaql, result.Source);
        Assert.Null(result.Error);
    }

    [Fact]
    public void Source_parameter_valid_but_unregistered_id_is_invalid()
    {
        var result = DashboardSourceParameter.Parse("nafezly", new SourceRegistry([]));

        Assert.False(result.UseShellSource);
        Assert.Null(result.Source);
        Assert.Equal("Unknown source 'nafezly'.", result.Error);
        Assert.Equal("analytics.invalid_source", result.ErrorCode);
    }

    [Fact]
    public void Source_parameter_unknown_value_reports_the_trimmed_text()
    {
        var result = DashboardSourceParameter.Parse(" bogus ", Registry);

        Assert.Equal("Unknown source 'bogus'.", result.Error);
        Assert.Equal("analytics.invalid_source", result.ErrorCode);
    }

    [Fact]
    public void Url_values_carry_the_full_scope_and_skip_default_filters()
    {
        var from = UtcTimestamp.From(UtcInstant.From(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero)));
        var to = UtcTimestamp.From(UtcInstant.From(new DateTimeOffset(2026, 2, 3, 4, 5, 6, TimeSpan.Zero)));
        var filters = new Dictionary<FilterKey, NonEmptyString>
        {
            [FilterKey.Skill] = NonEmptyString.From(PlainString.From("design")),
            [FilterKey.Status] = NonEmptyString.From(PlainString.From("open")),
        };

        var values = DashboardUrlBuilder.QueryValues(SourceId.Mostaql, from, to, AnalyticsCohort.Observed14, filters);

        Assert.Equal("mostaql", values["source"]);
        Assert.Equal(from.Primitive.Value, values["from"]);
        Assert.Equal(to.Primitive.Value, values["to"]);
        Assert.Equal("observed14", values["cohort"]);
        Assert.Equal("design", values["skill"]);
        Assert.Equal("open", values["status"]);
    }

    [Fact]
    public void Url_values_null_scope_and_all_cohort_serialize_as_null_entries()
    {
        var values = DashboardUrlBuilder.QueryValues(null, null, null, AnalyticsCohort.All, new Dictionary<FilterKey, NonEmptyString>());

        Assert.Null(values["source"]);
        Assert.Null(values["from"]);
        Assert.Null(values["to"]);
        Assert.Null(values["cohort"]);
        Assert.Equal(4, values.Count);
    }

    [Theory]
    [InlineData("Skill", true)]
    [InlineData("OwnerKey", true)]
    [InlineData("Status", false)]
    public void Default_filter_detection_matches_the_url_contract(string keyName, bool expected)
    {
        var key = keyName switch
        {
            "Skill" => FilterKey.Skill,
            "OwnerKey" => FilterKey.OwnerKey,
            _ => FilterKey.Status,
        };

        // NonEmptyString rejects blank input, so the only valueless instance is default(T).
        Assert.Equal(expected, DashboardUrlBuilder.IsDefaultFilter(key, default));
        Assert.False(DashboardUrlBuilder.IsDefaultFilter(key, NonEmptyString.From(PlainString.From("x"))));
    }

    [Theory]
    [InlineData("Parser backlog grew", "telemetry")]
    [InlineData("schema drift detected", "telemetry")]
    [InlineData("pipeline stalled", "telemetry")]
    [InlineData("queue depth high", "telemetry")]
    [InlineData("timing anomaly spotted", "timing")]
    [InlineData("volume heatmap shift", "timing")]
    [InlineData("storage nearly full", "settings")]
    [InlineData("disk usage warning", "settings")]
    public void Insight_route_maps_known_keywords(string text, string expected)
    {
        Assert.Equal(expected, InsightRouteResolver.Resolve(Insight(text))?.ToString());
    }

    [Fact]
    public void Insight_route_returns_null_for_unrecognized_text()
    {
        Assert.Null(InsightRouteResolver.Resolve(Insight("everything looks fine")));
    }
}

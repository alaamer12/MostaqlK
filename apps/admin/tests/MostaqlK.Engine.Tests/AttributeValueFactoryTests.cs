using MostaqlK.Models;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Unit coverage for <see cref="ScrapedAttributeValueFactory"/> (ADR-0022): the
/// meta-tag filter, key sanitization/dedupe, and the canonical-field exclusion
/// that keeps the attribute layer limited to facts without a dedicated column.
/// </summary>
public sealed class AttributeValueFactoryTests
{
    [Fact]
    public void FromMetaTags_keeps_social_and_descriptive_tags_only()
    {
        var attributes = ScrapedAttributeValueFactory.FromMetaTags(
        [
            ("og:title", "A title"),
            ("twitter:card", "summary"),
            ("description", "A description"),
            ("author", "A site"),
            ("viewport", "width=device-width"),
            ("X-UA-Compatible", "IE=edge"),
            ("og:empty", "   "),
            ("", "no key"),
        ]);

        Assert.Equal(4, attributes.Count);
        Assert.All(attributes, a => Assert.Equal(AttributeSectionKind.Meta, a.Section));
        Assert.Contains(attributes, a => a.Key == Key("meta_og_title"));
        Assert.Contains(attributes, a => a.Key == Key("meta_twitter_card"));
        Assert.Contains(attributes, a => a.Key == Key("meta_description"));
        Assert.Contains(attributes, a => a.Key == Key("meta_author"));
        Assert.DoesNotContain(attributes, a => a.Key.ToString().Contains("viewport", StringComparison.Ordinal));
    }

    [Fact]
    public void FromMetaTags_sanitizes_colons_and_dedupes_repeated_keys()
    {
        var attributes = ScrapedAttributeValueFactory.FromMetaTags(
        [
            ("og:title", "first"),
            ("og:title", "second"),
            ("OG:URL", UrlFixtureGenerator.ExampleInvalidUrl),
        ]);

        // property= and name= forms of the same tag collapse to one row.
        Assert.Equal(2, attributes.Count);
        var title = Assert.Single(attributes, a => a.Key == Key("meta_og_title"));
        Assert.Equal("first", title.RawValue?.Value);
        Assert.Contains(attributes, a => a.Key == Key("meta_og_url"));
        Assert.All(attributes, a => Assert.True(AttributeKey.TryFrom(a.Key.AsPlain(), out _)));
    }

    [Fact]
    public void FromFieldProvenance_excludes_canonical_fields_and_nulls()
    {
        var fields = new Dictionary<FieldKey, FieldResolution>
        {
            [FieldKey.From(PlainString.From("budget"))] = Resolved("$50"),
            [FieldKey.From(PlainString.From("client_country"))] = Resolved("Saudi Arabia"),
            [FieldKey.From(PlainString.From("bid_count"))] = Resolved("3"),
            [FieldKey.From(PlainString.From("open_projects_count"))] = Resolved("7"),
            [FieldKey.From(PlainString.From("unresolved_field"))] = new FieldResolution(
                null, ExtractionPath.Unknown, UnitIntervalDouble.Zero),
        };

        var attributes = ScrapedAttributeValueFactory.FromFieldProvenance(fields);

        Assert.Equal(2, attributes.Count);
        Assert.Contains(attributes, a =>
            a.Key == Key("client_country")
            && a.Section == AttributeSectionKind.Detail);
        var count = Assert.Single(attributes, a => a.Key == Key("bid_count"));
        Assert.Equal(AttributeValueKind.Count, count.ValueKind);
        Assert.DoesNotContain(attributes, a =>
            a.Key == Key("budget") || a.Key == Key("unresolved_field") || a.Key == Key("open_projects_count"));
    }

    private static AttributeKey Key(string wire) => AttributeKey.From(PlainString.From(wire));

    private static FieldResolution Resolved(string value) => new(
        PlainString.From(value),
        ExtractionPath.Structural,
        UnitIntervalDouble.One);
}

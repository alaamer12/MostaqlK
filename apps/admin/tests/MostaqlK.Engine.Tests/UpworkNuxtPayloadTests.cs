using MostaqlK.Models;
using MostaqlK.Sources.Upwork;
using MostaqlK.Sources.Upwork.Parsing;
using MostaqlK.TestSupport.Fixtures;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// v15 attribute-layer proof for the Upwork Nuxt payload path (ADR-0022): the
/// embedded <c>__NUXT_DATA__</c> devalue graph must resolve into canonical
/// <see cref="ProjectDetails"/> fields plus typed attribute rows — budget,
/// engagement, client-activity, segmentation, and qualification facts — while
/// absent payload members stay absent rather than guessed.
/// </summary>
public sealed class UpworkNuxtPayloadTests
{
    private static readonly SiteProjectId FixtureProjectId =
        SiteProjectId.From(PlainLong.From(1L));

    private static ProjectDetails ParseFixture()
    {
        var html = SourceFixture.LoadHtml("upwork/nuxt_jobdetails_min.html");
        return UpworkDetailParser.Parse(FixtureProjectId, PlainString.From(html));
    }

    [Fact]
    public void Nuxt_payload_maps_canonical_fields()
    {
        var details = ParseFixture();

        Assert.Equal(EnrichmentStatus.Enriched, details.EnrichmentStatus);
        Assert.Equal("Fixed Price Test Job", details.Title.Primitive.Value);
        Assert.Equal("Job description text.", details.Description.Value);
        Assert.Equal("$500 USD", details.Budget?.Primitive.Value);
        Assert.Equal("Fixed-price", details.ProjectType?.Primitive.Value);
        Assert.Equal("Open", details.ProjectStatus?.Primitive.Value);
        Assert.Equal(84, details.DeliveryDays?.Primitive.Value);
        Assert.Equal(5, details.ProposalCount.Primitive.Value);
        Assert.Equal("2026-12-20", details.PublishTimeText.Value);
        // The payload's seo.url is passed through verbatim; assert on the path tail so
        // the test file carries no live-host URL literal (TestDataLiteralGate).
        Assert.EndsWith("/freelance-jobs/apply/x_~0200000000000000001/",
            details.Url.Primitive.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void Nuxt_payload_builds_owner_from_buyer_block()
    {
        var details = ParseFixture();

        // ADR-0023: company.name is null → identity is honestly 'anonymous';
        // the display layer renders the localized label, never a fabrication.
        Assert.True(details.Owner.Name.IsNullOrWhiteSpace);
        Assert.Equal(ClientIdentityState.Anonymous, details.ClientIdentityState);
        Assert.Equal(4.8, details.Owner.Rating?.Primitive.Value);
        Assert.Equal(10, details.Owner.CompletedProjectsCount?.Value);
        Assert.Equal("2024-10-08", details.Owner.RegisteredAt?.Value);
        Assert.Equal("Cairo, Egypt", details.ClientMeta?.Primitive.Value);

        var totalSpent = Assert.Single(details.Owner.Attributes,
            a => a.Key == AttributeKey.From(PlainString.From("total_spent")));
        Assert.Equal("95.50", totalSpent.NormalizedValue?.Value);
        Assert.Equal(AttributeSectionKind.Client, totalSpent.Section);
        Assert.Contains(details.Owner.Attributes,
            a => a.Key == AttributeKey.From(PlainString.From("payment_method_verified")));
    }

    [Fact]
    public void Nuxt_payload_emits_typed_project_attributes()
    {
        var details = ParseFixture();

        string Raw(string key) => Assert.Single(details.Attributes,
            a => a.Key == AttributeKey.From(PlainString.From(key))).RawValue?.Value ?? string.Empty;

        Assert.Equal("500", Raw("budget_amount"));
        Assert.Equal("USD", Raw("budget_currency"));
        Assert.Equal("NOT_PROVIDED", Raw("hourly_budget_type"));
        Assert.Equal("12", Raw("engagement_duration_weeks"));
        Assert.Equal("Web Development", Raw("category"));
        Assert.Equal("5", Raw("total_applicants"));
        Assert.Equal("Fixed-price project · PROJECT_TYPE · FIXED_PRICE", Raw("segmentation"));
        Assert.Equal("20", Raw("min_hours_per_week"));

        Assert.All(details.Attributes, a =>
            Assert.True(AttributeKey.TryFrom(a.Key.AsPlain(), out _)));
        Assert.Contains(details.Attributes,
            a => a.Section == AttributeSectionKind.Meta);
    }

    [Fact]
    public void Payload_less_page_falls_back_to_dom_and_enriches_honestly()
    {
        // A page without __NUXT_DATA__ takes the DOM heuristic path. Under
        // ADR-0023 the shape-consistent contract no longer requires
        // delivery_days: absent budget text is 'unset', absent duration is
        // 'unset', and an empty client card is 'anonymous' — so the row is an
        // honest Enriched with polymorphic shapes instead of a fabricated
        // Failed downgrade.
        var html = "<html><head><title>x</title></head><body><h1>Only Title</h1></body></html>";
        var details = UpworkDetailParser.Parse(FixtureProjectId, PlainString.From(html));

        Assert.Equal(EnrichmentStatus.Enriched, details.EnrichmentStatus);
        Assert.NotNull(details.EnrichedAt);
        Assert.Equal(BudgetShapeKind.Unset, details.BudgetShape);
        Assert.Null(details.Budget);
        Assert.Null(details.BudgetCurrency);
        Assert.Equal(DurationShapeKind.Unset, details.DurationShape);
        Assert.Equal(ClientIdentityState.Anonymous, details.ClientIdentityState);
    }
}

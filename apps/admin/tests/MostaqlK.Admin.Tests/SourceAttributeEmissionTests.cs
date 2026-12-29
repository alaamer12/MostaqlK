using System.Net;
using System.Text;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.TestSupport.Fixtures;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Tests;

/// <summary>
/// v15 attribute-layer emission proof (ADR-0022): the real fetch → parse path over
/// captured fixture HTML must populate <see cref="ProjectDetails.Attributes"/> with
/// validated <see cref="ScrapedAttributeValue"/> rows — meta-tag facts land in the
/// <see cref="AttributeSectionKind.Meta"/> section, page-chrome tags
/// (<c>viewport</c>, <c>X-UA-Compatible</c>) are filtered out, and every emitted key
/// satisfies the <see cref="AttributeKey"/> alphabet.
/// </summary>
public sealed class SourceAttributeEmissionTests
{
    private static readonly SiteProjectId NafezlyFixtureProjectId = SiteProjectId.From(PlainLong.From(56540));
    private static readonly SiteProjectId MostaqlFixtureProjectId = SiteProjectId.From(PlainLong.From(1271465));

    [Fact]
    public async Task Nafezly_fixture_enrichment_emits_meta_attributes()
    {
        using var fetcher = new NafezlyFetcher(
            new FixtureHttpPolicyFactory(SourceFixture.LoadHtml("nafezly/detail-open.html")),
            new CookieJarProvider([NafezlySource.Instance]),
            ReadyReadiness());
        var enrichment = new NafezlyEnrichment(fetcher);

        var result = await enrichment.EnrichAsync(
            new SourceProjectId(NafezlySource.Instance.Id, NafezlyFixtureProjectId), CancellationToken.None);

        Assert.True(result.IsOk.Value, result.IsError.Value ? result.Error.ToString() : "<none>");
        AssertAttributes(result.Value.Attributes);
        Assert.Contains(result.Value.Attributes, a =>
            a.Section == AttributeSectionKind.Meta
            && a.Key == AttributeKey.From(PlainString.From("meta_og_title"))
            && a.RawValue is not null);
        Assert.Contains(result.Value.Attributes, a =>
            a.Section == AttributeSectionKind.Meta && a.Key == AttributeKey.From(PlainString.From("meta_twitter_card")));
    }

    [Fact]
    public async Task Mostaql_fixture_enrichment_emits_meta_attributes_and_filters_chrome()
    {
        using var fetcher = new MostaqlFetcher(
            new FixtureHttpPolicyFactory(SourceFixture.LoadHtml("mostaql/detail_anon_1271465.html")),
            new CookieJarProvider([MostaqlSource.Instance]),
            ReadyReadiness());
        var enrichment = new MostaqlEnrichment(fetcher);

        var result = await enrichment.EnrichAsync(
            new SourceProjectId(MostaqlSource.Instance.Id, MostaqlFixtureProjectId), CancellationToken.None);

        Assert.True(result.IsOk.Value, result.IsError.Value ? result.Error.ToString() : "<none>");
        AssertAttributes(result.Value.Attributes);
        Assert.Contains(result.Value.Attributes, a =>
            a.Section == AttributeSectionKind.Meta && a.Key == AttributeKey.From(PlainString.From("meta_og_title")));
        Assert.Contains(result.Value.Attributes, a =>
            a.Section == AttributeSectionKind.Meta && a.Key == AttributeKey.From(PlainString.From("meta_description")));

        // The fixture deliberately carries viewport/X-UA-Compatible as negative
        // controls — page plumbing must never become a project attribute.
        Assert.DoesNotContain(result.Value.Attributes, a =>
            a.Key.ToString().Contains("viewport", StringComparison.Ordinal)
            || a.Key.ToString().Contains("x_ua", StringComparison.Ordinal));
    }

    private static void AssertAttributes(IReadOnlyList<ScrapedAttributeValue> attributes)
    {
        Assert.NotEmpty(attributes);
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var attribute in attributes)
        {
            Assert.True(AttributeKey.TryFrom(attribute.Key.AsPlain(), out _),
                $"emitted attribute key failed brand validation: {attribute.Key}");
            Assert.True(Enum.IsDefined(attribute.Section), $"undefined section: {attribute.Section}");
            Assert.True(Enum.IsDefined(attribute.ValueKind), $"undefined value kind: {attribute.ValueKind}");
            Assert.True(attribute.Ordinal.Value >= 0, "negative ordinal");
            Assert.True(
                attribute.RawValue is not null || attribute.NormalizedValue is not null,
                $"attribute {attribute.Key} carries neither raw nor normalized value");
            Assert.True(seenKeys.Add($"{attribute.Key}|{attribute.Ordinal}"),
                $"duplicate attribute key+ordinal: {attribute.Key}#{attribute.Ordinal}");
        }
    }

    private static SourceReadiness ReadyReadiness()
    {
        var readiness = new SourceReadiness();
        readiness.Initialize(() => Task.CompletedTask);
        return readiness;
    }

    /// <summary>
    /// <see cref="IHttpClientPolicyFactory"/> whose clients answer every request
    /// with the supplied fixture HTML — the socket is the only fake in the chain.
    /// </summary>
    private sealed class FixtureHttpPolicyFactory(string html) : IHttpClientPolicyFactory
    {
        public HttpClient Create(ISourceDescriptor descriptor, SourceHttpClientOptions options) =>
            new(new FixtureHandler(html));

        private sealed class FixtureHandler(string html) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken) =>
                Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = request,
                    Content = new StringContent(html, Encoding.UTF8, "text/html"),
                });
        }
    }
}

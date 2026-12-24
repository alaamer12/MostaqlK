using MostaqlK.Admin.Api.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using Xunit;

namespace MostaqlK.Admin.Tests;

/// <summary>
/// SavedQueryCanonicalizer contract: cosmetic drift (param order, key case, boolean literal
/// case, percent-encoding spelling, +/-vs/%20, leading '?', full-URL vs bare query) must
/// collapse to ONE canonical form and ONE dedup hash; hostile shapes must problem-out
/// before any fetch is ever attempted (SSRF guard included). URLs are composed from source
/// descriptors — scheme/host literals live in TestSupport or BCL constants, never inline
/// (test-data ratchet + live-lane gate).
/// </summary>
public sealed class SavedQueryCanonicalizerTests
{
    private static readonly SourceRegistry Registry =
        new([MostaqlSource.Instance, NafezlySource.Instance]);

    private static string ProjectsUrl(ISourceDescriptor source, string query) =>
        new UriBuilder(Uri.UriSchemeHttps, source.Domain.ToString(), -1, "/projects")
        {
            Query = query,
        }.ToString();

    private static bool Try(string? text, string? sourceId, out SavedQueryInput input) =>
        SavedQueryCanonicalizer.TryCanonicalize(text, sourceId, Registry, out input, out _);

    [Fact]
    public void BareQuery_WithSourceId_Canonicalizes()
    {
        Assert.True(Try("category=development&sort=latest", "mostaql", out var input));
        Assert.Equal("mostaql", input.Source.ToString());
        Assert.Equal("category=development&sort=latest", input.CanonicalQuery);
        Assert.False(string.IsNullOrEmpty(input.QueryHash));
    }

    [Fact]
    public void ParamOrder_DoesNotChangeCanonicalOrHash()
    {
        Assert.True(Try("b=2&a=1", "mostaql", out var first));
        Assert.True(Try("a=1&b=2", "mostaql", out var second));
        Assert.Equal(first.CanonicalQuery, second.CanonicalQuery);
        Assert.Equal(first.QueryHash, second.QueryHash);
        Assert.Equal("a=1&b=2", first.CanonicalQuery);
    }

    [Fact]
    public void KeyCase_AndBooleanLiteralCase_Fold()
    {
        Assert.True(Try("Sort=Latest&Flag=TRUE", "mostaql", out var input));
        Assert.Equal("flag=true&sort=Latest", input.CanonicalQuery);
    }

    [Fact]
    public void PercentEncoding_AndPlusSpace_Fold()
    {
        // %d8 vs %D8 (hex case), %20 vs + (space), and a decoded-then-reencoded UTF-8 slug.
        Assert.True(Try("q=a%20b&skill=%d8%aa", "mostaql", out var first));
        Assert.True(Try("q=a+b&skill=%D8%AA", "mostaql", out var second));
        Assert.Equal(first.CanonicalQuery, second.CanonicalQuery);
        Assert.Equal(first.QueryHash, second.QueryHash);
    }

    [Fact]
    public void LeadingQuestionMark_IsStripped()
    {
        Assert.True(Try("?category=design", "mostaql", out var input));
        Assert.Equal("category=design", input.CanonicalQuery);
    }

    [Fact]
    public void FullUrl_DerivesSource_AndQuery()
    {
        var url = ProjectsUrl(MostaqlSource.Instance,
            "category=engineering-architecture,marketing&duration=15-30&sort=latest");
        Assert.True(Try(url, sourceId: null, out var input));
        Assert.Equal("mostaql", input.Source.ToString());
        Assert.Equal("category=engineering-architecture%2Cmarketing&duration=15-30&sort=latest",
            input.CanonicalQuery);
    }

    [Fact]
    public void FullUrl_WithMatchingHint_Accepts()
    {
        Assert.True(Try(
            ProjectsUrl(NafezlySource.Instance, "category=design"), "nafezly", out var input));
        Assert.Equal("nafezly", input.Source.ToString());
    }

    [Fact]
    public void FullUrl_WithConflictingHint_Rejects()
    {
        Assert.False(Try(
            ProjectsUrl(MostaqlSource.Instance, "category=design"), "nafezly", out _));
    }

    [Fact]
    public void ForeignHost_RejectsBeforeAnyFetch()
    {
        Assert.False(Try($"{UrlFixtureGenerator.ExampleInvalidUrl}?x=1", null, out _));
        Assert.False(Try(
            $"{Uri.UriSchemeHttps}://{MostaqlSource.Instance.Domain}.attacker.example/projects?x=1",
            null, out _));
    }

    [Fact]
    public void BareQuery_WithoutSourceId_Rejects()
    {
        Assert.False(Try("category=design", null, out _));
        Assert.False(Try("category=design", "", out _));
    }

    [Fact]
    public void UnknownSourceId_Rejects()
    {
        Assert.False(Try("category=design", "freelancer", out _));
    }

    [Fact]
    public void Empty_AndOversize_Reject()
    {
        Assert.False(Try(null, "mostaql", out _));
        Assert.False(Try("   ", "mostaql", out _));
        Assert.False(Try(new string('a', SavedQueryCanonicalizer.MaxInputLength + 1), "mostaql", out _));
    }

    [Fact]
    public void UrlWithoutQuery_Rejects()
    {
        Assert.False(Try(
            $"{Uri.UriSchemeHttps}://{MostaqlSource.Instance.Domain}/projects", null, out _));
    }

    [Fact]
    public void NonHttpScheme_IsTreatedAsBareQuery_AndRejects()
    {
        // ftp://… is not an absolute http(s) URL — falls to the bare-query path where the
        // '://' inside the would-be key fails slug validation.
        Assert.False(Try($"ftp://{MostaqlSource.Instance.Domain}/x?a=b", "mostaql", out _));
    }

    [Fact]
    public void UrlShapedValues_AreUnrestricted()
    {
        // Values are the site's grammar — a URL-looking value is just data; the SSRF guard
        // lives at the host level (the fetch always targets the source's own domain).
        Assert.True(Try(ProjectsUrl(MostaqlSource.Instance,
            "next=https%3A%2F%2Fevil.example%2Fx"), null, out var input));
        Assert.Equal("mostaql", input.Source.ToString());
    }

    [Fact]
    public void RepeatedKeys_SortValues()
    {
        Assert.True(Try("tag=b&tag=a", "mostaql", out var input));
        Assert.Equal("tag=a&tag=b", input.CanonicalQuery);
    }

    [Fact]
    public void CommaValues_KeepInternalOrder()
    {
        // Deliberate: sorting inside a comma-list could break order-sensitive params we
        // don't know about — worst case is one redundant poll, never wrong results.
        Assert.True(Try("category=b,a", "mostaql", out var first));
        Assert.True(Try("category=a,b", "mostaql", out var second));
        Assert.False(string.Equals(first.QueryHash, second.QueryHash, StringComparison.Ordinal));
    }

    [Fact]
    public void Hash_IsSourceScoped()
    {
        Assert.True(Try("category=design", "mostaql", out var mostaql));
        Assert.True(Try("category=design", "nafezly", out var nafezly));
        Assert.False(string.Equals(mostaql.QueryHash, nafezly.QueryHash, StringComparison.Ordinal));
    }
}

using MostaqlK.Core.Parsing;
using MostaqlK.Core.Sources;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using Xunit;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Internal row ids are band + site id, so the per-source window is what keeps one source's rows
/// from landing on another's. The registry is the only place that can prove that before a database
/// is written to, so it is asserted here rather than left to the descriptor authors.
/// </summary>
public sealed class SourceIdWindowTests
{
    [Fact]
    public void Shipped_sources_own_disjoint_internal_id_windows()
    {
        var registry = new SourceRegistry([MostaqlSource.Instance, NafezlySource.Instance]);

        var mostaql = registry.ToInternalProjectId(new SourceProjectId(MostaqlSource.Instance.Id, SiteProjectId.From(PlainLong.From(900))));
        var nafezly = registry.ToInternalProjectId(new SourceProjectId(NafezlySource.Instance.Id, SiteProjectId.From(PlainLong.From(900))));

        Assert.Equal(900, mostaql.Primitive.Value);
        Assert.Equal(NafezlySource.Instance.InternalIdBand.Value + 900, nafezly.Primitive.Value);
        Assert.NotEqual(mostaql, nafezly);
    }

    [Fact]
    public void Overlapping_id_windows_are_rejected_when_the_source_is_registered()
    {
        var clash = new WindowedDescriptor(NafezlySource.Instance, band: 0, capacity: MostaqlSource.Instance.InternalIdCapacity.Value);

        var error = Assert.Throws<InvalidOperationException>(() => new SourceRegistry([MostaqlSource.Instance, clash]));
        Assert.Contains("overlapping internal id windows", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(-1, 1_000)]
    [InlineData(0, 0)]
    public void Invalid_id_windows_are_rejected_when_the_source_is_registered(long band, long capacity) // boundary: xUnit MemberData supplies raw literals
    {
        var invalid = new WindowedDescriptor(MostaqlSource.Instance, band, capacity);

        Assert.Throws<ArgumentOutOfRangeException>(() => new SourceRegistry([MostaqlSource.Instance, invalid]));
    }

    [Fact]
    public void Site_id_outside_the_source_window_is_refused_instead_of_wrapping()
    {
        var registry = new SourceRegistry([MostaqlSource.Instance, NafezlySource.Instance]);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            registry.ToInternalProjectId(new SourceProjectId(MostaqlSource.Instance.Id, SiteProjectId.From(PlainLong.From(MostaqlSource.Instance.InternalIdCapacity.Value)))));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            registry.ToInternalProjectId(new SourceProjectId(MostaqlSource.Instance.Id, SiteProjectId.From(PlainLong.From(-1)))));
    }

    [Fact]
    public void Nafezly_owner_id_folding_stays_inside_its_own_window()
    {
        var descriptor = NafezlySource.Instance;
        var capacity = descriptor.InternalIdCapacity.Value;

        Assert.True((capacity & (capacity - 1)) == 0, "The owner id space must be a power of two so a mask folds into it.");
        foreach (var name in new[] { "م. أحمد", "شركة النهلة", "", "x", string.Concat(Enumerable.Repeat("عميل", 400)) })
        {
            var folded = StableHash(name) & (capacity - 1);
            Assert.InRange(folded, 0, capacity - 1);
            Assert.InRange(descriptor.InternalIdBand.Value + folded, descriptor.InternalIdBand.Value, descriptor.InternalIdBand.Value + capacity - 1);
        }
    }

    /// <summary>The parser's name fold, kept in sync with <c>NafezlyDetailParser.StableHash</c>.</summary>
    private static long StableHash(string value)
    {
        long hash = 17;
        foreach (var character in value)
        {
            hash = hash * 31 + character;
        }

        return hash;
    }

    private sealed class WindowedDescriptor(ISourceDescriptor inner, long band, long capacity) : ISourceDescriptor
    {
        public SourceId Id => inner.Id;
        public NonEmptyString DisplayNameAr => inner.DisplayNameAr;
        public NonEmptyString DisplayNameLatin => inner.DisplayNameLatin;
        public DomainName Domain => inner.Domain;
        public NonEmptyString RailGlyph => inner.RailGlyph;
        public NonEmptyString RailIconImageName => inner.RailIconImageName;
        public NonEmptyString ToastBannerImageName => inner.ToastBannerImageName;
        public BrandTokenSet Brands => inner.Brands;
        public PollIntervalSeconds MinSafePollIntervalSeconds => inner.MinSafePollIntervalSeconds;
        public RateLimitRpm DefaultRequestsPerMinute => inner.DefaultRequestsPerMinute;
        public NonEmptyString CurrencySuffix => inner.CurrencySuffix;
        public NonEmptyString? OwnerFallbackMeta => inner.OwnerFallbackMeta;
        public SourceCapabilities Capabilities => inner.Capabilities;
        public ParseProfile Profile => inner.Profile;
        public SelectorMap Selectors => inner.Selectors;
        public IReadOnlyList<FieldSpec> SchemaMap => inner.SchemaMap;
        public SecretKey CookieSecretKey => inner.CookieSecretKey;
        public CookieName? SessionCookieName => inner.SessionCookieName;
        public SecretKey? LegacyCookieSecretKey => inner.LegacyCookieSecretKey;
        public NonEmptyString LegacyCookieEnvInlineVar => inner.LegacyCookieEnvInlineVar;
        public NonEmptyString LegacyCookieEnvFileVar => inner.LegacyCookieEnvFileVar;
        public NonEmptyString SettingsContainerId => inner.SettingsContainerId;
        public NonEmptyString UserAgent => inner.UserAgent;
        public NonEmptyString AcceptHeader => inner.AcceptHeader;
        public NonEmptyString AcceptLanguageHeader => inner.AcceptLanguageHeader;
        public NonNegativeLong InternalIdBand => NonNegativeLong.From(PlainLong.From(band));
        public PositiveLong InternalIdCapacity => PositiveLong.From(PlainLong.From(capacity));
        public IReadOnlyList<FilterFacetSpec> FilterFacets => inner.FilterFacets;
        public QueryString BuildQueryFromFacets(IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> selections) => inner.BuildQueryFromFacets(selections);
        public IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> ParseFacetSelection(QueryString? queryParams) => inner.ParseFacetSelection(queryParams);
        public HttpUrl BuildListingUrl(QueryString? queryParams) => inner.BuildListingUrl(queryParams);
        public ProjectUrl BuildProjectUrl(SiteProjectId siteProjectId) => inner.BuildProjectUrl(siteProjectId);
        public CanonicalProjectUrl BuildCanonicalProjectUrl(SiteProjectId siteProjectId, ProjectTitle title) => inner.BuildCanonicalProjectUrl(siteProjectId, title);
        public HttpUrl BuildAbsoluteUrl(PlainString pathOrUrl) => inner.BuildAbsoluteUrl(pathOrUrl);
        public PlainBool IsSameSiteUrl(HttpUrl url) => inner.IsSameSiteUrl(url);
    }
}

using MostaqlK.Types.Brands;

namespace MostaqlK.TestSupport.Generators;

/// <summary>
/// The test vocabulary for inert absolute URLs seeded into persistence rows and
/// fixture payloads. Every URL lives on the RFC 2606 <c>.invalid</c> TLD so it
/// can never resolve; tests assert on stored or projected values, never on
/// reachability. Distinct from <see cref="ProjectGenerator.CanonicalUrl"/>,
/// which produces real source-canonical links.
/// </summary>
public static class InertUrlGenerator
{
    /// <summary>Reserved non-resolving host (<c>example.invalid</c>).</summary>
    public const string Host = "example.invalid";

    /// <summary>Scheme and host with no path (<c>https://example.invalid</c>).</summary>
    public static string Root => $"https://{Host}";

    /// <summary>Inert project URL keyed by source and site project id.</summary>
    public static string Project(SourceId source, long siteProjectId) =>
        $"{Root}/{source}/{siteProjectId}";

    /// <summary>Inert URL keyed only by site project id (single-source seeds).</summary>
    public static string SiteProject(long siteProjectId) => $"{Root}/{siteProjectId}";

    /// <summary>Inert attachment URL for a site project id.</summary>
    public static string Asset(long siteProjectId, string extension = "pdf") =>
        $"{Root}/assets/{siteProjectId}.{extension}";

    /// <summary>Inert detail-page URL whose path carries the site project id.</summary>
    public static string DetailPage(long siteProjectId) => $"{Root}/projects/{siteProjectId}";
}

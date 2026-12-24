using MostaqlK.Core.Sources;

// This file IS the single central place for URL fixtures — S1075's demand.
// The http:// literals are deliberate: tests exercise insecure-URL rejection/upgrade.
#pragma warning disable S1075, S5332

namespace MostaqlK.TestSupport.Generators;

/// <summary>
/// The test vocabulary for URL-shaped inputs: named site addresses, redirect
/// targets, and canonical project paths. Values here are arbitrary-but-valid
/// fixtures — tests asserting rejection of a specific malformed URL keep that
/// malformed literal inline as the subject under test.
/// </summary>
public static class UrlFixtureGenerator
{
    public const string MostaqlBaseUrl = "https://mostaql.com";
    public const string MostaqlProjectsUrl = "https://mostaql.com/projects";
    public const string NafezlyProjectsUrl = "https://nafezly.com/projects";
    public const string MostaqlFileUrl = "https://mostaql.com/file/1";
    public const string MostaqlFileRedirectUrl = "https://mostaql.com/file/2";
    public const string HttpMostaqlFileUrl = "http://mostaql.com/file/1";
    public const string HttpMostaqlFileRedirectUrl = "http://mostaql.com/file/2";
    public const string MostaqlAttackerSubdomainUrl = "https://mostaql.com.attacker.example/brief.pdf";
    public const string LocalhostFileUrl = "https://localhost:1/file/1";
    public const string AttackerRedirectUrl = "https://attacker.example/stolen";
    public const string ExampleInvalidUrl = "https://example.invalid";
    public const string ExampleInvalidItemUrl = "https://example.invalid/item";
    public const string UpworkJobsUrl = "https://upwork.example.invalid/jobs";

    /// <summary>Listing start URL on the descriptor's own domain.</summary>
    public static string StartUrl(ISourceDescriptor descriptor) => $"https://{descriptor.Domain}/start";

    /// <summary>Lookalike subdomain of the descriptor's domain (host-approval escape attempt).</summary>
    public static string AttackerSubdomainStartUrl(ISourceDescriptor descriptor) =>
        $"https://{descriptor.Domain}.attacker.example/start";

    /// <summary>Plain-http same-host redirect target.</summary>
    public static string HttpFinalUrl(ISourceDescriptor descriptor) => $"http://{descriptor.Domain}/final";

    /// <summary>Redirect target carrying user-info credentials.</summary>
    public static string UserInfoFinalUrl(ISourceDescriptor descriptor) =>
        $"https://user:password@{descriptor.Domain}/final";

    /// <summary>Canonical mostaql project address <c>/project/{id}-{slug}</c>.</summary>
    public static string MostaqlCanonicalProjectUrl(long id, string slug) =>
        $"https://mostaql.com/project/{id}-{slug}";

    /// <summary>Canonical mostaql project address with a trailing slash.</summary>
    public static string MostaqlCanonicalProjectUrlTrailingSlash(long id, string slug) =>
        MostaqlCanonicalProjectUrl(id, slug) + "/";

    /// <summary>Canonical nafezly project address, optionally carrying a query string.</summary>
    public static string NafezlyCanonicalProjectUrl(long id, string slug, string? query = null) =>
        $"https://nafezly.com/project/{id}-{slug}{query}";

    /// <summary>Mock third-party source project address.</summary>
    public static string UpworkProjectUrl(long id) => $"{UpworkJobsUrl}/{id}";

    /// <summary>Mock third-party source canonical project address.</summary>
    public static string UpworkCanonicalProjectUrl(long id) => $"{UpworkJobsUrl}/{id}-project";
}

#pragma warning restore S1075, S5332

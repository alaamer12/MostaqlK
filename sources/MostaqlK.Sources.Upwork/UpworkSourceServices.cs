using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Sources.Upwork.Parsing;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Upwork;

/// <summary>Parser seams so the fetch/parse split stays swappable inside the module (mirrors Nafezly).</summary>
public sealed class UpworkListingStrategy : IListingStrategy
{
    public IReadOnlyList<ProjectSummary> ParseListing(PlainString html) => UpworkListingParser.Parse(html);
}

/// <inheritdoc cref="IDetailStrategy"/>
public sealed class UpworkDetailStrategy : IDetailStrategy
{
    public ProjectDetails ParseDetail(SiteProjectId siteProjectId, PlainString html) =>
        UpworkDetailParser.Parse(siteProjectId, html);
}

/// <inheritdoc cref="ISourceDiscovery"/>
public sealed class UpworkDiscovery : ISourceDiscovery
{
    private readonly UpworkFetcher _fetcher;
    // Stateless module seam, constructed directly — never registered as the shared
    // IListingStrategy/IDetailStrategy interface (DI last-wins isolation, see UpworkModule).
    private readonly UpworkListingStrategy _strategy = new();

    public UpworkDiscovery(UpworkFetcher fetcher)
    {
        _fetcher = fetcher;
    }

    public SourceId Source => UpworkSource.Instance.Id;

    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "Propagates fetch failure via htmlResult.Error")]
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Parse failure wrapped as HttpErrors.ParseFailed")]
    public async Task<Result<IReadOnlyList<ProjectSummary>>> DiscoverAsync(
        QueryString? queryParams,
        CancellationToken cancellationToken = default)
    {
        var url = UpworkSource.Instance.BuildListingUrl(queryParams);
        var htmlResult = await _fetcher.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
        if (htmlResult.IsError.Value)
        {
            return Result<IReadOnlyList<ProjectSummary>>.Err(htmlResult.Error);
        }

        try
        {
            var summaries = _strategy.ParseListing(htmlResult.Value);
            foreach (var summary in summaries)
            {
                summary.Source = UpworkSource.Instance.Id;
            }

            return Result<IReadOnlyList<ProjectSummary>>.Ok(summaries);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Result<IReadOnlyList<ProjectSummary>>.Err(
                HttpErrors.ParseFailed(
                    url,
                    ex,
                    UpworkSource.Instance.DisplayNameAr));
        }
    }
}

/// <inheritdoc cref="ISourceEnrichment"/>
public sealed class UpworkEnrichment : ISourceEnrichment
{
    private readonly UpworkFetcher _fetcher;
    private readonly UpworkDetailStrategy _strategy = new();

    public UpworkEnrichment(UpworkFetcher fetcher)
    {
        _fetcher = fetcher;
    }

    public SourceId Source => UpworkSource.Instance.Id;

    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "Propagates fetch failure via htmlResult.Error")]
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Parse failure wrapped as HttpErrors.ParseFailed")]
    public async Task<Result<ProjectDetails>> EnrichAsync(
        SourceProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        var url = UpworkSource.Instance.BuildProjectUrl(projectId.ProjectId);
        var htmlResult = await _fetcher.GetStringAsync(
            HttpUrl.From(PlainString.From(url.Primitive.Value)),
            cancellationToken).ConfigureAwait(false);
        if (htmlResult.IsError.Value)
        {
            return Result<ProjectDetails>.Err(htmlResult.Error);
        }

        try
        {
            var details = _strategy.ParseDetail(projectId.ProjectId, htmlResult.Value);
            details.Source = projectId.Source;
            details.Owner.Source = projectId.Source;
            details.Url = ResolveCanonicalUrl(details, projectId.ProjectId);
            return Result<ProjectDetails>.Ok(details);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Result<ProjectDetails>.Err(
                HttpErrors.ParseFailed(
                    HttpUrl.From(url.Primitive),
                    ex,
                    UpworkSource.Instance.DisplayNameAr));
        }
    }

    /// <summary>
    /// The stored project URL must be the site's canonical <c>/jobs/{slug}_~{id}</c> address —
    /// never the slugless <c>/jobs/~{id}</c> fetch shortcut. The detail parser puts the
    /// page-declared canonical link into <see cref="ProjectDetails.Url"/>; when that is absent
    /// or non-canonical the address is rebuilt from the parsed title instead.
    /// </summary>
    private static ProjectUrl ResolveCanonicalUrl(ProjectDetails details, SiteProjectId siteProjectId)
    {
        if (CanonicalProjectUrl.TryFrom(
                details.Url.Primitive.AsPlain(),
                UpworkSource.Instance.CanonicalProjectUrlPattern,
                out _))
        {
            return details.Url;
        }

        var canonical = UpworkSource.Instance.BuildCanonicalProjectUrl(siteProjectId, details.Title);
        return ProjectUrl.From(canonical.Primitive.AsPlain());
    }
}

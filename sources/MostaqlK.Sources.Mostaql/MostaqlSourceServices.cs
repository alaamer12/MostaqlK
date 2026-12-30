using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Sources.Mostaql.Parsing;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Mostaql;

/// <summary>Parser seams so the fetch/parse split stays swappable inside the module.</summary>
public sealed class MostaqlListingStrategy : IListingStrategy
{
    public IReadOnlyList<ProjectSummary> ParseListing(PlainString html) => ListingParser.Parse(html);
}

/// <inheritdoc cref="IListingStrategy"/>
public sealed class MostaqlDiscovery : ISourceDiscovery
{
    private readonly MostaqlFetcher _fetcher;
    // The listing strategy is a stateless module seam, constructed directly rather than resolved as
    // the shared IListingStrategy interface: a second registered source would otherwise cross-wire
    // Mostaql's discovery onto that source's parser through DI's last-wins single injection.
    private readonly MostaqlListingStrategy _strategy = new();

    public MostaqlDiscovery(MostaqlFetcher fetcher)
    {
        _fetcher = fetcher;
    }

    public SourceId Source => MostaqlSource.Instance.Id;

    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "Propagates fetch failure via htmlResult.Error")]
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Parse failure wrapped as HttpErrors.ParseFailed")]
    public async Task<Result<IReadOnlyList<ProjectSummary>>> DiscoverAsync(
        QueryString? queryParams,
        CancellationToken cancellationToken = default)
    {
        var url = MostaqlSource.Instance.BuildListingUrl(queryParams);
        var htmlResult = await _fetcher.GetStringAsync(url, cancellationToken).ConfigureAwait(false);
        if (htmlResult.IsError.Value)
        {
            return Result<IReadOnlyList<ProjectSummary>>.Err(htmlResult.Error);
        }

        try
        {
            var summaries = _strategy.ParseListing(htmlResult.Value);
            // Stamp provenance so every downstream stage (diff, store, UI) knows the source
            // without the shared code ever naming it.
            foreach (var summary in summaries)
            {
                summary.Source = MostaqlSource.Instance.Id;
            }

            return Result<IReadOnlyList<ProjectSummary>>.Ok(summaries);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Result<IReadOnlyList<ProjectSummary>>.Err(
                HttpErrors.ParseFailed(
                    url,
                    ex,
                    MostaqlSource.Instance.DisplayNameAr));
        }
    }
}

/// <inheritdoc cref="ISourceEnrichment"/>
public sealed class MostaqlEnrichment : ISourceEnrichment
{
    private readonly MostaqlFetcher _fetcher;
    private readonly MostaqlDetailStrategy _strategy = new();

    public MostaqlEnrichment(MostaqlFetcher fetcher)
    {
        _fetcher = fetcher;
    }

    public SourceId Source => MostaqlSource.Instance.Id;

    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "Propagates fetch failure via htmlResult.Error")]
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Parse failure wrapped as HttpErrors.ParseFailed")]
    public async Task<Result<ProjectDetails>> EnrichAsync(
        SourceProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        var url = MostaqlSource.Instance.BuildProjectUrl(projectId.ProjectId);
        var htmlResult = await _fetcher.GetStringAsync(HttpUrl.From(url.Primitive), cancellationToken).ConfigureAwait(false);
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
                    MostaqlSource.Instance.DisplayNameAr));
        }
    }

    /// <summary>
    /// The stored project URL must be the site's canonical <c>/project/{id}-{slug}</c>
    /// address — never the slugless fetch shortcut. The detail parser already puts the
    /// page-declared canonical link into <see cref="ProjectDetails.Url"/>; when that is
    /// absent or non-canonical the address is rebuilt from the parsed title instead.
    /// </summary>
    private static ProjectUrl ResolveCanonicalUrl(ProjectDetails details, SiteProjectId siteProjectId)
    {
        if (CanonicalProjectUrl.TryFrom(details.Url.Primitive.AsPlain(), out _))
        {
            return details.Url;
        }

        var canonical = MostaqlSource.Instance.BuildCanonicalProjectUrl(siteProjectId, details.Title);
        return ProjectUrl.From(canonical.Primitive.AsPlain());
    }
}

/// <summary>Wraps the static <see cref="DetailParser"/> behind <see cref="IDetailStrategy"/>.</summary>
public sealed class MostaqlDetailStrategy : IDetailStrategy
{
    public ProjectDetails ParseDetail(SiteProjectId siteProjectId, PlainString html) =>
        DetailParser.Parse(siteProjectId, html);
}

using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Sources.Elharefa;

/// <summary>
/// Elharefa discovery over the public JSON API: the sitemap supplies job slugs,
/// each slug's <c>find-by-permalink</c> payload supplies the summary fields.
/// Capped per cycle — the API is N+1 by nature (no listing endpoint exists) and
/// the source's rate budget is polite.
/// </summary>
public sealed class ElharefaDiscovery : ISourceDiscovery
{
    internal const int MaxJobsPerDiscovery = 12;

    private readonly ElharefaFetcher _fetcher;

    public ElharefaDiscovery(ElharefaFetcher fetcher)
    {
        _fetcher = fetcher;
    }

    public SourceId Source => ElharefaSource.Instance.Id;

    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "Propagates fetch failure via htmlResult.Error")]
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Parse failure wrapped as HttpErrors.ParseFailed")]
    public async Task<Result<IReadOnlyList<ProjectSummary>>> DiscoverAsync(
        QueryString? queryParams,
        CancellationToken cancellationToken = default)
    {
        var sitemapUrl = ElharefaSource.Instance.BuildListingUrl(queryParams);
        var sitemapResult = await _fetcher.GetStringAsync(sitemapUrl, cancellationToken).ConfigureAwait(false);
        if (sitemapResult.IsError.Value)
        {
            return Result<IReadOnlyList<ProjectSummary>>.Err(sitemapResult.Error);
        }

        var slugs = ElharefaJson.ExtractJobSlugs(sitemapResult.Value.Value, MaxJobsPerDiscovery);
        var summaries = new List<ProjectSummary>(slugs.Count);
        var now = UtcTimestamp.Now();

        foreach (var slug in slugs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var apiUrl = ElharefaSource.BuildApiDetailUrl(slug);
            var jsonResult = await _fetcher.GetStringAsync(
                HttpUrl.From(PlainString.From(apiUrl)), cancellationToken).ConfigureAwait(false);
            if (jsonResult.IsError.Value)
            {
                continue; // one bad job must not poison the whole discovery pass
            }

            var job = ElharefaJson.ParseJob(jsonResult.Value.Value);
            if (job is null || !ElharefaSource.TrySiteProjectIdFromJobId(job.Id ?? string.Empty, out var siteId))
            {
                continue;
            }

            var skillsText = job.JobSkills is { Count: > 0 }
                ? PlainString.From(string.Join(" ", job.JobSkills.Select(s => s.Name).Where(n => !string.IsNullOrWhiteSpace(n))))
                : PlainString.Empty;

            BudgetText? budgetText = ElharefaJson.BudgetText(job) is { } budget
                ? BudgetText.From(PlainString.From(budget))
                : null;

            summaries.Add(new ProjectSummary
            {
                Source = ElharefaSource.Instance.Id,
                ProjectId = siteId,
                Title = ProjectTitle.From(PlainString.From((job.Title ?? slug).Trim())),
                Url = ElharefaSource.BuildProjectUrlFromSlug(slug),
                ClientName = PlainString.Empty, // client profiles are auth-gated (401) — honest absence
                PublishTimeText = job.Created is { } created ? PlainString.From(created) : PlainString.Empty,
                ProposalCount = job.TotalProposals is { } proposals
                    ? ProposalCount.From(PlainInt.From(proposals))
                    : default,
                ProposalCountText = PlainString.From(job.TotalProposals?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty),
                Budget = budgetText,
                SkillsText = skillsText,
                Description = PlainString.From(job.Details ?? string.Empty),
                ProjectStatus = ElharefaJson.StatusText(job.Status) is { } status
                    ? ProjectStatusText.From(PlainString.From(status))
                    : null,
                EnrichmentStatus = EnrichmentStatus.Pending,
                DiscoveredAt = now,
            });
        }

        return Result<IReadOnlyList<ProjectSummary>>.Ok(summaries);
    }
}

/// <summary>Elharefa enrichment: permalink → JSON payload → full ProjectDetails.</summary>
public sealed class ElharefaEnrichment : ISourceEnrichment
{
    private readonly ElharefaFetcher _fetcher;

    public ElharefaEnrichment(ElharefaFetcher fetcher)
    {
        _fetcher = fetcher;
    }

    public SourceId Source => ElharefaSource.Instance.Id;

    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "Propagates fetch failure via htmlResult.Error")]
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Parse failure wrapped as HttpErrors.ParseFailed")]
    public async Task<Result<ProjectDetails>> EnrichAsync(
        SourceProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        // The site-local id IS the job's 10-hex prefix, which find-by-permalink
        // accepts directly (probe-verified) — no URL lookup needed.
        var apiUrl = BuildApiUrlFromSiteId(projectId.ProjectId);
        if (apiUrl is null)
        {
            return Result<ProjectDetails>.Err(HttpErrors.ParseFailed(
                HttpUrl.From(PlainString.From(ElharefaSource.ApiRoot)),
                new InvalidOperationException("elharefa project id carries no resolvable permalink"),
                ElharefaSource.Instance.DisplayNameAr));
        }

        var jsonResult = await _fetcher.GetStringAsync(
            HttpUrl.From(PlainString.From(apiUrl)), cancellationToken).ConfigureAwait(false);
        if (jsonResult.IsError.Value)
        {
            return Result<ProjectDetails>.Err(jsonResult.Error);
        }

        var job = ElharefaJson.ParseJob(jsonResult.Value.Value);
        if (job is null)
        {
            return Result<ProjectDetails>.Err(HttpErrors.ParseFailed(
                HttpUrl.From(PlainString.From(apiUrl)),
                new InvalidOperationException("elharefa API returned a non-job payload"),
                ElharefaSource.Instance.DisplayNameAr));
        }

        return Result<ProjectDetails>.Ok(MapToDetails(projectId, job));
    }

    /// <summary>
    /// Resolves the API URL from the site-local id alone: the id IS the job's
    /// 10-hex prefix, which <c>find-by-permalink</c> accepts directly (probe-verified).
    /// </summary>
    private static string? BuildApiUrlFromSiteId(SiteProjectId siteProjectId)
    {
        var suffix = ElharefaSource.PermalinkSuffixFromSiteProjectId(siteProjectId);
        return suffix.Length == 10 ? ElharefaSource.BuildApiDetailUrl(suffix) : null;
    }

    private static ProjectDetails MapToDetails(SourceProjectId projectId, ElharefaJob job)
    {
        var now = UtcTimestamp.Now();
        var slug = job.PermaLink ?? job.Id ?? string.Empty;
        var siteId = ElharefaSource.TrySiteProjectIdFromJobId(job.Id ?? string.Empty, out var parsed)
            ? parsed
            : projectId.ProjectId;

        var skills = (job.JobSkills ?? [])
            .Where(s => !string.IsNullOrWhiteSpace(s.Name))
            .Select(s => new ProjectSkill { Name = SkillName.From(PlainString.From(s.Name!.Trim())) })
            .ToList();

        var attachments = (job.Attachments ?? [])
            .Where(a => !string.IsNullOrWhiteSpace(a.Name) || !string.IsNullOrWhiteSpace(a.Url))
            .Select(a => new Asset
            {
                FileName = PlainString.From(a.Name ?? a.Url ?? "attachment"),
                Url = a.Url is { } u && HttpUrl.TryFrom(PlainString.From(u), out var parsed) ? parsed : null,
                SizeBytes = a.Size is { } size ? ByteSize.From(PlainLong.From(size)) : null,
            })
            .ToList();

        BudgetText? budgetText = ElharefaJson.BudgetText(job) is { } budget
            ? BudgetText.From(PlainString.From(budget))
            : null;

        var statusText = ElharefaJson.StatusText(job.Status);

        var owner = new Owner
        {
            Source = ElharefaSource.Instance.Id,
            OwnerId = ElharefaSource.TryOwnerIdFromOwnerKey(job.OwnerId ?? string.Empty, out var ownerId)
                ? ownerId
                : default,
            Name = PlainString.Empty, // auth-gated upstream — honest absence, contract marks Failed
            Attributes = ElharefaJson.BuildOwnerAttributes(job),
        };

        var attributes = ElharefaJson.BuildAttributes(job, slug);

        return new ProjectDetails
        {
            Source = ElharefaSource.Instance.Id,
            ProjectId = siteId,
            Title = ProjectTitle.From(PlainString.From((job.Title ?? slug).Trim())),
            Url = ElharefaSource.BuildProjectUrlFromSlug(slug),
            Description = PlainString.From(job.Details ?? string.Empty),
            Budget = budgetText,
            ProjectStatus = statusText is { } st ? ProjectStatusText.From(PlainString.From(st)) : null,
            PublishTimeText = job.Created is { } created ? PlainString.From(created) : PlainString.Empty,
            ProposalCount = job.TotalProposals is { } proposals
                ? ProposalCount.From(PlainInt.From(proposals))
                : default,
            ProposalCountText = PlainString.From(job.TotalProposals?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty),
            Skills = skills,
            Owner = owner,
            Attachments = attachments,
            Attributes = attributes,
            EnrichmentStatus = statusText is null || owner.Name.IsNullOrWhiteSpace
                ? EnrichmentStatus.Failed
                : EnrichmentStatus.Enriched,
            DiscoveredAt = now,
            EnrichedAt = null,
        };
    }
}

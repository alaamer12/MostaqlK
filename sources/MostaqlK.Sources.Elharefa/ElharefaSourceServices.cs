using MostaqlK.Core;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using HttpErrors = MostaqlK.Infrastructure.Http.HttpErrors;

namespace MostaqlK.Sources.Elharefa;

/// <summary>
/// Elharefa discovery over the paginated public jobs API
/// (<c>GET api.elharefa.com/jobs?Index={i}&amp;Size={n}</c>): every list item
/// already carries the complete job payload, so one page fetch yields full
/// summaries with zero per-job detail calls. Capped per cycle and polite —
/// the source's rate budget owns pacing. When the primary HTTP path fails the
/// optional <see cref="IElharefaBrowserFallback"/> gets exactly one attempt.
/// </summary>
public sealed class ElharefaDiscovery : ISourceDiscovery
{
    internal const int MaxJobsPerDiscovery = 24;
    private const int PageSize = 24;

    private readonly ElharefaFetcher _fetcher;
    private readonly IElharefaBrowserFallback _fallback;

    public ElharefaDiscovery(
        ElharefaFetcher fetcher,
        IElharefaBrowserFallback? fallback = null)
    {
        _fetcher = fetcher;
        _fallback = fallback ?? NullElharefaBrowserFallback.Instance;
    }

    public SourceId Source => ElharefaSource.Instance.Id;

    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "Propagates fetch failure via htmlResult.Error")]
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Parse failure wrapped as HttpErrors.ParseFailed")]
    public async Task<Result<IReadOnlyList<ProjectSummary>>> DiscoverAsync(
        QueryString? queryParams,
        CancellationToken cancellationToken = default)
    {
        var summaries = new List<ProjectSummary>();
        var now = UtcTimestamp.Now();
        var pageIndex = 0;

        while (summaries.Count < MaxJobsPerDiscovery)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var apiUrl = HttpUrl.From(PlainString.From(
                ElharefaSource.Instance.BuildApiListUrl(pageIndex, PageSize)));

            var jsonResult = await _fetcher.GetStringAsync(apiUrl, cancellationToken).ConfigureAwait(false);
            if (jsonResult.IsError.Value)
            {
                var fallbackResult = await _fallback.GetStringAsync(apiUrl, cancellationToken).ConfigureAwait(false);
                if (fallbackResult.IsError.Value)
                {
                    return Result<IReadOnlyList<ProjectSummary>>.Err(jsonResult.Error);
                }

                jsonResult = fallbackResult;
            }

            var envelope = ElharefaJson.ParseJobList(jsonResult.Value.Value);
            if (envelope?.Items is not { } items)
            {
                return Result<IReadOnlyList<ProjectSummary>>.Err(HttpErrors.ParseFailed(
                    apiUrl,
                    new InvalidDataException("elharefa jobs listing returned an unreadable payload"),
                    ElharefaSource.Instance.DisplayNameAr));
            }

            foreach (var job in items)
            {
                if (summaries.Count >= MaxJobsPerDiscovery)
                {
                    break;
                }

                var summary = TryBuildSummary(job, now);
                if (summary is not null)
                {
                    summaries.Add(summary);
                }
            }

            var totalPages = envelope.TotalPages ?? pageIndex + 1;
            if (items.Count == 0 || pageIndex + 1 >= totalPages)
            {
                break;
            }

            pageIndex++;
        }

        return Result<IReadOnlyList<ProjectSummary>>.Ok(summaries);
    }

    private static ProjectSummary? TryBuildSummary(ElharefaJob job, UtcTimestamp now)
    {
        if (!ElharefaSource.TrySiteProjectIdFromJobId(job.Id ?? string.Empty, out var siteId))
        {
            return null;
        }

        var slug = job.PermaLink ?? job.Id ?? string.Empty;
        var title = (job.Title ?? slug).Trim();
        if (title.Length == 0)
        {
            return null;
        }

        var skillsText = job.JobSkills is { Count: > 0 }
            ? PlainString.From(string.Join(" ", job.JobSkills.Select(s => s.Name).Where(n => !string.IsNullOrWhiteSpace(n))))
            : PlainString.Empty;

        BudgetText? budgetText = ElharefaJson.BudgetText(job) is { } budget
            ? BudgetText.From(PlainString.From(budget))
            : null;

        return new ProjectSummary
        {
            Source = ElharefaSource.Instance.Id,
            ProjectId = siteId,
            Title = ProjectTitle.From(PlainString.From(title)),
            Url = ElharefaSource.Instance.BuildProjectUrl(siteId),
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
        };
    }
}

/// <summary>
/// Elharefa enrichment: the site-local id IS the job's 10-hex permalink prefix,
/// which <c>find-by-permalink</c> accepts directly — one JSON call per job. On
/// primary-path failure the optional <see cref="IElharefaBrowserFallback"/>
/// gets exactly one browser-grade attempt before the error surfaces.
/// </summary>
public sealed class ElharefaEnrichment : ISourceEnrichment
{
    private readonly ElharefaFetcher _fetcher;
    private readonly IElharefaBrowserFallback _fallback;

    public ElharefaEnrichment(
        ElharefaFetcher fetcher,
        IElharefaBrowserFallback? fallback = null)
    {
        _fetcher = fetcher;
        _fallback = fallback ?? NullElharefaBrowserFallback.Instance;
    }

    public SourceId Source => ElharefaSource.Instance.Id;

    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "Propagates fetch failure via htmlResult.Error")]
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Parse failure wrapped as HttpErrors.ParseFailed")]
    public async Task<Result<ProjectDetails>> EnrichAsync(
        SourceProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        var apiUrl = BuildApiUrlFromSiteId(projectId.ProjectId);
        if (apiUrl is null)
        {
            return Result<ProjectDetails>.Err(HttpErrors.ParseFailed(
                HttpUrl.From(PlainString.From(ElharefaSource.ApiRoot)),
                new InvalidOperationException("elharefa project id carries no resolvable permalink"),
                ElharefaSource.Instance.DisplayNameAr));
        }

        var httpUrl = HttpUrl.From(PlainString.From(apiUrl));
        var jsonResult = await _fetcher.GetStringAsync(httpUrl, cancellationToken).ConfigureAwait(false);

        ElharefaJob? job = null;
        if (!jsonResult.IsError.Value)
        {
            job = ElharefaJson.ParseJob(jsonResult.Value.Value);
        }

        if (job is null)
        {
            // One browser-grade attempt — covers transport blocks; a schema change
            // fails again honestly because the fallback reads the same JSON API.
            var fallbackResult = await _fallback.GetStringAsync(httpUrl, cancellationToken).ConfigureAwait(false);
            if (!fallbackResult.IsError.Value)
            {
                job = ElharefaJson.ParseJob(fallbackResult.Value.Value);
            }
        }

        if (job is null)
        {
            var error = !jsonResult.IsError.Value
                ? HttpErrors.ParseFailed(
                    httpUrl,
                    new InvalidOperationException("elharefa API returned a non-job payload"),
                    ElharefaSource.Instance.DisplayNameAr)
                : jsonResult.Error;
            return Result<ProjectDetails>.Err(error);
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
        return suffix.Length == 10 ? ElharefaSource.Instance.BuildApiDetailUrl(suffix) : null;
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
            .GroupBy(s => s.Name!.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new ProjectSkill { Name = SkillName.From(PlainString.From(g.First().Name!.Trim())) })
            .ToList();

        var attachments = (job.Attachments ?? [])
            .Where(a => !string.IsNullOrWhiteSpace(a.Name) || !string.IsNullOrWhiteSpace(a.Url))
            .Select(a => new Asset
            {
                FileName = PlainString.From(a.Name ?? a.Url ?? "attachment"),
                Url = a.Url is { } u && HttpUrl.TryFrom(PlainString.From(u), out var parsedUrl) ? parsedUrl : null,
                SizeBytes = a.Size is { } size ? ByteSize.From(PlainLong.From(size)) : null,
            })
            .ToList();

        BudgetText? budgetText = ElharefaJson.BudgetText(job) is { } budget
            ? BudgetText.From(PlainString.From(budget))
            : null;

        var statusText = ElharefaJson.StatusText(job.Status);
        var deliveryDays = DeliveryDaysFrom(job);
        var renewalPeriod = job.JobType == 3
            ? ScrapedText.RenewalPeriod(PlainString.From("Monthly"))
            : null;

        // Client profiles are auth-gated (401); the generic label mirrors the
        // Upwork module's honest "Upwork client" fallback.
        var owner = new Owner
        {
            Source = ElharefaSource.Instance.Id,
            OwnerId = ElharefaSource.TryOwnerIdFromOwnerKey(job.OwnerId ?? string.Empty, out var ownerId)
                ? ownerId
                : default,
            Name = PlainString.From("Elharefa client"),
            Rating = RatingFromScore(job.TotalRating),
            Attributes = ElharefaJson.BuildOwnerAttributes(job),
        };

        var now2 = now;
        var details = new ProjectDetails
        {
            Source = ElharefaSource.Instance.Id,
            ProjectId = siteId,
            Title = ProjectTitle.From(PlainString.From((job.Title ?? slug).Trim())),
            Url = ElharefaSource.Instance.BuildProjectUrl(siteId),
            Description = PlainString.From(job.Details ?? string.Empty),
            Budget = budgetText,
            ProjectStatus = statusText is { } st ? ProjectStatusText.From(PlainString.From(st)) : null,
            PublishTimeText = job.Created is { } created ? PlainString.From(created) : PlainString.Empty,
            ProposalCount = job.TotalProposals is { } proposals
                ? ProposalCount.From(PlainInt.From(proposals))
                : default,
            ProposalCountText = PlainString.From(job.TotalProposals?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty),
            DeliveryDays = deliveryDays,
            RenewalPeriod = renewalPeriod,
            Skills = skills,
            Owner = owner,
            Attachments = attachments,
            Attributes = ElharefaJson.BuildAttributes(job, slug),
            EnrichmentStatus = EnrichmentStatus.Enriched,
            DiscoveredAt = now2,
            EnrichedAt = now2,
        };

        // Enriched is a claim the repository contract enforces: downgrade honestly
        // when the payload could not satisfy a required column.
        var missing = new List<string>();
        if (details.Budget is null) missing.Add("budget");
        if (details.ProjectStatus is null) missing.Add("project_status");
        if (details.Owner.Name.IsNullOrWhiteSpace) missing.Add("client_name");
        if (details.DeliveryDays is null && details.RenewalPeriod is null) missing.Add("delivery_days");
        if (missing.Count > 0)
        {
            details.EnrichmentStatus = EnrichmentStatus.Failed;
            details.EnrichedAt = null;
        }

        return details;
    }

    private static RatingScore? RatingFromScore(decimal? score) =>
        score is >= 0 and <= 5 ? RatingScore.From(PlainDouble.From((double)score.Value)) : null;

    /// <summary>
    /// <c>deadline − created</c> in whole days when both ISO timestamps parse and
    /// the span is positive — the API exposes no explicit duration-in-days field,
    /// and the verified <c>duration</c> enum is an engagement bucket, not a count.
    /// </summary>
    private static DurationDays? DeliveryDaysFrom(ElharefaJob job)
    {
        if (!DateTimeOffset.TryParse(
                job.Created,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,
                out var created)
            || !DateTimeOffset.TryParse(
                job.Deadline,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None,
                out var deadline))
        {
            return null;
        }

        var days = (int)Math.Round((deadline - created).TotalDays);
        return days is > 0 and <= 3650 ? DurationDays.From(PlainInt.From(days)) : null;
    }
}

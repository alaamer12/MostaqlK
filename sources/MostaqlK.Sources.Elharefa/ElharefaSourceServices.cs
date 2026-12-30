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
    private readonly TimeProvider _clock;

    public ElharefaDiscovery(
        ElharefaFetcher fetcher,
        IElharefaBrowserFallback? fallback = null,
        TimeProvider? clock = null)
    {
        _fetcher = fetcher;
        _fallback = fallback ?? NullElharefaBrowserFallback.Instance;
        _clock = clock ?? TimeProvider.System;
    }

    public SourceId Source => ElharefaSource.Instance.Id;

    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "Propagates fetch failure via htmlResult.Error")]
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Parse failure wrapped as HttpErrors.ParseFailed")]
    public async Task<Result<IReadOnlyList<ProjectSummary>>> DiscoverAsync(
        QueryString? queryParams,
        CancellationToken cancellationToken = default)
    {
        var summaries = new List<ProjectSummary>();
        var now = UtcTimestamp.Now(_clock);
        var pageIndex = 0;
        var pageSize = PositiveInt.From(PlainInt.From(PageSize));

        while (summaries.Count < MaxJobsPerDiscovery)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var apiUrl = ElharefaSource.Instance.BuildApiListUrl(
                NonNegativeInt.From(PlainInt.From(pageIndex)), pageSize);

            var jsonResult = await _fetcher.GetStringAsync(apiUrl, cancellationToken).ConfigureAwait(false);
            if (jsonResult.IsError.Value)
            {
                if (IsTerminalForFallback(jsonResult.Error))
                {
                    return Result<IReadOnlyList<ProjectSummary>>.Err(jsonResult.Error);
                }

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
        if (!ElharefaSource.TrySiteProjectIdFromJobId(PlainString.From(job.Id ?? string.Empty), out var siteId))
        {
            return null;
        }

        var slug = job.PermaLink ?? job.Id ?? string.Empty;
        var title = ElharefaJson.TitleText(job, slug);
        if (title.Length == 0)
        {
            return null;
        }

        var skillsText = job.JobSkills is { Count: > 0 }
            ? PlainString.From(string.Join(" ", job.JobSkills.Select(s => s.Name).Where(n => !string.IsNullOrWhiteSpace(n))))
            : PlainString.Empty;

        return new ProjectSummary
        {
            Source = ElharefaSource.Instance.Id,
            ProjectId = siteId,
            Title = ProjectTitle.From(PlainString.From(title)),
            Url = ElharefaSource.Instance.BuildProjectUrl(siteId, job.PermaLink is { } pl ? PlainString.From(pl) : null),
            ClientName = PlainString.Empty, // client profiles are auth-gated (401) — honest absence
            PublishTimeText = job.Created is { } created ? PlainString.From(created) : PlainString.Empty,
            ProposalCount = job.TotalProposals is { } proposals && proposals >= 0
                ? ProposalCount.From(PlainInt.From(proposals))
                : default,
            ProposalCountText = ElharefaJson.ProposalCountText(job),
            Budget = ElharefaJson.BudgetValue(job),
            SkillsText = skillsText,
            Description = PlainString.From(job.Details ?? string.Empty),
            ProjectStatus = ElharefaJson.StatusText(job.Status) is { } status
                ? ProjectStatusText.From(PlainString.From(status))
                : null,
            EnrichmentStatus = EnrichmentStatus.Pending,
            DiscoveredAt = now,
        };
    }

    internal static bool IsTerminalForFallback(DomainError error)
    {
        var code = error.Code.Value;
        if (string.Equals(code, "TR-007", StringComparison.Ordinal)
            || string.Equals(code, "TR-008", StringComparison.Ordinal)
            || string.Equals(code, HttpErrors.NotFoundCode.Value, StringComparison.Ordinal))
        {
            return true;
        }

        return error.HttpStatusCode?.Primitive.Value is 404 or 429;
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
    private readonly TimeProvider _clock;

    public ElharefaEnrichment(
        ElharefaFetcher fetcher,
        IElharefaBrowserFallback? fallback = null,
        TimeProvider? clock = null)
    {
        _fetcher = fetcher;
        _fallback = fallback ?? NullElharefaBrowserFallback.Instance;
        _clock = clock ?? TimeProvider.System;
    }

    public SourceId Source => ElharefaSource.Instance.Id;

    [ErrorOutcome(ErrorOutcome.Rethrown, Label = "Propagates fetch failure via htmlResult.Error")]
    [ErrorOutcome(ErrorOutcome.Handled, Label = "Parse failure wrapped as HttpErrors.ParseFailed")]
    public async Task<Result<ProjectDetails>> EnrichAsync(
        SourceProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        var apiUrl = BuildApiUrlFromSiteId(projectId.ProjectId);
        if (apiUrl is not { } httpUrl)
        {
            return Result<ProjectDetails>.Err(HttpErrors.ParseFailed(
                HttpUrl.From(PlainString.From(ElharefaSource.ApiRoot)),
                new InvalidOperationException("elharefa project id carries no resolvable permalink"),
                ElharefaSource.Instance.DisplayNameAr));
        }

        var jsonResult = await _fetcher.GetStringAsync(httpUrl, cancellationToken).ConfigureAwait(false);

        ElharefaJob? job = null;
        if (!jsonResult.IsError.Value)
        {
            job = ElharefaJson.ParseJob(jsonResult.Value.Value);
        }

        if (job is null && (!jsonResult.IsError.Value || !ElharefaDiscovery.IsTerminalForFallback(jsonResult.Error)))
        {
            // One browser-grade attempt — covers non-terminal transport blocks; terminal errors
            // (TR-007/TR-008/404/429) never trigger the browser fallback.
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

        return Result<ProjectDetails>.Ok(MapToDetails(projectId, job, _clock));
    }

    /// <summary>
    /// Resolves the API URL from the site-local id alone: the id IS the job's
    /// 10-hex prefix, which <c>find-by-permalink</c> accepts directly (probe-verified).
    /// </summary>
    private static HttpUrl? BuildApiUrlFromSiteId(SiteProjectId siteProjectId)
    {
        var suffix = ElharefaSource.PermalinkSuffixFromSiteProjectId(siteProjectId);
        return suffix.Length == 10 ? ElharefaSource.Instance.BuildApiDetailUrl(suffix) : null;
    }

    private static ProjectDetails MapToDetails(SourceProjectId projectId, ElharefaJob job, TimeProvider clock)
    {
        var now = UtcTimestamp.Now(clock);
        var slug = job.PermaLink ?? job.Id ?? string.Empty;
        var siteId = ElharefaSource.TrySiteProjectIdFromJobId(PlainString.From(job.Id ?? string.Empty), out var parsed)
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
                SizeBytes = a.Size is >= 0 ? ByteSize.From(PlainLong.From(a.Size.Value)) : null,
            })
            .ToList();

        var statusText = ElharefaJson.StatusText(job.Status);
        var projectTypeText = ElharefaJson.Codes.JobTypeLabel(job.JobType);
        var renewalPeriod = job.JobType == 3
            ? ScrapedText.RenewalPeriod(PlainString.From("Monthly"))
            : null;

        // Client profiles are auth-gated (401 upstream): the owner name stays
        // honestly empty and client_identity_state records why (ADR-0023). The
        // display layer renders the localized label — nothing is fabricated.
        var owner = new Owner
        {
            Source = ElharefaSource.Instance.Id,
            OwnerId = ElharefaSource.TryOwnerIdFromOwnerKey(PlainString.From(job.OwnerId ?? string.Empty), out var ownerId)
                ? ownerId
                : default,
            Name = PlainString.Empty,
            Rating = RatingFromScore(job.TotalRating),
            Attributes = ElharefaJson.BuildOwnerAttributes(job),
        };

        // Canonical shapes come from the single shared derivation (ADR-0023):
        // 0/0 budget → 'unset', duration enum → 'bucket', jobType=3 → 'recurring',
        // withheld client identity → 'auth_gated'. No synthetic day arithmetic.
        var shapes = Persistence.ElharefaShapes.Derive(
            job.BudgetFrom, job.BudgetTo, job.Currency, job.JobType, job.Duration,
            hasClientName: false);

        return new ProjectDetails
        {
            Source = ElharefaSource.Instance.Id,
            ProjectId = siteId,
            Title = ProjectTitle.From(PlainString.From(ElharefaJson.TitleText(job, slug))),
            Url = ElharefaSource.Instance.BuildProjectUrl(siteId, job.PermaLink is { } pl ? PlainString.From(pl) : null),
            Description = PlainString.From(job.Details ?? string.Empty),
            Budget = ElharefaJson.BudgetValue(job),
            BudgetShape = shapes.BudgetShape,
            BudgetMin = shapes.BudgetMin,
            BudgetMax = shapes.BudgetMax,
            BudgetCurrency = shapes.BudgetCurrency,
            DurationShape = shapes.DurationShape,
            ClientIdentityState = shapes.ClientIdentity,
            ProjectType = projectTypeText is { } pt ? ScrapedText.ProjectType(PlainString.From(pt)) : null,
            ProjectStatus = statusText is { } st ? ProjectStatusText.From(PlainString.From(st)) : null,
            PublishTimeText = job.Created is { } created ? PlainString.From(created) : PlainString.Empty,
            ProposalCount = job.TotalProposals is { } proposals && proposals >= 0
                ? ProposalCount.From(PlainInt.From(proposals))
                : default,
            ProposalCountText = ElharefaJson.ProposalCountText(job),
            RenewalPeriod = renewalPeriod,
            Skills = skills,
            Owner = owner,
            Attachments = attachments,
            Attributes = ElharefaJson.BuildAttributes(job, slug),
            EnrichmentStatus = statusText is null ? EnrichmentStatus.Failed : EnrichmentStatus.Enriched,
            DiscoveredAt = now,
            EnrichedAt = statusText is null ? null : now,
        };
    }

    private static RatingScore? RatingFromScore(decimal? score) =>
        score is >= 0 and <= 5 ? RatingScore.From(PlainDouble.From((double)score.Value)) : null;
}

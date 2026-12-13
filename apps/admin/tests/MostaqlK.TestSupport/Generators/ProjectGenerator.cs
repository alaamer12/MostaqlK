using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.TestSupport.Generators;

/// <summary>
/// The test vocabulary for <see cref="ProjectSummary"/> and
/// <see cref="ProjectDetails"/>. Every instance is semantically valid by
/// default (canonical URL, contract-satisfiable fields); named special states
/// express the scenarios tests actually assert on. Generators never call the
/// code under test — they are the oracle, not a mirror of it.
/// </summary>
public static class ProjectGenerator
{
    private static long _nextId = 700_000;

    /// <summary>Next unused site project id (unique per call within a run).</summary>
    public static SiteProjectId NextId() => SiteProjectId.From(PlainLong.From(Interlocked.Increment(ref _nextId)));

    /// <summary>A pending listing row for <paramref name="source"/> (default mostaql).</summary>
    public static ProjectSummary Summary(SourceId? source = null, SiteProjectId? id = null)
    {
        var sourceId = source ?? SourceId.Mostaql;
        var projectId = id ?? NextId();
        var title = ProjectTitle.From(PlainString.From("مشروع تجريبي " + projectId.Primitive.Value));
        return new ProjectSummary
        {
            Source = sourceId,
            ProjectId = projectId,
            Title = title,
            Url = CanonicalUrl(sourceId, projectId, title),
            ClientName = PlainString.From("عميل تجريبي"),
            PublishTimeNumber = NonNegativeInt.From(PlainInt.From(1)),
            PublishTimeText = PlainString.From("منذ ساعة"),
            ProposalCount = ProposalCount.From(PlainInt.From(0)),
            EnrichmentStatus = EnrichmentStatus.Pending,
            DiscoveredAt = UtcTimestamp.Now(),
        };
    }

    /// <summary>A pending detail payload (pre-enrichment state).</summary>
    public static ProjectDetails Details(SourceId? source = null, SiteProjectId? id = null)
    {
        var summary = Summary(source, id);
        return new ProjectDetails
        {
            Source = summary.Source,
            ProjectId = summary.ProjectId,
            Title = summary.Title,
            Url = summary.Url,
            Description = PlainString.From("وصف تجريبي للمشروع"),
            PublishTimeNumber = summary.PublishTimeNumber,
            PublishTimeText = summary.PublishTimeText,
            ProposalCount = summary.ProposalCount,
            EnrichmentStatus = EnrichmentStatus.Pending,
            DiscoveredAt = summary.DiscoveredAt,
        };
    }

    /// <summary>
    /// Details satisfying the full enrichment contract (budget, status,
    /// client name, enriched_at, delivery days) — the state
    /// <c>Enriched</c> rows must reach. Chains off <see cref="Details"/>.
    /// </summary>
    public static ProjectDetails Enriched(SourceId? source = null, SiteProjectId? id = null)
    {
        var details = Details(source, id);
        details.Budget = BudgetText.From(PlainString.From("10 - 25 $"));
        details.ProjectStatus = ProjectStatusText.From(PlainString.From("مفتوح"));
        details.ProjectType = ProjectTypeText.From(PlainString.From("مبلغ ثابت"));
        details.DeliveryDays = DurationDays.From(PlainInt.From(7));
        details.Owner = new Owner
        {
            Source = details.Source,
            OwnerId = OwnerId.From(PlainLong.From(details.ProjectId.Primitive.Value)),
            Name = PlainString.From("عميل تجريبي"),
        };
        details.EnrichmentStatus = EnrichmentStatus.Enriched;
        details.EnrichedAt = UtcTimestamp.Now();
        return details;
    }

    /// <summary>Enriched details carrying <paramref name="count"/> public-CDN attachments.</summary>
    public static ProjectDetails EnrichedWithAttachments(int count, SourceId? source = null)
    {
        var details = Enriched(source);
        for (var i = 0; i < count; i++)
        {
            details.Attachments.Add(new Asset
            {
                ProjectId = details.ProjectId,
                FileName = PlainString.From($"attachment-{i}.jpg"),
                Extension = FileExtension.From(PlainString.From("jpg")),
                Url = HttpUrl.TryFrom(
                    PlainString.From("https://nafezly-production.fra1.cdn.digitaloceanspaces.com/uploads/projects/test" + i + ".jpg"),
                    out var url) ? url : null,
                RequiresAuth = PlainBool.False,
            });
        }

        return details;
    }

    /// <summary>Canonical project URL for a source — delegates to the source's own builder.</summary>
    public static ProjectUrl CanonicalUrl(SourceId source, SiteProjectId id, ProjectTitle title)
    {
        var descriptor = source == NafezlySource.Instance.Id ? (ISourceDescriptor)NafezlySource.Instance : MostaqlSource.Instance;
        var canonical = descriptor.BuildCanonicalProjectUrl(id, title);
        return ProjectUrl.From(canonical.Primitive.AsPlain());
    }
}

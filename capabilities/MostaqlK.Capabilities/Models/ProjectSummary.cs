using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Models;

/// <summary>
/// Lightweight representation of a project as it appears in the listing feed, before
/// enrichment. Backs the project card in <c>Features/Projects/Views/ProjectCard.xaml</c>.
/// </summary>
public sealed class ProjectSummary
{
    /// <summary>Which monitored site this project came from.</summary>
    public SourceId Source { get; set; } = SourceId.LegacyDefaultSource;

    /// <summary>The site-local numeric id (what the site's own URLs carry), unique only within <see cref="Source"/>.</summary>
    public SiteProjectId ProjectId { get; set; }

    public ProjectTitle Title { get; set; }

    public ProjectUrl Url { get; set; }

    public PlainString ClientName { get; set; } = PlainString.Empty;

    /// <summary>
    /// The listing card's owner sub-line (nafezly: the country under the name, e.g. "مصر"). Stored
    /// per project; the card falls back to the descriptor's <c>OwnerFallbackMeta</c> when absent.
    /// </summary>
    public NonEmptyString? ClientMeta { get; set; }

    public NonNegativeInt PublishTimeNumber { get; set; }

    public PlainString PublishTimeText { get; set; } = PlainString.Empty;

    public ProposalCount ProposalCount { get; set; }

    public PlainString ProposalCountText { get; set; } = PlainString.Empty;

    public NonEmptyString? Budget { get; set; }

    public DurationDays? DeliveryDays { get; set; }

    public PlainString SkillsText { get; set; } = PlainString.Empty;

    public PlainString Description { get; set; } = PlainString.Empty;

    public NonEmptyString? ProjectStatus { get; set; }

    public PlainBool IsUnread { get; set; } = PlainBool.True;

    public EnrichmentStatus EnrichmentStatus { get; set; } = EnrichmentStatus.Pending;

    public UtcTimestamp DiscoveredAt { get; set; }

    /// <summary>
    /// Timestamp at which this project's enrichment fully completed — set by whichever source
    /// module owns the row, the moment its detail parser succeeds. Null while the project is still
    /// pending/being enriched. This — not
    /// <see cref="DiscoveredAt"/> — is what the feed sorts by, so a project only jumps to the
    /// top of the list once its enrichment has genuinely finished.
    /// </summary>
    public UtcTimestamp? EnrichedAt { get; set; }
}

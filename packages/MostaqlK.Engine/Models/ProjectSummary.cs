using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;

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
    public long ProjectId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    public string ClientName { get; set; } = string.Empty;

    /// <summary>
    /// The listing card's owner sub-line (nafezly: the country under the name, e.g. "مصر"). Stored
    /// per project; the card falls back to the descriptor's <c>OwnerFallbackMeta</c> when absent.
    /// </summary>
    public string? ClientMeta { get; set; }

    public int PublishTimeNumber { get; set; }

    public string PublishTimeText { get; set; } = string.Empty;

    public int ProposalCount { get; set; }

    public string ProposalCountText { get; set; } = string.Empty;

    public string? Budget { get; set; }

    public int? DeliveryDays { get; set; }

    public string SkillsText { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string? ProjectStatus { get; set; }

    public bool IsUnread { get; set; } = true;

    public EnrichmentStatus EnrichmentStatus { get; set; } = EnrichmentStatus.Pending;

    public DateTimeOffset DiscoveredAt { get; set; }

    /// <summary>
    /// Timestamp at which this project's enrichment fully completed — set by whichever source
    /// module owns the row, the moment its detail parser succeeds. Null while the project is still
    /// pending/being enriched. This — not
    /// <see cref="DiscoveredAt"/> — is what the feed sorts by, so a project only jumps to the
    /// top of the list once its enrichment has genuinely finished.
    /// </summary>
    public DateTimeOffset? EnrichedAt { get; set; }
}

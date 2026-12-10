using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;

namespace MostaqlK.Models;

/// <summary>
/// Fully enriched project, fetched from the project's own detail page after discovery.
/// Backs the project details page described in <c>project-details.html</c>.
/// </summary>
public sealed class ProjectDetails
{
    /// <summary>Which monitored site this project came from.</summary>
    public SourceId Source { get; set; } = SourceId.LegacyDefaultSource;

    /// <summary>The site-local numeric id, unique only within <see cref="Source"/>.</summary>
    public long ProjectId { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string? Budget { get; set; }

    /// <summary>
    /// The site's project-kind row (mostaql «نوع المشروع»: «مبلغ ثابت» one-off vs «عقد متجدد»
    /// recurring contract), stored verbatim like the other meta values. Null on sources/pages
    /// that do not carry the row (nafezly, pre-feature mostaql pages).
    /// </summary>
    public string? ProjectType { get; set; }

    /// <summary>
    /// The renewal cadence row (mostaql «يتجدد كل»: «أسبوع»/«شهر»/«3 أشهر»), present only on
    /// recurring-contract projects. Separate from <see cref="ProjectType"/> so each stays an
    /// atomic scraped fact; the UI composes them into rows via the source's SchemaMap.
    /// </summary>
    public string? RenewalPeriod { get; set; }

    public int? DeliveryDays { get; set; }

    public string? ProjectStatus { get; set; }

    /// <summary>
    /// The freelancer a project was awarded to (منفذ المشروع), scraped from the detail page.
    /// Populated only by sources whose pages expose it anonymously
    /// (<see cref="SourceCapabilities.HasExecutorInfo"/> — nafezly on awarded projects); null
    /// everywhere else (mostaql never carries it, nafezly open projects have none yet). The UI
    /// renders the executor block iff the capability holds AND a value is present.
    /// </summary>
    public string? ExecutorName { get; set; }

    public int PublishTimeNumber { get; set; }

    public string PublishTimeText { get; set; } = string.Empty;

    public int ProposalCount { get; set; }

    public string ProposalCountText { get; set; } = string.Empty;

    public List<ProjectSkill> Skills { get; set; } = [];

    public Owner Owner { get; set; } = new();

    public List<Asset> Attachments { get; set; } = [];

    /// <summary>
    /// The offer rows on the project's own page (v4 R3.4). Empty means the source shows no offers
    /// anonymously, or the page carried none — it is never a partial list presented as the whole
    /// field, and the repository keeps the previous set when a crawl returns nothing (R2.8's rule
    /// that a failed read must not replace good evidence, applied one table earlier).
    /// </summary>
    public List<ProjectBidder> Bidders { get; set; } = [];

    public EnrichmentStatus EnrichmentStatus { get; set; } = EnrichmentStatus.Pending;

    public DateTimeOffset DiscoveredAt { get; set; }

    public DateTimeOffset? EnrichedAt { get; set; }

    /// <summary>
    /// Bounded one-line detail of the last scrape failure ("CODE: message", see
    /// <see cref="Core.DomainError.PersistenceDetail"/>), stamped by the worker/admin failure
    /// paths and cleared by the next successful detail upsert. Null while the project has never
    /// failed (or recovered). Diagnostics only — the UI does not render it.
    /// </summary>
    public string? EnrichmentError { get; set; }

    /// <summary>UTC timestamp of the failure <see cref="EnrichmentError"/> describes.</summary>
    public string? EnrichmentErrorAt { get; set; }

    /// <summary>
    /// Resolved value/source/confidence for every meta-row field considered by
    /// <c>Infrastructure.Http.Parsers.DetailParser</c>'s structural/inference combinator
    /// (mirrors pipeline.py's <c>parse_project()</c> "fields" dict), keyed by field name
    /// (e.g. "project_status", "published_date", "hire_rate"). Populated for drift-detection
    /// and debugging purposes even for fields with no dedicated property above.
    /// </summary>
    public Dictionary<string, FieldResolution> FieldProvenance { get; set; } = new();

    /// <summary>
    /// Fields where the structural and inference-engine values disagreed (mirrors
    /// pipeline.py's <c>mismatches</c> list), kept for drift detection.
    /// </summary>
    public List<FieldMismatch> Mismatches { get; set; } = [];
}

/// <summary>Resolved value plus provenance for a single meta-row field. See <see cref="ProjectDetails.FieldProvenance"/>.</summary>
public sealed record FieldResolution(string? Value, string Source, double Confidence);

/// <summary>A structural/inference disagreement recorded for a single field. See <see cref="ProjectDetails.Mismatches"/>.</summary>
public sealed record FieldMismatch(string Field, string? StructuralValue, string? InferenceValue);

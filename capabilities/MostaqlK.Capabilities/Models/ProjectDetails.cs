using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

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
    public SiteProjectId ProjectId { get; set; }

    public ProjectTitle Title { get; set; }

    public ProjectUrl Url { get; set; }

    public PlainString Description { get; set; } = PlainString.Empty;

    public BudgetText? Budget { get; set; }

    /// <summary>
    /// The site's project-kind row (mostaql «نوع المشروع»: «مبلغ ثابت» one-off vs «عقد متجدد»
    /// recurring contract), stored verbatim like the other meta values. Null on sources/pages
    /// that do not carry the row (nafezly, pre-feature mostaql pages).
    /// </summary>
    public ProjectTypeText? ProjectType { get; set; }

    /// <summary>
    /// The renewal cadence row (mostaql «يتجدد كل»: «أسبوع»/«شهر»/«3 أشهر»), present only on
    /// recurring-contract projects. Separate from <see cref="ProjectType"/> so each stays an
    /// atomic scraped fact; the UI composes them into rows via the source's SchemaMap.
    /// </summary>
    public RenewalPeriodText? RenewalPeriod { get; set; }

    public DurationDays? DeliveryDays { get; set; }

    public ProjectStatusText? ProjectStatus { get; set; }

    /// <summary>
    /// Owner meta line scraped from the detail page — mostaql: the owner's profession/job
    /// title («مدير تنفيذي» beside «صاحب المشروع»); nafezly: the owner's country. Mirrors
    /// <see cref="ProjectSummary.ClientMeta"/>; null when the page does not carry the line.
    /// </summary>
    public ClientMetaText? ClientMeta { get; set; }

    /// <summary>
    /// The freelancer a project was awarded to (منفذ المشروع), scraped from the detail page.
    /// Populated only by sources whose pages expose it anonymously
    /// (<see cref="SourceCapabilities.HasExecutorInfo"/> — nafezly on awarded projects); null
    /// everywhere else (mostaql never carries it, nafezly open projects have none yet). The UI
    /// renders the executor block iff the capability holds AND a value is present.
    /// </summary>
    public PersonName? ExecutorName { get; set; }

    public NonNegativeInt PublishTimeNumber { get; set; }

    public PlainString PublishTimeText { get; set; } = PlainString.Empty;

    public ProposalCount ProposalCount { get; set; }

    public PlainString ProposalCountText { get; set; } = PlainString.Empty;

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

    public UtcTimestamp DiscoveredAt { get; set; }

    public UtcTimestamp? EnrichedAt { get; set; }

    /// <summary>
    /// Bounded one-line detail of the last scrape failure ("CODE: message", see
    /// <see cref="Core.DomainError.PersistenceDetail"/>), stamped by the worker/admin failure
    /// paths and cleared by the next successful detail upsert. Null while the project has never
    /// failed (or recovered). Diagnostics only — the UI does not render it.
    /// </summary>
    public DiagnosticMessage? EnrichmentError { get; set; }

    /// <summary>UTC timestamp of the failure <see cref="EnrichmentError"/> describes.</summary>
    public UtcTimestamp? EnrichmentErrorAt { get; set; }

    /// <summary>
    /// Resolved value/source/confidence for every meta-row field considered by
    /// <c>Infrastructure.Http.Parsers.DetailParser</c>'s structural/inference combinator
    /// (mirrors pipeline.py's <c>parse_project()</c> "fields" dict), keyed by field name
    /// (e.g. "project_status", "published_date", "hire_rate"). Populated for drift-detection
    /// and debugging purposes even for fields with no dedicated property above.
    /// </summary>
    public Dictionary<FieldKey, FieldResolution> FieldProvenance { get; set; } = new();

    /// <summary>
    /// Fields where the structural and inference-engine values disagreed (mirrors
    /// pipeline.py's <c>mismatches</c> list), kept for drift detection.
    /// </summary>
    public List<FieldMismatch> Mismatches { get; set; } = [];

    /// <summary>
    /// Lossless source-declared attribute facts scraped from this project's pages
    /// (ADR-0022, core v15). Persisted to <c>project_attributes</c> alongside the
    /// canonical columns; empty when the source exposes nothing beyond the
    /// canonical fields. Never a partial list presented as complete — parsers
    /// only append facts they actually observed.
    /// </summary>
    public List<ScrapedAttributeValue> Attributes { get; set; } = [];

    // ── Medallion canonical shape metadata (ADR-0023, core v16) ──────────────
    // Populated by each source's ISourceToCanonicalProjector; null means the
    // write path is not medallion-aware and the repository stores the honest
    // 'unknown' default. These never fabricate: 'unset'/'anonymous'/
    // 'auth_gated' are first-class states, not missing data.

    /// <summary>Polymorphic budget shape — how <see cref="Budget"/> should be read.</summary>
    public BudgetShapeKind? BudgetShape { get; set; }

    /// <summary>Lower bound in <see cref="BudgetCurrency"/> when the shape carries one.</summary>
    public NonNegativeDecimal? BudgetMin { get; set; }

    /// <summary>Upper bound in <see cref="BudgetCurrency"/> when the shape carries one.</summary>
    public NonNegativeDecimal? BudgetMax { get; set; }

    /// <summary>ISO-4217 currency of <see cref="BudgetMin"/>/<see cref="BudgetMax"/>.</summary>
    public CurrencyIso? BudgetCurrency { get; set; }

    /// <summary>Polymorphic duration shape — how delivery time should be read.</summary>
    public DurationShapeKind? DurationShape { get; set; }

    /// <summary>Whether the client identity is named, anonymous, or auth-gated.</summary>
    public ClientIdentityState? ClientIdentityState { get; set; }

    /// <summary>UTC instant the owning Bronze row was last synced (set by BronzeSilverCoordinator).</summary>
    public UtcTimestamp? BronzeSyncedAtUtc { get; set; }
}

/// <summary>Resolved value plus provenance for a single meta-row field. See <see cref="ProjectDetails.FieldProvenance"/>.</summary>
public sealed record FieldResolution(PlainString? Value, ExtractionPath Source, UnitIntervalDouble Confidence);

/// <summary>A structural/inference disagreement recorded for a single field. See <see cref="ProjectDetails.Mismatches"/>.</summary>
public sealed record FieldMismatch(FieldKey Field, PlainString? StructuralValue, PlainString? InferenceValue);

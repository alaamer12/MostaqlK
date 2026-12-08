using MostaqlK.Core.Conventions;
using MostaqlK.Core.Types.Brands;
using MostaqlK.Core.Types.Shapes;

namespace MostaqlK.Core.Capabilities;

/// <summary>
/// Single-origin catalog of canonical capability identifiers and baseline declarations so
/// parity reports and source manifests share labels, hierarchy, and schema pointers without duplication.
/// </summary>
public static class CapabilityCatalog
{
    /// <summary>Market pulse and overview metrics capability.</summary>
    public static CapabilityId MarketPulse { get; } = CapabilityId.From("market_pulse");

    /// <summary>Project award and closure outcome tracking capability.</summary>
    public static CapabilityId AwardOutcomes { get; } = CapabilityId.From("award_outcomes");

    /// <summary>Bid velocity and proposal rate capability.</summary>
    public static CapabilityId BidVelocity { get; } = CapabilityId.From("bid_velocity");

    /// <summary>Economics, pricing, and budget distribution capability.</summary>
    public static CapabilityId Economics { get; } = CapabilityId.From("economics");

    /// <summary>Skills and niche taxonomy analytics capability.</summary>
    public static CapabilityId Skills { get; } = CapabilityId.From("skills");

    /// <summary>Client and project owner intelligence capability.</summary>
    public static CapabilityId Clients { get; } = CapabilityId.From("clients");

    /// <summary>Per-project bidder and performer profile visibility capability.</summary>
    public static CapabilityId BidderProfiles { get; } = CapabilityId.From("bidder_profiles");

    /// <summary>Individual bidder price and delivery duration micro-capability.</summary>
    public static CapabilityId BidderPriceAndDuration { get; } = CapabilityId.From("bidder_profiles.price_and_duration");

    /// <summary>Posting timing and activity heatmap capability.</summary>
    public static CapabilityId Timing { get; } = CapabilityId.From("timing");

    /// <summary>Project content briefs and description capability.</summary>
    public static CapabilityId ContentBriefs { get; } = CapabilityId.From("content_briefs");

    /// <summary>Project brief file attachments micro-capability.</summary>
    public static CapabilityId Attachments { get; } = CapabilityId.From("content_briefs.attachments");

    /// <summary>Sniper and personalized winnability scoring capability.</summary>
    public static CapabilityId SniperScoring { get; } = CapabilityId.From("sniper_scoring");

    /// <summary>Open freelance projects catalog capability.</summary>
    public static CapabilityId CatalogProjects { get; } = CapabilityId.From("catalog_projects");

    /// <summary>Packaged freelance services catalog capability.</summary>
    public static CapabilityId CatalogServices { get; } = CapabilityId.From("catalog_services");

    /// <summary>Awarded executor name column on <c>projects.executor_name</c>.</summary>
    public static CapabilityId ColumnExecutorName { get; } = CapabilityId.From("award_outcomes.executor_name");

    /// <summary>Project type column on <c>projects.project_type</c>.</summary>
    public static CapabilityId ColumnProjectType { get; } = CapabilityId.From("catalog_projects.project_type");

    /// <summary>Recurring renewal period column on <c>projects.renewal_period</c>.</summary>
    public static CapabilityId ColumnRenewalPeriod { get; } = CapabilityId.From("catalog_projects.renewal_period");

    /// <summary>Owner hiring rate column on <c>owners.hiring_rate_percent</c>.</summary>
    public static CapabilityId ColumnOwnerHireRate { get; } = CapabilityId.From("clients.owner_hire_rate");

    /// <summary>Owner country/sub-line column on <c>projects.client_meta</c>.</summary>
    public static CapabilityId ColumnOwnerCountry { get; } = CapabilityId.From("clients.owner_country");

    /// <summary>Automatic 21-day project closure lifecycle micro-capability.</summary>
    public static CapabilityId LifecycleAutoClose21d { get; } = CapabilityId.From("award_outcomes.auto_close_21d");

    /// <summary>
    /// Canonical baseline capability declarations defining labels, granularity, schema pointers,
    /// and Admin routes once for parity computation and source manifests.
    /// </summary>
    public static IReadOnlyList<CapabilityDeclaration> BaselineDefinitions { get; } =
    [
        Baseline(MarketPulse, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Overview),
        Baseline(AwardOutcomes, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Lifecycle),
        Baseline(BidVelocity, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Lifecycle),
        Baseline(Economics, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Economics),
        Baseline(Skills, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Skills),
        Baseline(Clients, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Clients),
        Baseline(BidderProfiles, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Freelancers),
        Baseline(BidderPriceAndDuration, CapabilityGranularity.Micro, CapabilityAvailability.AuthenticatedOnly, AdminPageKey.Freelancers, new SchemaColumnRef("project_bid_observations", "bid_amount")),
        Baseline(Timing, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Timing),
        Baseline(ContentBriefs, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Content),
        Baseline(Attachments, CapabilityGranularity.Micro, CapabilityAvailability.Public, AdminPageKey.Content, new SchemaColumnRef("assets", "file_name")),
        Baseline(SniperScoring, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Scoring),
        Baseline(CatalogProjects, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Overview),
        Baseline(CatalogServices, CapabilityGranularity.Feature, CapabilityAvailability.Exclusive, AdminPageKey.Overview),
        Baseline(ColumnExecutorName, CapabilityGranularity.Column, CapabilityAvailability.Exclusive, AdminPageKey.Lifecycle, new SchemaColumnRef("projects", "executor_name")),
        Baseline(ColumnProjectType, CapabilityGranularity.Column, CapabilityAvailability.Exclusive, AdminPageKey.Overview, new SchemaColumnRef("projects", "project_type")),
        Baseline(ColumnRenewalPeriod, CapabilityGranularity.Column, CapabilityAvailability.Exclusive, AdminPageKey.Overview, new SchemaColumnRef("projects", "renewal_period")),
        Baseline(ColumnOwnerHireRate, CapabilityGranularity.Column, CapabilityAvailability.Public, AdminPageKey.Clients, new SchemaColumnRef("owners", "hiring_rate_percent")),
        Baseline(ColumnOwnerCountry, CapabilityGranularity.Column, CapabilityAvailability.Public, AdminPageKey.Clients, new SchemaColumnRef("projects", "client_meta")),
        Baseline(LifecycleAutoClose21d, CapabilityGranularity.Micro, CapabilityAvailability.Exclusive, AdminPageKey.Lifecycle),
    ];

    private static CapabilityDeclaration Baseline(
        CapabilityId id,
        CapabilityGranularity granularity,
        CapabilityAvailability availability,
        AdminPageKey pageKey,
        SchemaColumnRef? columnRef = null) =>
        new(
            id,
            granularity,
            availability,
            labelKey: LabelKey.From($"cap.{id.Value}"),
            columnRef: columnRef,
            pageKey: pageKey);

    private static readonly IReadOnlyDictionary<CapabilityId, CapabilityDeclaration> BaselineById =
        BaselineDefinitions.ToDictionary(static d => d.Id);

    /// <summary>
    /// Looks up a canonical baseline declaration by <paramref name="id"/>, or returns <see langword="null"/>.
    /// </summary>
    public static CapabilityDeclaration? FindBaseline(CapabilityId id) =>
        BaselineById.GetValueOrDefault(id);

    /// <summary>
    /// Derives a source-specific <see cref="CapabilityDeclaration"/> from a canonical baseline entry
    /// without duplicating labels, granularity, schema pointers, or admin route metadata.
    /// </summary>
    public static CapabilityDeclaration ForSource(
        CapabilityId id,
        CapabilityAvailability availability,
        string? reason = null,
        string? workaround = null)
    {
        CapabilityDeclaration? baseline = FindBaseline(id);
        if (baseline is null)
        {
            throw new ArgumentException($"Unknown baseline capability '{id}'.", nameof(id));
        }

        return baseline with
        {
            Availability = availability,
            Reason = Presence.NullIfBlank(reason),
            Workaround = Presence.NullIfBlank(workaround),
        };
    }
}

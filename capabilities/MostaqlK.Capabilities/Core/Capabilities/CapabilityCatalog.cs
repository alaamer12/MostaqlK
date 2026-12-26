using MostaqlK.Core.Conventions;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Core.Capabilities;

/// <summary>
/// Single-origin catalog of canonical capability identifiers and baseline declarations so
/// parity reports and source manifests share labels, hierarchy, and schema pointers without duplication.
/// </summary>
public static class CapabilityCatalog
{
    /// <summary>Market pulse and overview metrics capability.</summary>
    public static CapabilityId MarketPulse { get; } = CapabilityId.From(PlainString.From("market_pulse"));

    /// <summary>Project award and closure outcome tracking capability.</summary>
    public static CapabilityId AwardOutcomes { get; } = CapabilityId.From(PlainString.From("award_outcomes"));

    /// <summary>Bid velocity and proposal rate capability.</summary>
    public static CapabilityId BidVelocity { get; } = CapabilityId.From(PlainString.From("bid_velocity"));

    /// <summary>Economics, pricing, and budget distribution capability.</summary>
    public static CapabilityId Economics { get; } = CapabilityId.From(PlainString.From("economics"));

    /// <summary>Skills and niche taxonomy analytics capability.</summary>
    public static CapabilityId Skills { get; } = CapabilityId.From(PlainString.From("skills"));

    /// <summary>Client and project owner intelligence capability.</summary>
    public static CapabilityId Clients { get; } = CapabilityId.From(PlainString.From("clients"));

    /// <summary>Per-project bidder and performer profile visibility capability.</summary>
    public static CapabilityId BidderProfiles { get; } = CapabilityId.From(PlainString.From("bidder_profiles"));

    /// <summary>Individual bidder price and delivery duration micro-capability.</summary>
    public static CapabilityId BidderPriceAndDuration { get; } = CapabilityId.From(PlainString.From("bidder_profiles.price_and_duration"));

    /// <summary>Posting timing and activity heatmap capability.</summary>
    public static CapabilityId Timing { get; } = CapabilityId.From(PlainString.From("timing"));

    /// <summary>Project content briefs and description capability.</summary>
    public static CapabilityId ContentBriefs { get; } = CapabilityId.From(PlainString.From("content_briefs"));

    /// <summary>Project brief file attachments micro-capability.</summary>
    public static CapabilityId Attachments { get; } = CapabilityId.From(PlainString.From("content_briefs.attachments"));

    /// <summary>Sniper and personalized winnability scoring capability.</summary>
    public static CapabilityId SniperScoring { get; } = CapabilityId.From(PlainString.From("sniper_scoring"));

    /// <summary>Open freelance projects catalog capability.</summary>
    public static CapabilityId CatalogProjects { get; } = CapabilityId.From(PlainString.From("catalog_projects"));

    /// <summary>Packaged freelance services catalog capability.</summary>
    public static CapabilityId CatalogServices { get; } = CapabilityId.From(PlainString.From("catalog_services"));

    /// <summary>Awarded executor name column on <c>projects.executor_name</c>.</summary>
    public static CapabilityId ColumnExecutorName { get; } = CapabilityId.From(PlainString.From("award_outcomes.executor_name"));

    /// <summary>Project type column on <c>projects.project_type</c>.</summary>
    public static CapabilityId ColumnProjectType { get; } = CapabilityId.From(PlainString.From("catalog_projects.project_type"));

    /// <summary>Recurring renewal period column on <c>projects.renewal_period</c>.</summary>
    public static CapabilityId ColumnRenewalPeriod { get; } = CapabilityId.From(PlainString.From("catalog_projects.renewal_period"));

    /// <summary>Owner hiring rate column on <c>owners.hiring_rate_percent</c>.</summary>
    public static CapabilityId ColumnOwnerHireRate { get; } = CapabilityId.From(PlainString.From("clients.owner_hire_rate"));

    /// <summary>Owner country/sub-line column on <c>projects.client_meta</c>.</summary>
    public static CapabilityId ColumnOwnerCountry { get; } = CapabilityId.From(PlainString.From("clients.owner_country"));

    /// <summary>Automatic 21-day project closure lifecycle micro-capability.</summary>
    public static CapabilityId LifecycleAutoClose21d { get; } = CapabilityId.From(PlainString.From("award_outcomes.auto_close_21d"));

    /// <summary>
    /// Canonical baseline capability declarations defining labels, granularity, schema pointers,
    /// and Admin routes once for parity computation and source manifests.
    /// </summary>
    public static IReadOnlyList<CapabilityDeclaration> BaselineDefinitions { get; } =
    [
        Baseline(MarketPulse, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Overview,
            artifactBindings: ApiDashboard()),
        Baseline(AwardOutcomes, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Lifecycle,
            artifactBindings: ApiDashboard()),
        Baseline(BidVelocity, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Lifecycle,
            artifactBindings: ApiDashboard()),
        Baseline(Economics, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Economics,
            artifactBindings: ApiDashboard()),
        Baseline(Skills, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Skills,
            artifactBindings: ApiDashboard()),
        Baseline(Clients, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Clients,
            artifactBindings: ApiDashboard()),
        Baseline(BidderProfiles, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Freelancers),
        Baseline(BidderPriceAndDuration, CapabilityGranularity.Micro, CapabilityAvailability.AuthenticatedOnly, AdminPageKey.Freelancers, Col("project_bid_observations", "bid_amount")),
        Baseline(Timing, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Timing),
        Baseline(ContentBriefs, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Content),
        Baseline(Attachments, CapabilityGranularity.Micro, CapabilityAvailability.Public, AdminPageKey.Content, Col("assets", "file_name")),
        Baseline(SniperScoring, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Scoring),
        Baseline(CatalogProjects, CapabilityGranularity.Feature, CapabilityAvailability.Public, AdminPageKey.Overview,
            artifactBindings:
            [
                Binding(CapabilityArtifactKind.ApiContract, "api.v1.projects"),
                Binding(CapabilityArtifactKind.FilterFacet, "facet.category"),
                Binding(CapabilityArtifactKind.FilterFacet, "facet.sort"),
            ]),
        Baseline(CatalogServices, CapabilityGranularity.Feature, CapabilityAvailability.Exclusive, AdminPageKey.Overview),
        Baseline(ColumnExecutorName, CapabilityGranularity.Column, CapabilityAvailability.Exclusive, AdminPageKey.Lifecycle, Col("projects", "executor_name")),
        Baseline(ColumnProjectType, CapabilityGranularity.Column, CapabilityAvailability.Exclusive, AdminPageKey.Overview, Col("projects", "project_type")),
        Baseline(ColumnRenewalPeriod, CapabilityGranularity.Column, CapabilityAvailability.Exclusive, AdminPageKey.Overview, Col("projects", "renewal_period")),
        Baseline(ColumnOwnerHireRate, CapabilityGranularity.Column, CapabilityAvailability.Public, AdminPageKey.Clients, Col("owners", "hiring_rate_percent")),
        Baseline(ColumnOwnerCountry, CapabilityGranularity.Column, CapabilityAvailability.Public, AdminPageKey.Clients, Col("projects", "client_meta")),
        Baseline(LifecycleAutoClose21d, CapabilityGranularity.Micro, CapabilityAvailability.Exclusive, AdminPageKey.Lifecycle),
    ];

    private static SchemaColumnRef Col(string table, string column) =>
        new(TableName.From(PlainString.From(table)), ColumnName.From(PlainString.From(column)));

    private static CapabilityArtifactBinding Binding(CapabilityArtifactKind kind, string coordinate) =>
        new(kind, NonEmptyString.From(PlainString.From(coordinate)));

    private static CapabilityArtifactBinding[] ApiDashboard() =>
        [Binding(CapabilityArtifactKind.ApiContract, "api.v1.dashboard")];

    private static CapabilityDeclaration Baseline(
        CapabilityId id,
        CapabilityGranularity granularity,
        CapabilityAvailability availability,
        AdminPageKey pageKey,
        SchemaColumnRef? columnRef = null,
        IReadOnlyList<CapabilityArtifactBinding>? artifactBindings = null) =>
        new(
            id,
            granularity,
            availability,
            labelKey: LabelKey.From(PlainString.From($"cap.{id}")),
            columnRef: columnRef,
            pageKey: pageKey,
            artifactBindings: artifactBindings);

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
        NonEmptyString? reason = null,
        NonEmptyString? workaround = null)
    {
        CapabilityDeclaration? baseline = FindBaseline(id);
        if (baseline is null)
        {
            throw new ArgumentException($"Unknown baseline capability '{id}'.", nameof(id));
        }

        return baseline with
        {
            Availability = availability,
            Reason = reason,
            Workaround = workaround,
        };
    }

    /// <summary>
    /// Convenience boundary helper deriving a source-specific <see cref="CapabilityDeclaration"/>
    /// from raw literal <paramref name="reason"/> and <paramref name="workaround"/> strings.
    /// </summary>
    public static CapabilityDeclaration ForSource(
        CapabilityId id,
        CapabilityAvailability availability,
        PlainString? reason,
        PlainString? workaround = null) =>
        ForSource(
            id,
            availability,
            reason is { } r && r.TryToNonEmpty(out NonEmptyString nonEmptyReason) ? nonEmptyReason : null,
            workaround is { } w && w.TryToNonEmpty(out NonEmptyString nonEmptyWorkaround) ? nonEmptyWorkaround : null);
}

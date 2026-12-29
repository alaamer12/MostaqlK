using MostaqlK.Core.FeatureFlags;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.FeatureFlags;

/// <summary>
/// Admin-owned flag catalog: the Platform API v1 master switch. This host is
/// also the 3NF server authority — <c>AdminFeatureFlagSchemaModule</c> persists
/// these definitions for operator control.
/// </summary>
public static class AdminFlags
{
    private static FeatureFlagKey Key(string raw) => FeatureFlagKey.From(PlainString.From(raw));

    // owner: admin · type: ops · review-by: 2027-06-01
    public static FeatureFlagKey OpsPlatformApiV1 { get; } = Key("ops.platform_api.v1.enabled");

    // owner: admin · type: ops · review-by: 2027-06-01
    public static FeatureFlagKey OpsSourcesElharefaBrowserFallback { get; } =
        Key("ops.sources.elharefa_fallback.enabled");

    /// <summary>Admin-owned definitions.</summary>
    public static IReadOnlyList<FeatureFlagDefinition> Definitions { get; } =
    [
        new FeatureFlagDefinition(
            OpsPlatformApiV1,
            FlagType.Ops,
            FlagMode.SoftGate,
            FlagStatus.On,
            Parent: null,
            NonEmptyString.From(PlainString.From("admin")),
            PlainBool.True,
            PlainString.From("2027-06-01"),
            CleanupTicket: null,
            NonEmptyString.From(PlainString.From("Platform API v1 consumer surface."))),
        new FeatureFlagDefinition(
            OpsSourcesElharefaBrowserFallback,
            FlagType.Ops,
            FlagMode.SoftGate,
            FlagStatus.Off,
            Parent: MostaqlKFlags.RelSourcesElharefa,
            NonEmptyString.From(PlainString.From("admin")),
            PlainBool.False,
            PlainString.From("2027-06-01"),
            CleanupTicket: null,
            NonEmptyString.From(PlainString.From(
                "Playwright browser fallback for the Elharefa JSON API — last resort when the primary HttpClient path is blocked."))),
    ];

    /// <summary>Cross-surface catalog merged with the admin-owned definitions.</summary>
    public static FlagCatalog Catalog { get; } =
        MostaqlKFlags.Catalog.Merge(FlagCatalog.Create(Definitions));
}

/// <summary>
/// Admin read facade over admin-owned flags; endpoints and pages ask business
/// questions and never see flag keys (FacadeBoundaryGate G10).
/// </summary>
public interface IPlatformApiFeatureFacade
{
    /// <summary>Whether Platform API v1 endpoints are enabled.</summary>
    public PlainBool IsPlatformApiV1Enabled { get; }
}

/// <summary><see cref="IPlatformApiFeatureFacade"/> backed by <see cref="IFeatureFlagEvaluator"/>.</summary>
public sealed class PlatformApiFeatureFacade : IPlatformApiFeatureFacade
{
    private readonly IFeatureFlagEvaluator _evaluator;

    /// <summary>Initializes the facade over <paramref name="evaluator"/>.</summary>
    public PlatformApiFeatureFacade(IFeatureFlagEvaluator evaluator)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        _evaluator = evaluator;
    }

    /// <inheritdoc />
    public PlainBool IsPlatformApiV1Enabled =>
        _evaluator.IsEnabled(AdminFlags.OpsPlatformApiV1);
}

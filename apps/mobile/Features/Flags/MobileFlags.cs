using MostaqlK.Core.FeatureFlags;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Features.Flags;

/// <summary>
/// Mobile-owned flag catalog: host-only keys that never belong in
/// <c>Foundation</c> or the cross-surface <c>MostaqlKFlags</c> catalog.
/// </summary>
public static class MobileFlags
{
    private static FeatureFlagKey Key(string raw) => FeatureFlagKey.From(PlainString.From(raw));

    // owner: mobile · type: ops · review-by: 2027-06-01
    public static FeatureFlagKey OpsMobileBackgroundPolling { get; } =
        Key("ops.mobile.background_polling.enabled");

    /// <summary>Mobile-owned definitions.</summary>
    public static IReadOnlyList<FeatureFlagDefinition> Definitions { get; } =
    [
        new FeatureFlagDefinition(
            OpsMobileBackgroundPolling,
            FlagType.Ops,
            FlagMode.SoftGate,
            FlagStatus.On,
            Parent: null,
            NonEmptyString.From(PlainString.From("mobile")),
            PlainBool.True,
            PlainString.From("2027-06-01"),
            CleanupTicket: null,
            NonEmptyString.From(PlainString.From("Mobile background polling (foreground service / periodic jobs)."))),
    ];

    /// <summary>Cross-surface catalog merged with the mobile-owned definitions.</summary>
    public static FlagCatalog Catalog { get; } =
        MostaqlKFlags.Catalog.Merge(FlagCatalog.Create(Definitions));
}

/// <summary>
/// Mobile read facade over the mobile-owned flags; UI and services ask business
/// questions and never see flag keys (FacadeBoundaryGate G10).
/// </summary>
public interface IMobileFeatureFacade
{
    /// <summary>Whether mobile background polling (foreground service / periodic jobs) is enabled.</summary>
    public PlainBool CanUseBackgroundPolling { get; }
}

/// <summary><see cref="IMobileFeatureFacade"/> backed by <see cref="IFeatureFlagEvaluator"/>.</summary>
public sealed class MobileFeatureFacade : IMobileFeatureFacade
{
    private readonly IFeatureFlagEvaluator _evaluator;

    /// <summary>Initializes the facade over <paramref name="evaluator"/>.</summary>
    public MobileFeatureFacade(IFeatureFlagEvaluator evaluator)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        _evaluator = evaluator;
    }

    /// <inheritdoc />
    public PlainBool CanUseBackgroundPolling =>
        _evaluator.IsEnabled(MobileFlags.OpsMobileBackgroundPolling);
}

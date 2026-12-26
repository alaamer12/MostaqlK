using MostaqlK.Core.FeatureFlags;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Telegram.FeatureFlags;

/// <summary>
/// Telegram-owned flag catalog: the bot module master switch plus delivery,
/// signups, and release flags. Host-only keys — never in
/// <c>Foundation</c> or the cross-surface <c>MostaqlKFlags</c> catalog.
/// </summary>
public static class TelegramFlags
{
    private static FeatureFlagKey Key(string raw) => FeatureFlagKey.From(PlainString.From(raw));

    // owner: telegram · type: ops · review-by: 2027-06-01
    public static FeatureFlagKey OpsTelegramModule { get; } = Key("ops.telegram.module.enabled");

    // owner: telegram · type: ops · review-by: 2027-06-01
    public static FeatureFlagKey OpsTelegramDelivery { get; } = Key("ops.telegram.delivery.enabled");

    // owner: telegram · type: ops · review-by: 2027-06-01
    public static FeatureFlagKey OpsTelegramSignups { get; } = Key("ops.telegram.signups.enabled");

    // owner: telegram · type: release · review-by: 2027-06-01 · cleanup: TG-201
    public static FeatureFlagKey RelTelegramDigestBatching { get; } = Key("rel.telegram.delivery.digest_batching");

    // owner: telegram · type: release · review-by: 2027-06-01 · cleanup: TG-202
    public static FeatureFlagKey RelTelegramWebhookMode { get; } = Key("rel.telegram.transport.webhook_mode");

    // owner: telegram · type: release · review-by: 2027-06-01 · cleanup: TG-203
    public static FeatureFlagKey RelTelegramSavedQueries { get; } = Key("rel.telegram.queries.saved_queries");

    private static FeatureFlagDefinition Def(
        FeatureFlagKey key,
        FlagType type,
        PlainBool safeDefault,
        FeatureFlagKey? parent = null,
        NonEmptyString? cleanupTicket = null) =>
        new(
            key,
            type,
            FlagMode.SoftGate,
            type == FlagType.Release ? FlagStatus.RollingOut : FlagStatus.On,
            parent,
            NonEmptyString.From(PlainString.From("telegram")),
            safeDefault,
            PlainString.From("2027-06-01"),
            cleanupTicket,
            NonEmptyString.From(PlainString.From($"Telegram flag '{key}'.")));

    /// <summary>Telegram-owned definitions.</summary>
    public static IReadOnlyList<FeatureFlagDefinition> Definitions { get; } =
    [
        Def(OpsTelegramModule, FlagType.Ops, PlainBool.True),
        Def(OpsTelegramDelivery, FlagType.Ops, PlainBool.True, OpsTelegramModule),
        Def(OpsTelegramSignups, FlagType.Ops, PlainBool.True, OpsTelegramModule),
        Def(RelTelegramDigestBatching, FlagType.Release, PlainBool.False, OpsTelegramDelivery,
            NonEmptyString.From(PlainString.From("TG-201"))),
        Def(RelTelegramWebhookMode, FlagType.Release, PlainBool.False, OpsTelegramModule,
            NonEmptyString.From(PlainString.From("TG-202"))),
        Def(RelTelegramSavedQueries, FlagType.Release, PlainBool.False, OpsTelegramModule,
            NonEmptyString.From(PlainString.From("TG-203"))),
    ];

    /// <summary>Cross-surface catalog merged with the telegram-owned definitions.</summary>
    public static FlagCatalog Catalog { get; } =
        MostaqlKFlags.Catalog.Merge(FlagCatalog.Create(Definitions));
}

/// <summary>
/// Telegram read facade over telegram-owned flags; handlers and workers ask
/// business questions and never see flag keys (FacadeBoundaryGate G10).
/// </summary>
public interface ITelegramFeatureFacade
{
    /// <summary>Master switch for the whole Telegram bot surface.</summary>
    public PlainBool IsModuleEnabled { get; }

    /// <summary>Whether project-delivery pushes are enabled.</summary>
    public PlainBool IsDeliveryEnabled { get; }

    /// <summary>Whether new-signup onboarding flows are enabled.</summary>
    public PlainBool AreSignupsEnabled { get; }

    /// <summary>Whether digest batching is enabled (release flag).</summary>
    public PlainBool IsDigestBatchingEnabled { get; }

    /// <summary>Whether webhook transport mode is enabled (release flag).</summary>
    public PlainBool IsWebhookModeEnabled { get; }

    /// <summary>Whether saved-query subscriptions are enabled (release flag).</summary>
    public PlainBool AreSavedQueriesEnabled { get; }
}

/// <summary><see cref="ITelegramFeatureFacade"/> backed by <see cref="IFeatureFlagEvaluator"/>.</summary>
public sealed class TelegramFeatureFacade : ITelegramFeatureFacade
{
    private readonly IFeatureFlagEvaluator _evaluator;

    /// <summary>Initializes the facade over <paramref name="evaluator"/>.</summary>
    public TelegramFeatureFacade(IFeatureFlagEvaluator evaluator)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        _evaluator = evaluator;
    }

    /// <inheritdoc />
    public PlainBool IsModuleEnabled => _evaluator.IsEnabled(TelegramFlags.OpsTelegramModule);

    /// <inheritdoc />
    public PlainBool IsDeliveryEnabled => _evaluator.IsEnabled(TelegramFlags.OpsTelegramDelivery);

    /// <inheritdoc />
    public PlainBool AreSignupsEnabled => _evaluator.IsEnabled(TelegramFlags.OpsTelegramSignups);

    /// <inheritdoc />
    public PlainBool IsDigestBatchingEnabled => _evaluator.IsEnabled(TelegramFlags.RelTelegramDigestBatching);

    /// <inheritdoc />
    public PlainBool IsWebhookModeEnabled => _evaluator.IsEnabled(TelegramFlags.RelTelegramWebhookMode);

    /// <inheritdoc />
    public PlainBool AreSavedQueriesEnabled => _evaluator.IsEnabled(TelegramFlags.RelTelegramSavedQueries);
}

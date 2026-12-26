using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Two-step migration bridge (plan guardrail 3): maps the 10 retired
/// <c>lite</c>-tier keys onto their canonical <c>scale</c> keys. Step A (this
/// release) dual-reads — env vars and settings under the legacy name still
/// resolve when the canonical key is unset. Step B (one release later) deletes
/// this table; installed clients must be past the minimum supported version
/// before removal.
/// </summary>
public static class LegacyAliases
{
    private static readonly IReadOnlyDictionary<FeatureFlagKey, FeatureFlagKey> Map =
        new Dictionary<FeatureFlagKey, FeatureFlagKey>
        {
            [FeatureFlagKey.From(PlainString.From("core.personalization"))] =
                FeatureFlagKey.From(PlainString.From("ops.personalization.module.enabled")),
            [FeatureFlagKey.From(PlainString.From("core.bid_history"))] =
                FeatureFlagKey.From(PlainString.From("ops.analytics.bid_history.enabled")),
            [FeatureFlagKey.From(PlainString.From("core.parity_metrics"))] =
                FeatureFlagKey.From(PlainString.From("ops.diagnostics.parity_metrics.enabled")),
            [FeatureFlagKey.From(PlainString.From("mobile.background_polling"))] =
                FeatureFlagKey.From(PlainString.From("ops.mobile.background_polling.enabled")),
            [FeatureFlagKey.From(PlainString.From("platform.api_v1"))] =
                FeatureFlagKey.From(PlainString.From("ops.platform_api.v1.enabled")),
            [FeatureFlagKey.From(PlainString.From("telegram.bot_delivery"))] =
                FeatureFlagKey.From(PlainString.From("ops.telegram.delivery.enabled")),
            [FeatureFlagKey.From(PlainString.From("telegram.new_signups"))] =
                FeatureFlagKey.From(PlainString.From("ops.telegram.signups.enabled")),
            [FeatureFlagKey.From(PlainString.From("telegram.digest_batching"))] =
                FeatureFlagKey.From(PlainString.From("rel.telegram.delivery.digest_batching")),
            [FeatureFlagKey.From(PlainString.From("telegram.webhook_mode"))] =
                FeatureFlagKey.From(PlainString.From("rel.telegram.transport.webhook_mode")),
            [FeatureFlagKey.From(PlainString.From("telegram.saved_queries"))] =
                FeatureFlagKey.From(PlainString.From("rel.telegram.queries.saved_queries")),
        };

    /// <summary>Returns the canonical key for a legacy <paramref name="key"/>, or the key itself.</summary>
    public static FeatureFlagKey CanonicalFor(FeatureFlagKey key) =>
        Map.TryGetValue(key, out var canonical) ? canonical : key;

    /// <summary>Returns the legacy key aliasing <paramref name="canonical"/>, or <see langword="null"/>.</summary>
    public static FeatureFlagKey? LegacyKeyFor(FeatureFlagKey canonical)
    {
        foreach (var (legacy, target) in Map)
        {
            if (target == canonical)
            {
                return legacy;
            }
        }

        return null;
    }

    /// <summary>All (legacy → canonical) pairs for dual-read env/settings lookup.</summary>
    public static IEnumerable<KeyValuePair<FeatureFlagKey, FeatureFlagKey>> All => Map;
}

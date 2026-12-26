using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Point-in-time evaluated flag values plus freshness metadata — the payload of
/// <c>GET /api/v1/flags/evaluate</c>, the on-disk <c>flags.snapshot.json</c>
/// cache, and every <see cref="IFeatureFlagSource"/> result.
/// </summary>
/// <param name="Flags">Evaluated values keyed by canonical flag key.</param>
/// <param name="ETag">Strong validator for <c>If-None-Match</c>/<c>304</c> flows; <see langword="null"/> when unknown.</param>
/// <param name="FetchedAtUtc">UTC instant the snapshot was produced/fetched.</param>
/// <param name="TtlSeconds">Freshness window; <see langword="null"/> means "does not expire".</param>
public sealed record FlagSnapshot(
    IReadOnlyDictionary<FeatureFlagKey, PlainBool> Flags,
    PlainString? ETag,
    UtcTimestamp FetchedAtUtc,
    PositiveInt? TtlSeconds = null)
{
    /// <summary>An empty snapshot carrying no values (first-launch offline fallback).</summary>
    public static FlagSnapshot Empty(UtcTimestamp fetchedAtUtc) =>
        new(new Dictionary<FeatureFlagKey, PlainBool>(), null, fetchedAtUtc);
}

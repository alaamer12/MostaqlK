using System.Collections.ObjectModel;
using MostaqlK.Types.Brands;

namespace MostaqlK.Core.Access;

/// <summary>
/// Fluent registration for <see cref="AccessPipeline"/>. Validates at build
/// time — duplicate <see cref="IAccessSoul.Id"/> or
/// <see cref="IAccessSoul.Tier"/> is a wiring defect and throws; null souls
/// throw. Ordering is fixed by tier rank, then registration order.
/// </summary>
public sealed class AccessPipelineBuilder
{
    private readonly List<IAccessSoul> _souls = [];

    /// <summary>Registers a soul. Throws on null; duplicates are caught at <see cref="Build"/>.</summary>
    public AccessPipelineBuilder AddSoul(IAccessSoul soul)
    {
        _souls.Add(soul ?? throw new ArgumentNullException(nameof(soul)));
        return this;
    }

    /// <summary>
    /// Validates uniqueness and returns the immutable pipeline. Souls are
    /// sorted by <c>(Tier.Value, registration index)</c> so evaluation order is
    /// deterministic regardless of registration order.
    /// </summary>
    /// <exception cref="InvalidOperationException">Duplicate soul id or tier rank.</exception>
    public AccessPipeline Build()
    {
        var seenIds = new HashSet<AccessSoulId>();
        var seenTiers = new HashSet<AccessTierRank>();
        for (var i = 0; i < _souls.Count; i++)
        {
            var soul = _souls[i];
            if (!seenIds.Add(soul.Id))
            {
                throw new InvalidOperationException($"Duplicate access soul id '{soul.Id}'.");
            }

            if (!seenTiers.Add(soul.Tier))
            {
                throw new InvalidOperationException($"Duplicate access tier rank {soul.Tier} for soul '{soul.Id}'.");
            }
        }

        var ordered = _souls
            .Select((soul, index) => (soul, index))
            .OrderBy(pair => pair.soul.Tier.Primitive)
            .ThenBy(pair => pair.index)
            .Select(pair => pair.soul)
            .ToList();
        return new AccessPipeline(new ReadOnlyCollection<IAccessSoul>(ordered));
    }
}

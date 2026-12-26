using MostaqlK.Core.Configuration;
using MostaqlK.Core.Sources;

namespace MostaqlK.Core.ConfigBounds;

/// <summary>
/// Single composition point for <see cref="EffectiveConfigResolver"/>: every
/// host builds the same six-layer stack — System safety, per-source tolerance
/// (resolved live against <see cref="SourceRegistry"/>), Channel × Environment
/// overrides, Plan entitlement (snapshot-driven), plus the canonical surface
/// envelopes. Hosts may append extra contributors (e.g. future authority
/// layers) without touching the core stack.
/// </summary>
public static class ConfigBoundsComposition
{
    /// <summary>Builds the resolver for a host.</summary>
    /// <param name="registry">Source registry backing the Source layer.</param>
    /// <param name="extraContributors">Additional contributors appended after the canonical four.</param>
    public static EffectiveConfigResolver Create(
        SourceRegistry registry,
        IEnumerable<IConfigBoundsContributor>? extraContributors = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        var contributors = new List<IConfigBoundsContributor>
        {
            new SystemConfigBoundsContributor(),
            new SourceConfigBoundsContributor(id => registry.TryGet(id, out var d).Value ? d : null),
            new ChannelEnvironmentConfigBoundsContributor(),
            new PlanConfigBoundsContributor(),
        };
        if (extraContributors is not null)
        {
            contributors.AddRange(extraContributors);
        }

        return new EffectiveConfigResolver(contributors, SurfaceConfigEnvelopes.All);
    }
}

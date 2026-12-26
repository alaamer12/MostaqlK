using MostaqlK.Core.Environment;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Access;

/// <summary>
/// Immutable input to one access-pipeline evaluation. Carries everything a soul
/// may legitimately read — surface, channel, environment, source scope, actor
/// identity/roles, and the already-materialized entitlement/quota snapshots —
/// and nothing else. Souls must not reach for ambient state; anything missing
/// here is a soul that cannot be tested.
/// </summary>
/// <param name="Feature">The gated feature/capability under evaluation.</param>
/// <param name="Surface">Host surface the decision is rendered on.</param>
/// <param name="Channel">Release channel of the running build.</param>
/// <param name="Environment">Runtime environment mode (dev/test/staging/production).</param>
/// <param name="Source">Source scope when the feature is source-bound; null for global features.</param>
/// <param name="Subject">Account/install subject for entitlement + quota souls; null when anonymous.</param>
/// <param name="ActorRoles">Role claims for the security soul (empty for anonymous).</param>
/// <param name="Entitlement">Materialized plan snapshot for the Tier-50 soul; null = no commercial gate.</param>
/// <param name="Quota">Materialized quota counters for the Tier-60 soul; null = unmetered.</param>
public sealed record AccessContext(
    FeatureId Feature,
    FeatureSurface Surface,
    ReleaseChannel Channel,
    EnvironmentMode Environment,
    SourceId? Source,
    BucketSubjectKey? Subject,
    IReadOnlySet<PlainString> ActorRoles,
    EntitlementSnapshot? Entitlement,
    QuotaSnapshot? Quota)
{
    /// <summary>Creates a minimal context for flag-only evaluation (no subject, no commercial data).</summary>
    public static AccessContext ForFeature(
        FeatureId feature,
        FeatureSurface surface,
        ReleaseChannel channel,
        EnvironmentMode environment,
        SourceId? source = null) =>
        new(feature, surface, channel, environment, source, null, new HashSet<PlainString>(), null, null);
}

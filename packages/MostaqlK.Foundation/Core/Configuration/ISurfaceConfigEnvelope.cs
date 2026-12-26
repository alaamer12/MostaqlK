using MostaqlK.Core.Access;
using MostaqlK.Core.Environment;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Configuration;

/// <summary>
/// One host surface's declared configuration bounds plus the transport tiers
/// it may use (intersected with <c>ISourceDescriptor.TransportRequirement</c>
/// per the transport ADR). Envelope data only — no resolution logic.
/// Implementations live in Capabilities (one per app host).
/// </summary>
public interface ISurfaceConfigEnvelope
{
    /// <summary>Envelope identity (<c>desktop</c>, <c>mobile</c>, <c>admin</c>, <c>telegram</c>).</summary>
    public ConfigEnvelopeId Id { get; }

    /// <summary>Host surface this envelope applies to.</summary>
    public FeatureSurface Surface { get; }

    /// <summary>Per-setting bound rows for this surface.</summary>
    public IReadOnlyList<ConfigBoundConstraint> Bounds { get; }

    /// <summary>Transport tier names this surface permits.</summary>
    public IReadOnlySet<NonEmptyString> AllowedTransportTiers { get; }
}

/// <summary>Immutable default implementation of <see cref="ISurfaceConfigEnvelope"/>.</summary>
public sealed record SurfaceConfigEnvelope(
    ConfigEnvelopeId Id,
    FeatureSurface Surface,
    IReadOnlyList<ConfigBoundConstraint> Bounds,
    IReadOnlySet<NonEmptyString> AllowedTransportTiers) : ISurfaceConfigEnvelope;

/// <summary>
/// Everything a bound-layer contributor may read for one resolution. Pure
/// data — contributors never perform I/O; snapshots arrive already
/// materialized on the request.
/// </summary>
public sealed record ConfigResolutionRequest(
    SettingKey Key,
    PlainInt Requested,
    FeatureSurface Surface,
    ReleaseChannel Channel,
    EnvironmentMode Environment,
    SourceId? Source,
    EntitlementSnapshot? Entitlement,
    ConfigBoundDirection Direction);

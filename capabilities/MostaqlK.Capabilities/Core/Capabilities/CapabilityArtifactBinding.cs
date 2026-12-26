using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Capabilities;

/// <summary>
/// Kind of concrete coordinate an artifact binding points at. The binding is declarative
/// metadata only — consumers resolve the coordinate inside their own tier.
/// </summary>
public enum CapabilityArtifactKind
{
    /// <summary>Typed SQLite column via <see cref="CapabilityDeclaration.ColumnRef"/>.</summary>
    SchemaColumn,

    /// <summary>Field key inside a source <c>SchemaMap</c> row.</summary>
    SchemaField,

    /// <summary>Platform API v1 endpoint or DTO member.</summary>
    ApiContract,

    /// <summary>Admin dashboard widget or KPI tile.</summary>
    DashboardWidget,

    /// <summary>Filter or facet exposed in list/search surfaces.</summary>
    FilterFacet,

    /// <summary>Bot command or message template coordinate.</summary>
    BotSurface,
}

/// <summary>
/// One concrete artifact coordinate a capability declaration binds to (endpoint, widget,
/// filter facet, schema field). Zero-or-more per declaration; pure metadata, zero I/O.
/// </summary>
/// <param name="Kind">Artifact coordinate kind.</param>
/// <param name="Coordinate">Opaque coordinate inside the owning tier's vocabulary.</param>
public sealed record CapabilityArtifactBinding(
    CapabilityArtifactKind Kind,
    NonEmptyString Coordinate);

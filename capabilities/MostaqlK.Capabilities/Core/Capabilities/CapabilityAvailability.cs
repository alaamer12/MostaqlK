namespace MostaqlK.Core.Capabilities;

/// <summary>
/// Availability status of a capability on a specific monitored source.
/// </summary>
public enum CapabilityAvailability
{
    /// <summary>Available from anonymous public fetches.</summary>
    Public,

    /// <summary>Requires an authenticated user session on the source.</summary>
    AuthenticatedOnly,

    /// <summary>
    /// Source exposes a degraded subset of the capability (subset of fields, facets, or time
    /// range). Counts as supported for coverage algebra; consumers degrade per
    /// <see cref="CapabilityDegradationProfile"/>.
    /// </summary>
    Partial,

    /// <summary>Not exposed by this source.</summary>
    Unsupported,

    /// <summary>Supported uniquely or distinctly by this source beyond the shared baseline.</summary>
    Exclusive,
}

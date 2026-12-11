using System.Text.Json.Serialization;

namespace MostaqlK.Core.Parity;

/// <summary>
/// Empirical fidelity class of a single capability measurement on one platform, mirroring the
/// <c>fidelity</c> field of <c>docs/parity/parity-baseline.json</c> (schema v1).
/// </summary>
/// <remarks>
/// <see cref="Exact"/> means coverage meets the baseline exact threshold (default 95%);
/// <see cref="PartialProxy"/> means the signal is present but derived, lossy, or below the exact
/// threshold; <see cref="Unsupported"/> means the platform does not expose the signal and is
/// recorded with NULL semantics — never a zero count; <see cref="DriftBlocked"/> means the
/// measurement was suppressed because schema drift made it unreliable.
/// Free-form probe fidelities used by exclusive-capability entries (for example
/// <c>"Unverified"</c>) are intentionally NOT members of this enum; exclusive probes keep their
/// wire fidelity as text on <see cref="ExclusiveCapabilityProbe"/>.
/// </remarks>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CapabilityFidelity
{
    /// <summary>Coverage meets the exact threshold; the platform exposes the signal directly.</summary>
    Exact,

    /// <summary>Signal present but partial, derived, or lossy (proxy metric).</summary>
    PartialProxy,

    /// <summary>Platform does not expose the signal; recorded as NULL semantics, never zero.</summary>
    Unsupported,

    /// <summary>Measurement suppressed by schema drift; treated as a hard parity block.</summary>
    DriftBlocked,
}

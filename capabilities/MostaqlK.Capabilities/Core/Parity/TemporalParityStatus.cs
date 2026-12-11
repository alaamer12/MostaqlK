using System.Text.Json.Serialization;

namespace MostaqlK.Core.Parity;

/// <summary>
/// Temporal verdict of <see cref="ParityGateEvaluator.EvaluateTemporal"/> for one
/// (platform, capability) pair when a fresh empirical snapshot is compared against the
/// committed parity baseline.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TemporalParityStatus
{
    /// <summary>Coverage is unchanged within the warn band, or the sample is too small to judge.</summary>
    Stable,

    /// <summary>Coverage improved beyond the warn band, a capability newly appeared, or fidelity upgraded.</summary>
    Expansion,

    /// <summary>Coverage regressed beyond the warn band, a capability was lost, or drift blocked the signal.</summary>
    RegressionOrBlock,
}

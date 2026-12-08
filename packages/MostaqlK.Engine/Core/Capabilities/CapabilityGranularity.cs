namespace MostaqlK.Core.Capabilities;

/// <summary>
/// Structural level at which a <see cref="CapabilityDeclaration"/> operates.
/// </summary>
public enum CapabilityGranularity
{
    /// <summary>A top-level product or analytics capability (e.g. a whole page or domain slice).</summary>
    Feature,

    /// <summary>A sub-capability within a feature (e.g. bid prices or brief attachments).</summary>
    Micro,

    /// <summary>A concrete schema column exposed or omitted by a source.</summary>
    Column,
}

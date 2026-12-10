namespace MostaqlK.Core.Canonical;

/// <summary>
/// Pairs a normalized canonical value with its <see cref="FieldLineage"/> metadata.
/// </summary>
public sealed record NormalizedField<T>(T Value, FieldLineage Lineage);

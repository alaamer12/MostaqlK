namespace MostaqlK.Core.Canonical;

/// <summary>
/// Quality and schema-drift classification for a single normalized field.
/// </summary>
public enum FieldQualityStatus
{
    Valid,
    InferredDrift,
    Unrecoverable,
    Absent,
}

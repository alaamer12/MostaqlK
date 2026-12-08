namespace MostaqlK.Core.Canonical;

/// <summary>
/// Canonical normalized representation of a project duration in days or a recurring period.
/// </summary>
public sealed record CanonicalDuration(
    DurationShape Shape,
    int? MinDays,
    int? MaxDays,
    string? PeriodLabel,
    string? RawText);

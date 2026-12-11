using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Canonical;

/// <summary>
/// Canonical normalized representation of a project duration in days or a recurring period.
/// </summary>
/// <param name="Shape">Canonical structural shape of the duration.</param>
/// <param name="MinDays">Minimum duration in positive days, if applicable.</param>
/// <param name="MaxDays">Maximum duration in positive days, if applicable.</param>
/// <param name="PeriodLabel">Recurring period label, if applicable.</param>
/// <param name="RawText">Original non-blank source text, if present.</param>
public sealed record CanonicalDuration(
    DurationShape Shape,
    DurationDays? MinDays,
    DurationDays? MaxDays,
    NonEmptyString? PeriodLabel,
    NonEmptyString? RawText);

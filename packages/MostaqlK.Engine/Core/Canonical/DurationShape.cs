namespace MostaqlK.Core.Canonical;

/// <summary>
/// Canonical structural shape of a normalized project duration or delivery timeframe.
/// </summary>
public enum DurationShape
{
    ExactDays,
    RangeDays,
    RecurringPeriod,
    Unset,
}

namespace MostaqlK.Core.Canonical;

/// <summary>
/// Canonical billing cadence or unit associated with a monetary value.
/// </summary>
public enum BillingUnit
{
    Fixed,
    Hourly,
    Monthly,
    Recurring,
    Unknown,
}

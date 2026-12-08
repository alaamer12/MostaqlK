namespace MostaqlK.Core.Canonical;

/// <summary>
/// Canonical structural shape of a normalized monetary value.
/// </summary>
public enum MoneyShape
{
    Exact,
    Range,
    HourlyRange,
    Qualitative,
    Unset,
}

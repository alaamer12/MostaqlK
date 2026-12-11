using MostaqlK.Core.Canonical;
using MostaqlK.Core.Primitives;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Contracts;

/// <summary>
/// Single-origin canonical string mapping for field-lineage quality statuses,
/// budget shapes, and billing units across SQLite ingestion and DuckDB projections.
/// </summary>
public static class CanonicalLineageMapping
{
    public static LowercaseString Valid { get; } = LowercaseString.FromNormalized(PlainString.From("valid"));
    public static LowercaseString InferredDrift { get; } = LowercaseString.FromNormalized(PlainString.From("inferred_drift"));
    public static LowercaseString Unrecoverable { get; } = LowercaseString.FromNormalized(PlainString.From("unrecoverable"));
    public static LowercaseString Absent { get; } = LowercaseString.FromNormalized(PlainString.From("absent"));

    private static readonly LowercaseString ExactBudgetShape = LowercaseString.FromNormalized(PlainString.From("exact"));
    private static readonly LowercaseString RangeBudgetShape = LowercaseString.FromNormalized(PlainString.From("range"));
    private static readonly LowercaseString HourlyRangeBudgetShape = LowercaseString.FromNormalized(PlainString.From("hourly_range"));
    private static readonly LowercaseString QualitativeBudgetShape = LowercaseString.FromNormalized(PlainString.From("qualitative"));
    private static readonly LowercaseString UnsetBudgetShape = LowercaseString.FromNormalized(PlainString.From("unset"));

    private static readonly LowercaseString FixedBillingUnit = LowercaseString.FromNormalized(PlainString.From("fixed"));
    private static readonly LowercaseString HourlyBillingUnit = LowercaseString.FromNormalized(PlainString.From("hourly"));
    private static readonly LowercaseString MonthlyBillingUnit = LowercaseString.FromNormalized(PlainString.From("monthly"));
    private static readonly LowercaseString RecurringBillingUnit = LowercaseString.FromNormalized(PlainString.From("recurring"));
    private static readonly LowercaseString UnknownBillingUnit = LowercaseString.FromNormalized(PlainString.From("unknown"));

    /// <summary>
    /// Converts a <see cref="FieldQualityStatus"/> enum value to its canonical lowercase storage code.
    /// </summary>
    public static LowercaseString ToQualityStatusCode(FieldQualityStatus status) => status switch
    {
        FieldQualityStatus.Valid => Valid,
        FieldQualityStatus.InferredDrift => InferredDrift,
        FieldQualityStatus.Unrecoverable => Unrecoverable,
        FieldQualityStatus.Absent => Absent,
        _ => Unrecoverable,
    };

    /// <summary>
    /// Normalizes a persisted quality-status string to one of the canonical lowercase codes.
    /// </summary>
    public static LowercaseString NormalizeQualityStatusCode(PlainString raw)
    {
        string key = TextNormalization.CanonicalKey(raw).Value;
        return key switch
        {
            "valid" => Valid,
            "inferred_drift" or "inferreddrift" => InferredDrift,
            "unrecoverable" => Unrecoverable,
            "absent" => Absent,
            _ => Valid,
        };
    }

    /// <summary>
    /// Converts a <see cref="MoneyShape"/> enum value to its canonical lowercase storage code.
    /// </summary>
    public static LowercaseString ToBudgetShapeCode(MoneyShape shape) => shape switch
    {
        MoneyShape.Exact => ExactBudgetShape,
        MoneyShape.Range => RangeBudgetShape,
        MoneyShape.HourlyRange => HourlyRangeBudgetShape,
        MoneyShape.Qualitative => QualitativeBudgetShape,
        MoneyShape.Unset => UnsetBudgetShape,
        _ => UnsetBudgetShape,
    };

    /// <summary>
    /// Converts a <see cref="BillingUnit"/> enum value to its canonical lowercase storage code.
    /// </summary>
    public static LowercaseString ToBillingUnitCode(BillingUnit unit) => unit switch
    {
        BillingUnit.Fixed => FixedBillingUnit,
        BillingUnit.Hourly => HourlyBillingUnit,
        BillingUnit.Monthly => MonthlyBillingUnit,
        BillingUnit.Recurring => RecurringBillingUnit,
        BillingUnit.Unknown => UnknownBillingUnit,
        _ => UnknownBillingUnit,
    };
}

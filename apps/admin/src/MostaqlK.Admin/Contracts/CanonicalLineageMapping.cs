using MostaqlK.Core.Canonical;
using MostaqlK.Core.Primitives;

namespace MostaqlK.Admin.Contracts;

/// <summary>
/// Single-origin canonical string mapping for field-lineage quality statuses,
/// budget shapes, and billing units across SQLite ingestion and DuckDB projections.
/// </summary>
public static class CanonicalLineageMapping
{
    public const string Valid = "valid";
    public const string InferredDrift = "inferred_drift";
    public const string Unrecoverable = "unrecoverable";
    public const string Absent = "absent";

    /// <summary>
    /// Converts a <see cref="FieldQualityStatus"/> enum value to its canonical lowercase storage code.
    /// </summary>
    public static string ToQualityStatusCode(FieldQualityStatus status) => status switch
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
    public static string NormalizeQualityStatusCode(string? raw)
    {
        string key = TextNormalization.CanonicalKey(raw);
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
    public static string ToBudgetShapeCode(MoneyShape shape) => shape switch
    {
        MoneyShape.Exact => "exact",
        MoneyShape.Range => "range",
        MoneyShape.HourlyRange => "hourly_range",
        MoneyShape.Qualitative => "qualitative",
        MoneyShape.Unset => "unset",
        _ => "unset",
    };

    /// <summary>
    /// Converts a <see cref="BillingUnit"/> enum value to its canonical lowercase storage code.
    /// </summary>
    public static string ToBillingUnitCode(BillingUnit unit) => unit switch
    {
        BillingUnit.Fixed => "fixed",
        BillingUnit.Hourly => "hourly",
        BillingUnit.Monthly => "monthly",
        BillingUnit.Recurring => "recurring",
        BillingUnit.Unknown => "unknown",
        _ => "unknown",
    };
}

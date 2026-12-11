using System.Globalization;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Formatting;

/// <summary>
/// Authoritative single ground for formatting pipeline worker states, elapsed times, and telemetry metrics.
/// </summary>
public static class PipelineTelemetryFormatter
{
    /// <summary>
    /// Formats a worker state string name into its canonical Arabic presentation text:
    /// "Processing" -> "يعالج"
    /// "Completed" -> "مكتمل"
    /// "Error" -> "خطأ"
    /// "Idle" / other -> "خامل"
    /// </summary>
    public static NonEmptyString FormatWorkerState(PlainString? state)
    {
        string formatted = state?.Value.Trim() switch
        {
            "Processing" or "processing" or "يعالج" => "يعالج",
            "Completed" or "completed" or "مكتمل" => "مكتمل",
            "Error" or "error" or "خطأ" => "خطأ",
            _ => "خامل",
        };
        return NonEmptyString.From(PlainString.From(formatted));
    }

    /// <summary>
    /// Formats a worker state enum value into its canonical Arabic presentation text.
    /// </summary>
    public static NonEmptyString FormatWorkerState<TEnum>(TEnum state) where TEnum : struct, Enum =>
        FormatWorkerState(PlainString.From(state.ToString()));

    /// <summary>
    /// Formats elapsed seconds to 1 decimal place (e.g. "12.4") or whole integer if >= 100 (e.g. "105").
    /// </summary>
    public static NonEmptyString FormatSeconds(NonNegativeDouble seconds)
    {
        double value = seconds.Value;
        return NonEmptyString.From(PlainString.From(value.ToString(value >= 100 ? "0" : "0.0", CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Formats elapsed seconds with Arabic seconds suffix (e.g. "12.4 ث").
    /// </summary>
    public static NonEmptyString FormatSecondsSuffix(NonNegativeDouble seconds) =>
        NonEmptyString.From(PlainString.From($"{FormatSeconds(seconds)} ث"));
}

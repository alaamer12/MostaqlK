using System.Globalization;
using System.Text.RegularExpressions;
using MostaqlK.Core.Utilities;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Formatting;

/// <summary>
/// Authoritative single ground for Arabic relative-time and duration formatting and parsing.
/// Used by project cards, scrapers, and detail views ("منذ 3 دقائق", "7 أيام").
/// </summary>
public static class ArabicRelativeTime
{
    private static readonly Regex DigitRegex = new(@"\d+", RegexOptions.Compiled, TimeSpan.FromSeconds(1));

    /// <summary>Formats "time since <paramref name="timestamp"/>" the way projects.html words it.</summary>
    public static NonEmptyString Since(UtcTimestamp timestamp, UtcTimestamp? now = null)
    {
        (_, NonEmptyString text) = GetRelative(timestamp, now);
        return text;
    }

    /// <summary>Calculates both the numeric component and the full Arabic string for a relative time.</summary>
    public static (NonNegativeInt Number, NonEmptyString Text) GetRelative(UtcTimestamp timestamp, UtcTimestamp? now = null)
    {
        DateTimeOffset current = now?.Primitive.Value ?? DateTimeOffset.UtcNow;
        TimeSpan elapsed = current - timestamp.Primitive.Value;
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }

        if (elapsed.TotalMinutes < 1)
        {
            return (NonNegativeInt.Zero, NonEmptyString.From(PlainString.From("منذ لحظات")));
        }

        if (elapsed.TotalHours < 1)
        {
            int count = (int)elapsed.TotalMinutes;
            return (
                NonNegativeInt.From(PlainInt.From(count)),
                NonEmptyString.From(PlainString.From($"منذ {Count(count, "دقيقة", "دقيقتان", "دقائق", "دقيقة")}")));
        }

        if (elapsed.TotalDays < 1)
        {
            int count = (int)elapsed.TotalHours;
            return (
                NonNegativeInt.From(PlainInt.From(count)),
                NonEmptyString.From(PlainString.From($"منذ {Count(count, "ساعة", "ساعتان", "ساعات", "ساعة")}")));
        }

        int days = (int)elapsed.TotalDays;
        return (
            NonNegativeInt.From(PlainInt.From(days)),
            NonEmptyString.From(PlainString.From($"منذ {Count(days, "يوم واحد", "يومان", "أيام", "يوم")}")));
    }

    /// <summary>Formats a day count ("20 يوم", "7 أيام") the way the stats row words it.</summary>
    public static NonEmptyString Days(DurationDays days) =>
        NonEmptyString.From(PlainString.From(Count(days.Primitive.Value, "يوم واحد", "يومان", "أيام", "يوم")));

    /// <summary>
    /// Parses the integer number from an Arabic relative time string (e.g. "منذ 7 دقائق" -> 7,
    /// "منذ ساعتين" -> 2, "منذ يوم" -> 1, "منذ لحظات" -> 0).
    /// Handles Arabic-Indic numerals, dual forms ("دقيقتين", "ساعتين", "يومين"), and singular words.
    /// </summary>
    public static NonNegativeInt ParseRelativeNumber(PlainString? text)
    {
        if (text is not { } rawText || rawText.IsNullOrWhiteSpace)
        {
            return NonNegativeInt.Zero;
        }

        string cleaned = StringNormalization.CleanHtml(rawText).Value;
        string ascii = StringNormalization.ToAsciiDigits(PlainString.From(cleaned)).Value;

        // 1. Check for explicit numbers first (e.g. "منذ 7 دقائق", "منذ ١٥ يوما")
        Match match = DigitRegex.Match(ascii);
        if (match.Success && int.TryParse(match.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedNumber))
        {
            return NonNegativeInt.From(PlainInt.From(Math.Max(0, parsedNumber)));
        }

        string norm = StringNormalization.NormalizeLabel(PlainString.From(cleaned)).Value;

        // 2. Check for "لحظات" (moments ago -> 0)
        if (norm.Contains("لحظات"))
        {
            return NonNegativeInt.Zero;
        }

        // 3. Check for dual forms ("دقيقتان", "دقيقتين", "ساعتان", "ساعتين", "يومان", "يومين", "شهران", "شهرين", "سنتان", "سنتين", "اسبوعان", "اسبوعين")
        if (norm.Contains("دقيقتان") || norm.Contains("دقيقتين") ||
            norm.Contains("ساعتان") || norm.Contains("ساعتين") ||
            norm.Contains("يومان") || norm.Contains("يومين") ||
            norm.Contains("شهران") || norm.Contains("شهرين") ||
            norm.Contains("سنتان") || norm.Contains("سنتين") ||
            norm.Contains("اسبوعان") || norm.Contains("اسبوعين"))
        {
            return NonNegativeInt.From(PlainInt.From(2));
        }

        // 4. Check for singular forms (1), excluding the plural spellings below.
        bool isSingularForm =
            norm.Contains("دقيقه") || norm.Contains("دقيقة") ||
            norm.Contains("ساعه") || norm.Contains("ساعة") ||
            norm.Contains("يوم") ||
            norm.Contains("شهر") ||
            norm.Contains("سنه") || norm.Contains("سنة") || norm.Contains("عام") ||
            norm.Contains("اسبوع") || norm.Contains("أسبوع");
        bool isPluralForm =
            norm.Contains("دقائق") || norm.Contains("ساعات") ||
            norm.Contains("ايام") || norm.Contains("أيام") ||
            norm.Contains("اشهر") || norm.Contains("أشهر") || norm.Contains("شهور") ||
            norm.Contains("سنوات") || norm.Contains("اعوام") || norm.Contains("أعوام") ||
            norm.Contains("اسابيع") || norm.Contains("أسابيع");
        if (isSingularForm && !isPluralForm)
        {
            return NonNegativeInt.From(PlainInt.From(1));
        }

        return NonNegativeInt.Zero;
    }

    private static string Count(int value, string one, string two, string few, string many)
    {
        var number = value.ToString(CultureInfo.InvariantCulture);
        return value switch
        {
            1 => one,
            2 => two,
            >= 3 and <= 10 => $"{number} {few}",
            _ => $"{number} {many}",
        };
    }
}

using System.Globalization;
using MostaqlK.Core.Conventions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Primitives;

/// <summary>
/// Single-origin UTC timestamp formatting and culture-invariant ISO-8601 parsing.
/// </summary>
public static class CanonicalTimestamp
{
    /// <summary>
    /// Formats <paramref name="utc"/> in round-trip ISO-8601 (<c>"O"</c>) normalized to UTC
    /// using <see cref="CultureInfo.InvariantCulture"/>.
    /// </summary>
    // boundary: wire edge — returns the ISO-8601 text bound verbatim into SQLite/HTTP parameters.
    public static string FormatUtc(UtcInstant utc) =>
        utc.Value.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>
    /// Formats a <see cref="DateTime"/> in round-trip ISO-8601 (<c>"O"</c>) normalized to UTC
    /// using <see cref="CultureInfo.InvariantCulture"/>. Unspecified values are treated as UTC.
    /// </summary>
    // boundary: wire edge — CLR <see cref="DateTime"/>.<see cref="DateTime.Kind"/> semantics have no typed equivalent.
    public static string FormatUtc(DateTime utc)
    {
        DateTime normalized = utc.Kind switch
        {
            DateTimeKind.Local => utc.ToUniversalTime(),
            DateTimeKind.Unspecified => DateTime.SpecifyKind(utc, DateTimeKind.Utc),
            _ => utc,
        };
        return normalized.ToString("O", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Formats a nullable UTC instant, returning <see langword="null"/> when unset.
    /// </summary>
    // boundary: wire edge — nullable ISO-8601 text; null means "no timestamp stored".
    public static string? FormatUtcOrNull(UtcInstant? utc) =>
        utc.HasValue ? FormatUtc(utc.Value) : null;

    /// <summary>
    /// Captures the current UTC instant from <paramref name="clock"/> (or <see cref="TimeProvider.System"/>)
    /// in canonical ISO-8601 UTC format.
    /// </summary>
    // boundary: wire edge — returns ISO-8601 text bound verbatim into SQLite parameters.
    public static string NowUtcIso(TimeProvider? clock = null) =>
        FormatUtc(UtcInstant.Now(clock));

    /// <summary>
    /// Attempts to parse <paramref name="raw"/> as a UTC <see cref="DateTimeOffset"/> using
    /// <see cref="CultureInfo.InvariantCulture"/>. Offset-less timestamps are assumed UTC;
    /// offset timestamps are adjusted to UTC. Blank or malformed inputs return <see langword="false"/>.
    /// </summary>
    public static bool TryParseUtc(string? raw, out DateTimeOffset utc)
    {
        if (Presence.IsBlank(PlainString.From(raw)).Value)
        {
            utc = default;
            return false;
        }

        return DateTimeOffset.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
            out utc);
    }

    /// <summary>
    /// Attempts to parse <paramref name="raw"/> using ISO-8601 round-trip kind preservation
    /// (<see cref="DateTimeStyles.RoundtripKind"/>) and <see cref="CultureInfo.InvariantCulture"/>.
    /// </summary>
    public static bool TryParseRoundtripDateTime(string? raw, out DateTime parsed)
    {
        if (Presence.IsBlank(PlainString.From(raw)).Value)
        {
            parsed = default;
            return false;
        }

        return DateTime.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out parsed);
    }

    /// <summary>
    /// Attempts to parse <paramref name="raw"/> strictly as a <see cref="DateTimeOffset"/> with
    /// <see cref="DateTimeStyles.None"/> and <see cref="CultureInfo.InvariantCulture"/> (for example,
    /// log-line timestamps that must carry explicit offset formatting without implicit assumptions).
    /// </summary>
    public static bool TryParseExactOffset(string? raw, out DateTimeOffset parsed)
    {
        if (Presence.IsBlank(PlainString.From(raw)).Value)
        {
            parsed = default;
            return false;
        }

        return DateTimeOffset.TryParse(
            raw,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out parsed);
    }

    /// <summary>
    /// Parses <paramref name="raw"/> via <see cref="TryParseUtc"/> and returns <paramref name="fallback"/>
    /// when the input is blank or malformed. Never throws on bad data.
    /// </summary>
    public static UtcInstant ParseUtcOrDefault(PlainString? raw, UtcInstant fallback) =>
        TryParseUtc((raw ?? PlainString.Empty).Value, out DateTimeOffset parsed)
            ? UtcInstant.From(parsed)
            : fallback;
}

using System.Globalization;
using System.Text.Json.Serialization;

namespace MostaqlK.Types.Primitives;

/// <summary>
/// Tier 1 validated timestamp primitive normalized to UTC (<see cref="TimeSpan.Zero"/> offset).
/// </summary>
[JsonConverter(typeof(UtcInstantJsonConverter))]
public readonly record struct UtcInstant
{
    /// <summary>Canonical UTC timestamp.</summary>
    public DateTimeOffset Value { get; }

    private UtcInstant(DateTimeOffset utc) => Value = utc.ToUniversalTime();

    /// <summary>Creates a <see cref="UtcInstant"/> by normalizing <paramref name="timestamp"/> to UTC.</summary>
    public static UtcInstant From(DateTimeOffset timestamp) => new(timestamp);

    /// <summary>Captures current UTC time from <paramref name="clock"/> (defaults to <see cref="TimeProvider.System"/>).</summary>
    public static UtcInstant Now(TimeProvider? clock = null) =>
        new((clock ?? TimeProvider.System).GetUtcNow());

    /// <summary>Attempts to parse a round-trip/ISO-8601 string into a UTC <see cref="UtcInstant"/>.</summary>
    public static bool TryParse(PlainString raw, out UtcInstant result)
    {
        if (string.IsNullOrWhiteSpace(raw.Value))
        {
            result = default;
            return false;
        }

        if (!DateTimeOffset.TryParse(
                raw.Value.Trim(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset parsed))
        {
            result = default;
            return false;
        }

        result = new UtcInstant(parsed);
        return true;
    }

    /// <summary>Formats as canonical ISO-8601 UTC string.</summary>
    public string ToIsoString() => Value.ToString("O", CultureInfo.InvariantCulture);

    /// <inheritdoc />
    public override string ToString() => ToIsoString();
}

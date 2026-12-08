using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;

namespace MostaqlK.Core.Types.Brands;

/// <summary>
/// Branded strict 3-letter uppercase ASCII ISO-4217 currency code (<c>^[A-Z]{3}$</c>).
/// </summary>
[JsonConverter(typeof(CurrencyIsoJsonConverter))]
public readonly partial record struct CurrencyIso
{
    [GeneratedRegex(@"^[A-Z]{3}$", RegexOptions.CultureInvariant)]
    private static partial Regex IsoPattern();

    /// <summary>The canonical 3-letter uppercase ISO-4217 code.</summary>
    public string Value { get; }

    private CurrencyIso(string value) => Value = value;

    /// <summary>United States Dollar (<c>"USD"</c>).</summary>
    public static CurrencyIso Usd { get; } = new("USD");

    /// <summary>Saudi Riyal (<c>"SAR"</c>).</summary>
    public static CurrencyIso Sar { get; } = new("SAR");

    /// <summary>Egyptian Pound (<c>"EGP"</c>).</summary>
    public static CurrencyIso Egp { get; } = new("EGP");

    /// <summary>Euro (<c>"EUR"</c>).</summary>
    public static CurrencyIso Eur { get; } = new("EUR");

    /// <summary>
    /// Creates a validated <see cref="CurrencyIso"/> from <paramref name="value"/>.
    /// Trims and uppercases invariantly; throws <see cref="ArgumentException"/> if not 3 ASCII letters.
    /// </summary>
    public static CurrencyIso From(string value)
    {
        if (Presence.IsBlank(value))
        {
            throw new ArgumentException("Currency ISO code must be non-blank.", nameof(value));
        }

        string normalized = TextNormalization.CanonicalKey(value).ToUpperInvariant();
        if (!IsoPattern().IsMatch(normalized))
        {
            throw new ArgumentException($"Invalid ISO-4217 currency code '{value}'.", nameof(value));
        }

        return new CurrencyIso(normalized);
    }

    /// <summary>
    /// Attempts to parse and normalize <paramref name="value"/> into a <see cref="CurrencyIso"/>.
    /// Returns <see langword="false"/> when blank or not 3 ASCII letters.
    /// </summary>
    public static bool TryFrom(string? value, out CurrencyIso currency)
    {
        if (Presence.IsBlank(value))
        {
            currency = default;
            return false;
        }

        string normalized = TextNormalization.CanonicalKey(value).ToUpperInvariant();
        if (!IsoPattern().IsMatch(normalized))
        {
            currency = default;
            return false;
        }

        currency = new CurrencyIso(normalized);
        return true;
    }

    /// <summary>Returns the ISO-4217 code or <see cref="string.Empty"/> for <c>default</c>.</summary>
    public override string ToString() => Value ?? string.Empty;
}

/// <summary>
/// <see cref="JsonConverter{T}"/> serializing <see cref="CurrencyIso"/> as a flat JSON string.
/// </summary>
public sealed class CurrencyIsoJsonConverter : CanonicalBrandJsonConverter<CurrencyIso>
{
    /// <inheritdoc />
    protected override CurrencyIso ParseFromJson(string raw) => CurrencyIso.From(raw);

    /// <inheritdoc />
    protected override string ToWireString(CurrencyIso value) => value.ToString();
}

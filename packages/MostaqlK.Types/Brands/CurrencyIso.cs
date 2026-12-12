using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 branded strict 3-letter uppercase ISO-4217 currency code (<c>^[A-Z]{3}$</c>),
/// built on Tier 1 <see cref="UppercaseString"/>.
/// </summary>
[JsonConverter(typeof(CurrencyIsoJsonConverter))]
public readonly partial record struct CurrencyIso
{
    [GeneratedRegex(@"^[A-Z]{3}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex IsoPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("ISO-4217 currency code"));
    private readonly UppercaseString _primitive;

    private CurrencyIso(UppercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="UppercaseString"/> primitive.</summary>
    public UppercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    private static CurrencyIso Known(PlainString literal) =>
        new(UppercaseString.FromNormalized(literal));

    /// <summary>United States Dollar (<c>"USD"</c>).</summary>
    public static CurrencyIso Usd { get; } = Known(PlainString.From("USD"));

    /// <summary>Saudi Riyal (<c>"SAR"</c>).</summary>
    public static CurrencyIso Sar { get; } = Known(PlainString.From("SAR"));

    /// <summary>Egyptian Pound (<c>"EGP"</c>).</summary>
    public static CurrencyIso Egp { get; } = Known(PlainString.From("EGP"));

    /// <summary>Euro (<c>"EUR"</c>).</summary>
    public static CurrencyIso Eur { get; } = Known(PlainString.From("EUR"));

    /// <summary>Creates a validated <see cref="CurrencyIso"/> from <paramref name="input"/>.</summary>
    public static CurrencyIso From(PlainString input) =>
        new(BrandCreationHelper.ParseUppercasePattern(input, IsoPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="CurrencyIso"/>.</summary>
    public static bool TryFrom(PlainString input, out CurrencyIso currency)
    {
        if (!BrandCreationHelper.TryParseUppercasePattern(input, IsoPattern(), out UppercaseString parsed))
        {
            currency = default;
            return false;
        }

        currency = new CurrencyIso(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="CurrencyIso"/> as a flat JSON string.</summary>
public sealed class CurrencyIsoJsonConverter : CanonicalBrandJsonConverter<CurrencyIso>
{
    /// <inheritdoc />
    protected override CurrencyIso ParseFromJson(PlainString raw) => CurrencyIso.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(CurrencyIso value) => value.AsPlain();
}

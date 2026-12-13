using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 branded canonical budget band key (<c>"lt_100"</c>, <c>"100_499"</c>, <c>"500_999"</c>,
/// <c>"gte_1000"</c>), built on Tier 1 <see cref="LowercaseString"/>.
/// </summary>
[JsonConverter(typeof(BudgetBandKeyJsonConverter))]
public readonly partial record struct BudgetBandKey
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("budget band key"));
    private readonly LowercaseString _primitive;

    private BudgetBandKey(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    private static BudgetBandKey Known(PlainString literal) =>
        new(LowercaseString.FromNormalized(literal));

    /// <summary>Band key for midpoint strictly below 100 (<c>"lt_100"</c>).</summary>
    public static BudgetBandKey Lt100 { get; } = Known(PlainString.From("lt_100"));

    /// <summary>Band key for midpoint in <c>[100, 500)</c> (<c>"100_499"</c>).</summary>
    public static BudgetBandKey Band100To499 { get; } = Known(PlainString.From("100_499"));

    /// <summary>Band key for midpoint in <c>[500, 1000)</c> (<c>"500_999"</c>).</summary>
    public static BudgetBandKey Band500To999 { get; } = Known(PlainString.From("500_999"));

    /// <summary>Band key for midpoint <c>&gt;= 1000</c> (<c>"gte_1000"</c>).</summary>
    public static BudgetBandKey Gte1000 { get; } = Known(PlainString.From("gte_1000"));

    /// <summary>All 4 canonical budget bands in ascending order.</summary>
    public static IReadOnlyList<BudgetBandKey> All { get; } =
    [
        Lt100,
        Band100To499,
        Band500To999,
        Gte1000,
    ];

    /// <summary>Creates a validated <see cref="BudgetBandKey"/> from <paramref name="input"/>.</summary>
    public static BudgetBandKey From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="BudgetBandKey"/>.</summary>
    public static bool TryFrom(PlainString input, out BudgetBandKey key)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            key = default;
            return false;
        }

        key = new BudgetBandKey(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="BudgetBandKey"/> as a flat JSON string.</summary>
public sealed class BudgetBandKeyJsonConverter : CanonicalBrandJsonConverter<BudgetBandKey>
{
    /// <inheritdoc />
    protected override BudgetBandKey ParseFromJson(PlainString raw) => BudgetBandKey.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(BudgetBandKey value) => value.AsPlain();
}

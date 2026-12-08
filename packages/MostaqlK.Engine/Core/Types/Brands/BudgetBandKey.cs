using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Core.Conventions;
using MostaqlK.Core.Primitives;

namespace MostaqlK.Core.Types.Brands;

/// <summary>
/// Branded canonical key for a project budget band (<c>"lt_100"</c>, <c>"100_499"</c>,
/// <c>"500_999"</c>, <c>"gte_1000"</c>).
/// </summary>
[JsonConverter(typeof(BudgetBandKeyJsonConverter))]
public readonly partial record struct BudgetBandKey
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    /// <summary>The normalized canonical budget band key.</summary>
    public string Value { get; }

    private BudgetBandKey(string value) => Value = value;

    /// <summary>Band key for midpoint strictly below 100 (<c>"lt_100"</c>).</summary>
    public static BudgetBandKey Lt100 { get; } = new("lt_100");

    /// <summary>Band key for midpoint in <c>[100, 500)</c> (<c>"100_499"</c>).</summary>
    public static BudgetBandKey Band100To499 { get; } = new("100_499");

    /// <summary>Band key for midpoint in <c>[500, 1000)</c> (<c>"500_999"</c>).</summary>
    public static BudgetBandKey Band500To999 { get; } = new("500_999");

    /// <summary>Band key for midpoint <c>&gt;= 1000</c> (<c>"gte_1000"</c>).</summary>
    public static BudgetBandKey Gte1000 { get; } = new("gte_1000");

    /// <summary>All 4 canonical budget bands in ascending order.</summary>
    public static IReadOnlyList<BudgetBandKey> All { get; } =
    [
        Lt100,
        Band100To499,
        Band500To999,
        Gte1000,
    ];

    /// <summary>
    /// Creates a validated <see cref="BudgetBandKey"/> from <paramref name="value"/>.
    /// Throws <see cref="ArgumentException"/> if blank or invalid.
    /// </summary>
    public static BudgetBandKey From(string value)
    {
        if (Presence.IsBlank(value))
        {
            throw new ArgumentException("Budget band key must be non-blank.", nameof(value));
        }

        string normalized = TextNormalization.CanonicalKey(value);
        if (!KeyPattern().IsMatch(normalized))
        {
            throw new ArgumentException($"Invalid canonical budget band key '{value}'.", nameof(value));
        }

        return new BudgetBandKey(normalized);
    }

    /// <summary>
    /// Attempts to parse and normalize <paramref name="value"/> into a <see cref="BudgetBandKey"/>.
    /// Returns <see langword="false"/> when blank or malformed.
    /// </summary>
    public static bool TryFrom(string? value, out BudgetBandKey key)
    {
        if (Presence.IsBlank(value))
        {
            key = default;
            return false;
        }

        string normalized = TextNormalization.CanonicalKey(value);
        if (!KeyPattern().IsMatch(normalized))
        {
            key = default;
            return false;
        }

        key = new BudgetBandKey(normalized);
        return true;
    }

    /// <summary>Returns the canonical budget band key or <see cref="string.Empty"/> for <c>default</c>.</summary>
    public override string ToString() => Value ?? string.Empty;
}

/// <summary>
/// <see cref="JsonConverter{T}"/> serializing <see cref="BudgetBandKey"/> as a flat JSON string.
/// </summary>
public sealed class BudgetBandKeyJsonConverter : CanonicalBrandJsonConverter<BudgetBandKey>
{
    /// <inheritdoc />
    protected override BudgetBandKey ParseFromJson(string raw) => BudgetBandKey.From(raw);

    /// <inheritdoc />
    protected override string ToWireString(BudgetBandKey value) => value.ToString();
}

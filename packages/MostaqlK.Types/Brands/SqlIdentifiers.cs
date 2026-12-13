using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 branded SQLite/DuckDB table identifier (<c>^[a-z_][a-z0-9_]*$</c>),
/// built on Tier 1 <see cref="LowercaseString"/>.
/// </summary>
[JsonConverter(typeof(TableNameJsonConverter))]
public readonly partial record struct TableName
{
    [GeneratedRegex(@"^[a-z_][a-z0-9_]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex IdentifierPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("table identifier"));
    private readonly LowercaseString _primitive;

    private TableName(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="TableName"/> from <paramref name="input"/>.</summary>
    public static TableName From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, IdentifierPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="TableName"/>.</summary>
    public static bool TryFrom(PlainString input, out TableName table)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, IdentifierPattern(), out LowercaseString parsed))
        {
            table = default;
            return false;
        }

        table = new TableName(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>
/// Tier 2 branded SQLite/DuckDB column identifier (<c>^[a-z_][a-z0-9_]*$</c>),
/// built on Tier 1 <see cref="LowercaseString"/>.
/// </summary>
[JsonConverter(typeof(ColumnNameJsonConverter))]
public readonly partial record struct ColumnName
{
    [GeneratedRegex(@"^[a-z_][a-z0-9_]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex IdentifierPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("column identifier"));
    private readonly LowercaseString _primitive;

    private ColumnName(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="ColumnName"/> from <paramref name="input"/>.</summary>
    public static ColumnName From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, IdentifierPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="ColumnName"/>.</summary>
    public static bool TryFrom(PlainString input, out ColumnName column)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, IdentifierPattern(), out LowercaseString parsed))
        {
            column = default;
            return false;
        }

        column = new ColumnName(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="TableName"/> as a flat JSON string.</summary>
public sealed class TableNameJsonConverter : CanonicalBrandJsonConverter<TableName>
{
    /// <inheritdoc />
    protected override TableName ParseFromJson(PlainString raw) => TableName.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(TableName value) => value.AsPlain();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="ColumnName"/> as a flat JSON string.</summary>
public sealed class ColumnNameJsonConverter : CanonicalBrandJsonConverter<ColumnName>
{
    /// <inheritdoc />
    protected override ColumnName ParseFromJson(PlainString raw) => ColumnName.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(ColumnName value) => value.AsPlain();
}

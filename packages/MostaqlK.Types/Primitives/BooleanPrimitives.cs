using System.Text.Json.Serialization;

namespace MostaqlK.Types.Primitives;

/// <summary>
/// Tier 1 wrapper around a CLR <see langword="bool"/> value.
/// </summary>
[JsonConverter(typeof(PlainBoolJsonConverter))]
public readonly record struct PlainBool(bool Value)
{
    /// <summary>True instance.</summary>
    public static PlainBool True { get; } = new(true);

    /// <summary>False instance.</summary>
    public static PlainBool False { get; } = new(false);

    /// <summary>Wraps a raw boolean at a system boundary.</summary>
    public static PlainBool From(bool value) => new(value);

    /// <summary>Logical negation returning <see cref="PlainBool"/>.</summary>
    public static PlainBool operator !(PlainBool value) => From(!value.Value);

    /// <inheritdoc />
    public override string ToString() => Value ? "true" : "false";
}

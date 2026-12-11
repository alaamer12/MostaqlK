using System.Text.Json;
using System.Text.Json.Serialization;

namespace MostaqlK.Types.Primitives;

/// <summary>
/// Shared <see cref="JsonConverter{T}"/> base class that serializes canonical string-backed
/// brand value types as flat JSON strings and validates them upon deserialization.
/// </summary>
/// <typeparam name="T">The branded <see langword="struct"/> type.</typeparam>
public abstract class CanonicalBrandJsonConverter<T> : JsonConverter<T>
    where T : struct
{
    /// <summary>Parses a validated brand instance from its JSON wire <see cref="PlainString"/>.</summary>
    protected abstract T ParseFromJson(PlainString raw);

    /// <summary>Returns the canonical JSON wire <see cref="PlainString"/> for <paramref name="value"/>.</summary>
    protected abstract PlainString ToWire(T value);

    /// <inheritdoc />
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            throw new JsonException($"Expected non-null string token for {typeof(T).Name}.");
        }

        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException($"Expected string token for {typeof(T).Name}, got {reader.TokenType}.");
        }

        string raw = reader.GetString()
            ?? throw new JsonException($"Expected non-null string token for {typeof(T).Name}.");

        try
        {
            return ParseFromJson(PlainString.From(raw));
        }
        catch (ArgumentException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(ToWire(value).Value);

    /// <inheritdoc />
    public override T ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        string raw = reader.GetString()
            ?? throw new JsonException($"Expected non-null property name for {typeof(T).Name}.");

        try
        {
            return ParseFromJson(PlainString.From(raw));
        }
        catch (ArgumentException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    /// <inheritdoc />
    public override void WriteAsPropertyName(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WritePropertyName(ToWire(value).Value);
}

internal sealed class PlainStringJsonConverter : CanonicalBrandJsonConverter<PlainString>
{
    protected override PlainString ParseFromJson(PlainString raw) => raw;
    protected override PlainString ToWire(PlainString value) => value;
}

internal sealed class NonEmptyStringJsonConverter : CanonicalBrandJsonConverter<NonEmptyString>
{
    protected override NonEmptyString ParseFromJson(PlainString raw) => NonEmptyString.From(raw);
    protected override PlainString ToWire(NonEmptyString value) => value;
}

internal sealed class LowercaseStringJsonConverter : CanonicalBrandJsonConverter<LowercaseString>
{
    protected override LowercaseString ParseFromJson(PlainString raw) => LowercaseString.FromNormalized(raw);
    protected override PlainString ToWire(LowercaseString value) => value;
}

internal sealed class UppercaseStringJsonConverter : CanonicalBrandJsonConverter<UppercaseString>
{
    protected override UppercaseString ParseFromJson(PlainString raw) => UppercaseString.FromNormalized(raw);
    protected override PlainString ToWire(UppercaseString value) => value;
}

internal sealed class UtcInstantJsonConverter : CanonicalBrandJsonConverter<UtcInstant>
{
    protected override UtcInstant ParseFromJson(PlainString raw) =>
        UtcInstant.TryParse(raw, out UtcInstant parsed)
            ? parsed
            : throw new ArgumentException($"Invalid ISO-8601 UTC timestamp '{raw}'.", nameof(raw));

    protected override PlainString ToWire(UtcInstant value) => PlainString.From(value.ToIsoString());
}

internal sealed class PlainIntJsonConverter : JsonConverter<PlainInt>
{
    public override PlainInt Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        PlainInt.From(reader.GetInt32());

    public override void Write(Utf8JsonWriter writer, PlainInt value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);
}

internal sealed class NonNegativeIntJsonConverter : JsonConverter<NonNegativeInt>
{
    public override NonNegativeInt Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        try
        {
            return NonNegativeInt.From(PlainInt.From(reader.GetInt32()));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    public override void Write(Utf8JsonWriter writer, NonNegativeInt value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);
}

internal sealed class PositiveIntJsonConverter : JsonConverter<PositiveInt>
{
    public override PositiveInt Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        try
        {
            return PositiveInt.From(PlainInt.From(reader.GetInt32()));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    public override void Write(Utf8JsonWriter writer, PositiveInt value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);
}

internal sealed class PlainLongJsonConverter : JsonConverter<PlainLong>
{
    public override PlainLong Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        PlainLong.From(reader.GetInt64());

    public override void Write(Utf8JsonWriter writer, PlainLong value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);
}

internal sealed class NonNegativeLongJsonConverter : JsonConverter<NonNegativeLong>
{
    public override NonNegativeLong Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        try
        {
            return NonNegativeLong.From(PlainLong.From(reader.GetInt64()));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    public override void Write(Utf8JsonWriter writer, NonNegativeLong value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);
}

internal sealed class PositiveLongJsonConverter : JsonConverter<PositiveLong>
{
    public override PositiveLong Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        try
        {
            return PositiveLong.From(PlainLong.From(reader.GetInt64()));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    public override void Write(Utf8JsonWriter writer, PositiveLong value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);
}

internal sealed class PlainDecimalJsonConverter : JsonConverter<PlainDecimal>
{
    public override PlainDecimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        PlainDecimal.From(reader.GetDecimal());

    public override void Write(Utf8JsonWriter writer, PlainDecimal value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);
}

internal sealed class NonNegativeDecimalJsonConverter : JsonConverter<NonNegativeDecimal>
{
    public override NonNegativeDecimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        try
        {
            return NonNegativeDecimal.From(PlainDecimal.From(reader.GetDecimal()));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    public override void Write(Utf8JsonWriter writer, NonNegativeDecimal value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);
}

internal sealed class PositiveDecimalJsonConverter : JsonConverter<PositiveDecimal>
{
    public override PositiveDecimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        try
        {
            return PositiveDecimal.From(PlainDecimal.From(reader.GetDecimal()));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    public override void Write(Utf8JsonWriter writer, PositiveDecimal value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);
}

internal sealed class PercentageDecimalJsonConverter : JsonConverter<PercentageDecimal>
{
    public override PercentageDecimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        try
        {
            return PercentageDecimal.From(PlainDecimal.From(reader.GetDecimal()));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    public override void Write(Utf8JsonWriter writer, PercentageDecimal value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);
}

internal sealed class PlainDoubleJsonConverter : JsonConverter<PlainDouble>
{
    public override PlainDouble Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        PlainDouble.From(reader.GetDouble());

    public override void Write(Utf8JsonWriter writer, PlainDouble value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);
}

internal sealed class FiniteDoubleJsonConverter : JsonConverter<FiniteDouble>
{
    public override FiniteDouble Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        try
        {
            return FiniteDouble.From(PlainDouble.From(reader.GetDouble()));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    public override void Write(Utf8JsonWriter writer, FiniteDouble value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);
}

internal sealed class NonNegativeDoubleJsonConverter : JsonConverter<NonNegativeDouble>
{
    public override NonNegativeDouble Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        try
        {
            return NonNegativeDouble.From(PlainDouble.From(reader.GetDouble()));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    public override void Write(Utf8JsonWriter writer, NonNegativeDouble value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);
}

internal sealed class PositiveDoubleJsonConverter : JsonConverter<PositiveDouble>
{
    public override PositiveDouble Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        try
        {
            return PositiveDouble.From(PlainDouble.From(reader.GetDouble()));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    public override void Write(Utf8JsonWriter writer, PositiveDouble value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);
}

internal sealed class UnitIntervalDoubleJsonConverter : JsonConverter<UnitIntervalDouble>
{
    public override UnitIntervalDouble Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        try
        {
            return UnitIntervalDouble.From(PlainDouble.From(reader.GetDouble()));
        }
        catch (ArgumentOutOfRangeException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    public override void Write(Utf8JsonWriter writer, UnitIntervalDouble value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Value);
}

internal sealed class PlainBoolJsonConverter : JsonConverter<PlainBool>
{
    public override PlainBool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        PlainBool.From(reader.GetBoolean());

    public override void Write(Utf8JsonWriter writer, PlainBool value, JsonSerializerOptions options) =>
        writer.WriteBooleanValue(value.Value);
}

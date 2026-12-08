using System.Text.Json;
using System.Text.Json.Serialization;

namespace MostaqlK.Core.Types.Brands;

/// <summary>
/// Shared <see cref="JsonConverter{T}"/> base class that serializes canonical string-backed
/// brand value types as flat JSON strings and validates them upon deserialization.
/// </summary>
/// <typeparam name="T">The branded <see langword="struct"/> type.</typeparam>
public abstract class CanonicalBrandJsonConverter<T> : JsonConverter<T>
    where T : struct
{
    /// <summary>Parses a validated brand instance from its JSON wire string.</summary>
    protected abstract T ParseFromJson(string raw);

    /// <summary>Returns the canonical JSON wire string for <paramref name="value"/>.</summary>
    protected abstract string ToWireString(T value);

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
            return ParseFromJson(raw);
        }
        catch (ArgumentException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(ToWireString(value));

    /// <inheritdoc />
    public override T ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        string raw = reader.GetString()
            ?? throw new JsonException($"Expected non-null property name for {typeof(T).Name}.");

        try
        {
            return ParseFromJson(raw);
        }
        catch (ArgumentException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    /// <inheritdoc />
    public override void WriteAsPropertyName(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WritePropertyName(ToWireString(value));
}

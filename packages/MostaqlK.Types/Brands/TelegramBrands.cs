using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 branded Telegram chat identifier built on Tier 1 <see cref="PlainLong"/>.
/// Rejects <c>0</c> (Telegram never issues it); negative values are legal (groups/channels).
/// </summary>
[JsonConverter(typeof(TelegramChatIdJsonConverter))]
public readonly record struct TelegramChatId
{
    private readonly PlainLong _primitive;
    private TelegramChatId(PlainLong primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="PlainLong"/> primitive.</summary>
    public PlainLong Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainLong"/> for boundary output.</summary>
    public PlainLong AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="TelegramChatId"/> from <paramref name="input"/>.</summary>
    public static TelegramChatId From(PlainLong input)
    {
        if (input.Value == 0)
        {
            throw new ArgumentException("Telegram chat id must be non-zero.", nameof(input));
        }

        return new TelegramChatId(input);
    }

    /// <summary>Attempts to parse <paramref name="input"/> into a <see cref="TelegramChatId"/>.</summary>
    public static bool TryFrom(PlainLong input, out TelegramChatId id)
    {
        if (input.Value == 0)
        {
            id = default;
            return false;
        }

        id = new TelegramChatId(input);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>
/// Tier 2 branded Telegram message identifier built on Tier 1 <see cref="PositiveInt"/>.
/// </summary>
[JsonConverter(typeof(TelegramMessageIdJsonConverter))]
public readonly record struct TelegramMessageId
{
    private readonly PositiveInt _primitive;
    private TelegramMessageId(PositiveInt primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="PositiveInt"/> primitive.</summary>
    public PositiveInt Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PositiveInt"/> for boundary output.</summary>
    public PositiveInt AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="TelegramMessageId"/> from <see cref="PlainInt"/>.</summary>
    public static TelegramMessageId From(PlainInt input) => new(PositiveInt.From(input));

    /// <summary>Attempts to parse <paramref name="input"/> into a <see cref="TelegramMessageId"/>.</summary>
    public static bool TryFrom(PlainInt input, out TelegramMessageId id)
    {
        if (!PositiveInt.TryFrom(input, out PositiveInt parsed))
        {
            id = default;
            return false;
        }

        id = new TelegramMessageId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>
/// Tier 2 branded Telegram inline-keyboard callback payload built on Tier 1
/// <see cref="NonEmptyString"/>. Hard wire limit: ≤64 UTF-8 bytes — multi-byte Arabic payloads
/// are rejected at the brand boundary (<c>TG-001</c> upstream).
/// </summary>
[JsonConverter(typeof(TelegramCallbackDataJsonConverter))]
public readonly record struct TelegramCallbackData
{
    private const int MaxUtf8Bytes = 64;

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("telegram callback data"));
    private readonly NonEmptyString _primitive;

    private TelegramCallbackData(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="TelegramCallbackData"/> from <paramref name="input"/>.</summary>
    public static TelegramCallbackData From(PlainString input)
    {
        if (!TryFrom(input, out TelegramCallbackData parsed))
        {
            throw new ArgumentException($"Invalid {BrandLabel} '{input}'.", nameof(input));
        }

        return parsed;
    }

    /// <summary>Attempts to parse <paramref name="input"/> into a <see cref="TelegramCallbackData"/>.</summary>
    public static bool TryFrom(PlainString input, out TelegramCallbackData data)
    {
        if (!NonEmptyString.TryFrom(input.Trim(), out NonEmptyString trimmed)
            || Encoding.UTF8.GetByteCount(trimmed.Value) > MaxUtf8Bytes)
        {
            data = default;
            return false;
        }

        data = new TelegramCallbackData(trimmed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="TelegramChatId"/> as a JSON integer.</summary>
public sealed class TelegramChatIdJsonConverter : JsonConverter<TelegramChatId>
{
    /// <inheritdoc />
    public override TelegramChatId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        TelegramChatId.From(PlainLong.From(reader.GetInt64()));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, TelegramChatId value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Primitive.Value);
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="TelegramMessageId"/> as a JSON integer.</summary>
public sealed class TelegramMessageIdJsonConverter : JsonConverter<TelegramMessageId>
{
    /// <inheritdoc />
    public override TelegramMessageId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        TelegramMessageId.From(PlainInt.From(reader.GetInt32()));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, TelegramMessageId value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Primitive.Value);
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="TelegramCallbackData"/>.</summary>
public sealed class TelegramCallbackDataJsonConverter : CanonicalBrandJsonConverter<TelegramCallbackData>
{
    /// <inheritdoc />
    protected override TelegramCallbackData ParseFromJson(PlainString raw) => TelegramCallbackData.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(TelegramCallbackData value) => value.AsPlain();
}

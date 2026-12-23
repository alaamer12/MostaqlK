using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 branded Platform API consumer identifier (<c>^[a-z0-9_-]{3,64}$</c>, ASCII URL-safe,
/// UTF-8 NFC), built on Tier 1 <see cref="NonEmptyString"/>. Names a row in the admin
/// <c>api_consumers</c> registry; never a secret itself (only key hashes persist).
/// </summary>
[JsonConverter(typeof(ApiConsumerIdJsonConverter))]
public readonly partial record struct ApiConsumerId
{
    [GeneratedRegex(@"^[a-z0-9_-]{3,64}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("api consumer id"));
    private readonly NonEmptyString _primitive;

    private ApiConsumerId(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="ApiConsumerId"/> from <paramref name="input"/>.</summary>
    public static ApiConsumerId From(PlainString input)
    {
        if (!NonEmptyString.TryFrom(input.Trim(), out NonEmptyString trimmed))
        {
            throw new ArgumentException($"{BrandLabel} must be non-blank.", nameof(input));
        }

        if (!trimmed.Matches(KeyPattern()))
        {
            throw new ArgumentException($"Invalid {BrandLabel} '{input}'.", nameof(input));
        }

        return new ApiConsumerId(trimmed);
    }

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into an <see cref="ApiConsumerId"/>.</summary>
    public static bool TryFrom(PlainString input, out ApiConsumerId id)
    {
        if (!NonEmptyString.TryFrom(input.Trim(), out NonEmptyString trimmed) || !trimmed.Matches(KeyPattern()))
        {
            id = default;
            return false;
        }

        id = new ApiConsumerId(trimmed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>
/// Tier 2 branded external Platform API project identifier: Crockford Base32 payload (12 chars)
/// plus a Base37 Mod-37 checksum char (13 chars canonical uppercase), built on
/// <see cref="NonEmptyString"/>. The checksum is <b>never persisted</b> — it exists only on the
/// wire. This brand enforces canonical shape; checksum <em>correctness</em> is verified by
/// <c>CrockfordBase32Id</c> (<c>MostaqlK.Core.Primitives</c>, Foundation) at the API boundary,
/// keeping Types free of codec logic.
/// </summary>
[JsonConverter(typeof(ApiProjectIdJsonConverter))]
public readonly record struct ApiProjectId
{
    private const string PayloadAlphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>Base37 checksum alphabet (digits + uppercase + underscore = 37 symbols).</summary>
    private const string ChecksumAlphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ_";

    private const int PayloadLength = 12;
    private const int TotalLength = 13;

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("api project id"));
    private readonly NonEmptyString _primitive;

    private ApiProjectId(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>The 12-char Crockford payload segment (checksum stripped).</summary>
    public PlainString Payload => PlainString.From(_primitive.Value[..PayloadLength]);

    /// <summary>Creates a validated <see cref="ApiProjectId"/> from a canonical <paramref name="input"/>.</summary>
    public static ApiProjectId From(PlainString input)
    {
        if (!TryNormalize(input, out string? canonical) || canonical is null)
        {
            throw new ArgumentException($"Invalid {BrandLabel} '{input}'.", nameof(input));
        }

        return new ApiProjectId(NonEmptyString.From(PlainString.From(canonical)));
    }

    /// <summary>
    /// Attempts to parse <paramref name="input"/> into an <see cref="ApiProjectId"/>.
    /// Forgiving decode: trims, uppercases invariantly, strips <c>-</c>, maps <c>i/l→1</c> and
    /// <c>o→0</c>. Validates shape only — checksum correctness is the codec's job.
    /// </summary>
    public static bool TryFrom(PlainString input, out ApiProjectId id)
    {
        if (!TryNormalize(input, out string? canonical) || canonical is null)
        {
            id = default;
            return false;
        }

        id = new ApiProjectId(NonEmptyString.From(PlainString.From(canonical)));
        return true;
    }

    private static bool TryNormalize(PlainString input, out string? canonical)
    {
        canonical = null;
        string raw = (input.Value ?? string.Empty).Trim().ToUpperInvariant().Replace("-", string.Empty, StringComparison.Ordinal);
        if (raw.Length != TotalLength)
        {
            return false;
        }

        var builder = new StringBuilder(TotalLength);
        for (int i = 0; i < TotalLength; i++)
        {
            char c = raw[i];
            if (i < PayloadLength)
            {
                c = c switch
                {
                    'I' or 'L' => '1',
                    'O' => '0',
                    _ => c,
                };
                if (PayloadAlphabet.IndexOf(c) < 0)
                {
                    return false;
                }
            }
            else if (ChecksumAlphabet.IndexOf(c) < 0)
            {
                return false;
            }

            builder.Append(c);
        }

        canonical = builder.ToString();
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary>
/// Tier 2 branded opaque pagination cursor for Platform API v1 (<see cref="NonEmptyString"/>),
/// non-blank, UTF-8 NFC, ≤2048 chars. Content is AES-GCM-encrypted server-side; clients treat it
/// as an opaque string and never parse it.
/// </summary>
[JsonConverter(typeof(OpaquePageTokenJsonConverter))]
public readonly record struct OpaquePageToken
{
    private const int MaxLength = 2048;

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("opaque page token"));
    private readonly NonEmptyString _primitive;

    private OpaquePageToken(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> primitive.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="OpaquePageToken"/> from <paramref name="input"/>.</summary>
    public static OpaquePageToken From(PlainString input)
    {
        if (!TryFrom(input, out OpaquePageToken parsed))
        {
            throw new ArgumentException($"Invalid {BrandLabel} '{input}'.", nameof(input));
        }

        return parsed;
    }

    /// <summary>Attempts to parse <paramref name="input"/> into an <see cref="OpaquePageToken"/>.</summary>
    public static bool TryFrom(PlainString input, out OpaquePageToken token)
    {
        if (!NonEmptyString.TryFrom(input.Trim(), out NonEmptyString trimmed) || trimmed.Value.Length > MaxLength)
        {
            token = default;
            return false;
        }

        token = new OpaquePageToken(trimmed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="ApiConsumerId"/>.</summary>
public sealed class ApiConsumerIdJsonConverter : CanonicalBrandJsonConverter<ApiConsumerId>
{
    /// <inheritdoc />
    protected override ApiConsumerId ParseFromJson(PlainString raw) => ApiConsumerId.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(ApiConsumerId value) => value.AsPlain();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="ApiProjectId"/>.</summary>
public sealed class ApiProjectIdJsonConverter : CanonicalBrandJsonConverter<ApiProjectId>
{
    /// <inheritdoc />
    protected override ApiProjectId ParseFromJson(PlainString raw) => ApiProjectId.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(ApiProjectId value) => value.AsPlain();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="OpaquePageToken"/>.</summary>
public sealed class OpaquePageTokenJsonConverter : CanonicalBrandJsonConverter<OpaquePageToken>
{
    /// <inheritdoc />
    protected override OpaquePageToken ParseFromJson(PlainString raw) => OpaquePageToken.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(OpaquePageToken value) => value.AsPlain();
}

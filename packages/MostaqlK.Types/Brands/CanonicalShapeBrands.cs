using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 closed vocabulary for the polymorphic Silver budget shape
/// (ADR-0023). Answers <em>what kind of budget fact</em> a project carries so
/// honest <c>unset</c>/<c>unknown</c> rows never enter numeric aggregates as
/// fake zeros. Wire/storage names are the SQL CHECK vocabulary.
/// </summary>
[JsonConverter(typeof(BudgetShapeKindJsonConverter))]
public enum BudgetShapeKind
{
    /// <summary>Single exact amount (<c>exact</c>).</summary>
    Exact = 0,

    /// <summary>Min/max range (<c>range</c>).</summary>
    Range = 1,

    /// <summary>Hourly min/max range (<c>hourly_range</c>).</summary>
    HourlyRange = 2,

    /// <summary>Non-numeric qualitative budget text (<c>qualitative</c>).</summary>
    Qualitative = 3,

    /// <summary>Upstream explicitly carries no budget (<c>unset</c>).</summary>
    Unset = 4,

    /// <summary>Shape could not be determined (<c>unknown</c>).</summary>
    Unknown = 5,
}

/// <summary>Wire and storage conversions for <see cref="BudgetShapeKind"/>.</summary>
public static class BudgetShapeKindExtensions
{
    /// <summary>Returns the canonical snake_case wire/storage identifier.</summary>
    public static LowercaseString ToWire(this BudgetShapeKind shape) => shape switch
    {
        BudgetShapeKind.Exact => LowercaseString.FromNormalized(PlainString.From("exact")),
        BudgetShapeKind.Range => LowercaseString.FromNormalized(PlainString.From("range")),
        BudgetShapeKind.HourlyRange => LowercaseString.FromNormalized(PlainString.From("hourly_range")),
        BudgetShapeKind.Qualitative => LowercaseString.FromNormalized(PlainString.From("qualitative")),
        BudgetShapeKind.Unset => LowercaseString.FromNormalized(PlainString.From("unset")),
        BudgetShapeKind.Unknown => LowercaseString.FromNormalized(PlainString.From("unknown")),
        _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, "Unknown BudgetShapeKind value."),
    };

    /// <summary>
    /// Whether the shape may carry numeric budget bounds and a currency
    /// (ADR-0023). Mirrors the Silver <c>trg_projects_budget_bounds</c>
    /// trigger: only <see cref="BudgetShapeKind.Exact"/>,
    /// <see cref="BudgetShapeKind.Range"/> and
    /// <see cref="BudgetShapeKind.HourlyRange"/> qualify — qualitative,
    /// unset and unknown shapes must project NULL bounds/currency.
    /// </summary>
    public static PlainBool HasNumericBounds(this BudgetShapeKind shape) => PlainBool.From(shape is
        BudgetShapeKind.Exact or BudgetShapeKind.Range or BudgetShapeKind.HourlyRange);

    /// <summary>Attempts to parse a wire name or enum name into <see cref="BudgetShapeKind"/>.</summary>
    public static bool TryParse(PlainString raw, out BudgetShapeKind shape)
    {
        if (!LowercaseString.TryFromNormalized(raw.Trim(), out LowercaseString lowered))
        {
            shape = default;
            return false;
        }

        switch (lowered.Value)
        {
            case "exact": shape = BudgetShapeKind.Exact; return true;
            case "range": shape = BudgetShapeKind.Range; return true;
            case "hourly_range": shape = BudgetShapeKind.HourlyRange; return true;
            case "qualitative": shape = BudgetShapeKind.Qualitative; return true;
            case "unset": shape = BudgetShapeKind.Unset; return true;
            case "unknown": shape = BudgetShapeKind.Unknown; return true;
            default: return EnumPrimitives.TryParse(raw, out shape);
        }
    }

    /// <summary>Parses <paramref name="raw"/> or returns <paramref name="fallback"/>.</summary>
    public static BudgetShapeKind ParseOrDefault(PlainString raw, BudgetShapeKind fallback = BudgetShapeKind.Unknown) =>
        TryParse(raw, out BudgetShapeKind parsed) ? parsed : fallback;
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="BudgetShapeKind"/> as its wire name.</summary>
public sealed class BudgetShapeKindJsonConverter : CanonicalBrandJsonConverter<BudgetShapeKind>
{
    /// <inheritdoc />
    protected override BudgetShapeKind ParseFromJson(PlainString raw) =>
        BudgetShapeKindExtensions.TryParse(raw, out BudgetShapeKind parsed)
            ? parsed
            : throw new JsonException($"Invalid BudgetShapeKind '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(BudgetShapeKind value) => value.ToWire();
}

/// <summary>
/// Tier 2 closed vocabulary for the polymorphic Silver duration shape
/// (ADR-0023). Distinguishes an exact day count from a range, a recurring
/// contract, an upstream engagement <em>bucket</em> label (e.g. Elharefa
/// "1 - 3 months"), and honest absence — retiring synthetic
/// <c>deadline − created</c> arithmetic.
/// </summary>
[JsonConverter(typeof(DurationShapeKindJsonConverter))]
public enum DurationShapeKind
{
    /// <summary>Exact day count (<c>exact_days</c>).</summary>
    ExactDays = 0,

    /// <summary>Min/max day range (<c>range_days</c>).</summary>
    RangeDays = 1,

    /// <summary>Recurring engagement period (<c>recurring</c>).</summary>
    Recurring = 2,

    /// <summary>Upstream bucket label, not a day count (<c>bucket</c>).</summary>
    Bucket = 3,

    /// <summary>Upstream carries no duration (<c>unset</c>).</summary>
    Unset = 4,

    /// <summary>Shape could not be determined (<c>unknown</c>).</summary>
    Unknown = 5,
}

/// <summary>Wire and storage conversions for <see cref="DurationShapeKind"/>.</summary>
public static class DurationShapeKindExtensions
{
    /// <summary>Returns the canonical snake_case wire/storage identifier.</summary>
    public static LowercaseString ToWire(this DurationShapeKind shape) => shape switch
    {
        DurationShapeKind.ExactDays => LowercaseString.FromNormalized(PlainString.From("exact_days")),
        DurationShapeKind.RangeDays => LowercaseString.FromNormalized(PlainString.From("range_days")),
        DurationShapeKind.Recurring => LowercaseString.FromNormalized(PlainString.From("recurring")),
        DurationShapeKind.Bucket => LowercaseString.FromNormalized(PlainString.From("bucket")),
        DurationShapeKind.Unset => LowercaseString.FromNormalized(PlainString.From("unset")),
        DurationShapeKind.Unknown => LowercaseString.FromNormalized(PlainString.From("unknown")),
        _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, "Unknown DurationShapeKind value."),
    };

    /// <summary>Attempts to parse a wire name or enum name into <see cref="DurationShapeKind"/>.</summary>
    public static bool TryParse(PlainString raw, out DurationShapeKind shape)
    {
        if (!LowercaseString.TryFromNormalized(raw.Trim(), out LowercaseString lowered))
        {
            shape = default;
            return false;
        }

        switch (lowered.Value)
        {
            case "exact_days": shape = DurationShapeKind.ExactDays; return true;
            case "range_days": shape = DurationShapeKind.RangeDays; return true;
            case "recurring": shape = DurationShapeKind.Recurring; return true;
            case "bucket": shape = DurationShapeKind.Bucket; return true;
            case "unset": shape = DurationShapeKind.Unset; return true;
            case "unknown": shape = DurationShapeKind.Unknown; return true;
            default: return EnumPrimitives.TryParse(raw, out shape);
        }
    }

    /// <summary>Parses <paramref name="raw"/> or returns <paramref name="fallback"/>.</summary>
    public static DurationShapeKind ParseOrDefault(PlainString raw, DurationShapeKind fallback = DurationShapeKind.Unknown) =>
        TryParse(raw, out DurationShapeKind parsed) ? parsed : fallback;
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="DurationShapeKind"/> as its wire name.</summary>
public sealed class DurationShapeKindJsonConverter : CanonicalBrandJsonConverter<DurationShapeKind>
{
    /// <inheritdoc />
    protected override DurationShapeKind ParseFromJson(PlainString raw) =>
        DurationShapeKindExtensions.TryParse(raw, out DurationShapeKind parsed)
            ? parsed
            : throw new JsonException($"Invalid DurationShapeKind '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(DurationShapeKind value) => value.ToWire();
}

/// <summary>
/// Tier 2 closed vocabulary for client identity honesty (ADR-0023).
/// Records <em>why</em> <c>client_name</c> is or is not present so display
/// layers render a localized label instead of the database storing a
/// fabricated name.
/// </summary>
[JsonConverter(typeof(ClientIdentityStateJsonConverter))]
public enum ClientIdentityState
{
    /// <summary>Real client/company name exposed (<c>named</c>).</summary>
    Named = 0,

    /// <summary>Upstream exposes no client identity (<c>anonymous</c>).</summary>
    Anonymous = 1,

    /// <summary>Client profile exists but requires authentication (<c>auth_gated</c>).</summary>
    AuthGated = 2,

    /// <summary>Identity state could not be determined (<c>unknown</c>).</summary>
    Unknown = 3,
}

/// <summary>Wire and storage conversions for <see cref="ClientIdentityState"/>.</summary>
public static class ClientIdentityStateExtensions
{
    /// <summary>Returns the canonical snake_case wire/storage identifier.</summary>
    public static LowercaseString ToWire(this ClientIdentityState state) => state switch
    {
        ClientIdentityState.Named => LowercaseString.FromNormalized(PlainString.From("named")),
        ClientIdentityState.Anonymous => LowercaseString.FromNormalized(PlainString.From("anonymous")),
        ClientIdentityState.AuthGated => LowercaseString.FromNormalized(PlainString.From("auth_gated")),
        ClientIdentityState.Unknown => LowercaseString.FromNormalized(PlainString.From("unknown")),
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown ClientIdentityState value."),
    };

    /// <summary>Attempts to parse a wire name or enum name into <see cref="ClientIdentityState"/>.</summary>
    public static bool TryParse(PlainString raw, out ClientIdentityState state)
    {
        if (!LowercaseString.TryFromNormalized(raw.Trim(), out LowercaseString lowered))
        {
            state = default;
            return false;
        }

        switch (lowered.Value)
        {
            case "named": state = ClientIdentityState.Named; return true;
            case "anonymous": state = ClientIdentityState.Anonymous; return true;
            case "auth_gated": state = ClientIdentityState.AuthGated; return true;
            case "unknown": state = ClientIdentityState.Unknown; return true;
            default: return EnumPrimitives.TryParse(raw, out state);
        }
    }

    /// <summary>Parses <paramref name="raw"/> or returns <paramref name="fallback"/>.</summary>
    public static ClientIdentityState ParseOrDefault(PlainString raw, ClientIdentityState fallback = ClientIdentityState.Unknown) =>
        TryParse(raw, out ClientIdentityState parsed) ? parsed : fallback;
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="ClientIdentityState"/> as its wire name.</summary>
public sealed class ClientIdentityStateJsonConverter : CanonicalBrandJsonConverter<ClientIdentityState>
{
    /// <inheritdoc />
    protected override ClientIdentityState ParseFromJson(PlainString raw) =>
        ClientIdentityStateExtensions.TryParse(raw, out ClientIdentityState parsed)
            ? parsed
            : throw new JsonException($"Invalid ClientIdentityState '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(ClientIdentityState value) => value.ToWire();
}

/// <summary>
/// Tier 2 brand for a Bronze payload fingerprint: lowercase SHA-256 hex
/// (64 chars) used for idempotent drift/change detection on Bronze rows.
/// Built on <see cref="LowercaseString"/>.
/// </summary>
[JsonConverter(typeof(BronzePayloadHashJsonConverter))]
public readonly partial record struct BronzePayloadHash
{
    [GeneratedRegex(@"^[0-9a-f]{64}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex HashPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("bronze payload hash"));
    private readonly LowercaseString _primitive;

    private BronzePayloadHash(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="BronzePayloadHash"/> from <paramref name="input"/>.</summary>
    public static BronzePayloadHash From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, HashPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="BronzePayloadHash"/>.</summary>
    public static bool TryFrom(PlainString input, out BronzePayloadHash hash)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, HashPattern(), out LowercaseString parsed))
        {
            hash = default;
            return false;
        }

        hash = new BronzePayloadHash(parsed);
        return true;
    }

    /// <summary>Computes the SHA-256 hex fingerprint of <paramref name="payload"/> (UTF-8).</summary>
    public static BronzePayloadHash Compute(PlainString payload)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(payload.Value));
        return From(PlainString.From(Convert.ToHexStringLower(bytes)));
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="BronzePayloadHash"/> as a flat JSON string.</summary>
public sealed class BronzePayloadHashJsonConverter : CanonicalBrandJsonConverter<BronzePayloadHash>
{
    /// <inheritdoc />
    protected override BronzePayloadHash ParseFromJson(PlainString raw) => BronzePayloadHash.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(BronzePayloadHash value) => value.AsPlain();
}

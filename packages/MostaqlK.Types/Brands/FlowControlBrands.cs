using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 bounded concurrency permit count (<c>[1, 64]</c>) built on <see cref="PositiveInt"/>.
/// </summary>
[JsonConverter(typeof(ConcurrencyPermitCountJsonConverter))]
public readonly record struct ConcurrencyPermitCount
{
    private const int MinimumValue = 1;
    private const int MaximumValue = 64;

    private readonly PositiveInt _primitive;
    private ConcurrencyPermitCount(PositiveInt primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="PositiveInt"/> value.</summary>
    public PositiveInt Primitive => _primitive;

    /// <summary>Creates a validated <see cref="ConcurrencyPermitCount"/> from <paramref name="input"/>.</summary>
    public static ConcurrencyPermitCount From(PlainInt input)
    {
        var value = PositiveInt.From(input).Value;
        if (value < MinimumValue || value > MaximumValue)
        {
            throw new ArgumentOutOfRangeException(nameof(input), value, $"Concurrency permit count must be within [{MinimumValue}, {MaximumValue}].");
        }

        return new ConcurrencyPermitCount(PositiveInt.From(input));
    }

    /// <summary>Attempts to create a <see cref="ConcurrencyPermitCount"/> from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainInt input, out ConcurrencyPermitCount count)
    {
        var value = input.Value;
        if (value < MinimumValue || value > MaximumValue)
        {
            count = default;
            return false;
        }

        count = new ConcurrencyPermitCount(PositiveInt.From(input));
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="ConcurrencyPermitCount"/> as a JSON integer.</summary>
public sealed class ConcurrencyPermitCountJsonConverter : JsonConverter<ConcurrencyPermitCount>
{
    /// <inheritdoc />
    public override ConcurrencyPermitCount Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        ConcurrencyPermitCount.From(PlainInt.From(reader.GetInt32()));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, ConcurrencyPermitCount value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Primitive.Value);
}

/// <summary>
/// Tier 2 bounded Flink-style flow-control credit count (<c>[0, 4096]</c>) built on <see cref="NonNegativeInt"/>.
/// </summary>
[JsonConverter(typeof(FlowCreditCountJsonConverter))]
public readonly record struct FlowCreditCount
{
    private const int MinimumValue = 0;
    private const int MaximumValue = 4096;

    private readonly NonNegativeInt _primitive;
    private FlowCreditCount(NonNegativeInt primitive) => _primitive = primitive;

    /// <summary>Zero credits.</summary>
    public static FlowCreditCount Zero { get; } = new(NonNegativeInt.Zero);

    /// <summary>Single credit.</summary>
    public static FlowCreditCount One { get; } = new(NonNegativeInt.From(PlainInt.From(1)));

    /// <summary>Underlying Tier 1 <see cref="NonNegativeInt"/> value.</summary>
    public NonNegativeInt Primitive => _primitive;

    /// <summary>Creates a validated <see cref="FlowCreditCount"/> from <paramref name="input"/>.</summary>
    public static FlowCreditCount From(PlainInt input)
    {
        var value = NonNegativeInt.From(input).Value;
        if (value < MinimumValue || value > MaximumValue)
        {
            throw new ArgumentOutOfRangeException(nameof(input), value, $"Flow credit count must be within [{MinimumValue}, {MaximumValue}].");
        }

        return new FlowCreditCount(NonNegativeInt.From(input));
    }

    /// <summary>Attempts to create a <see cref="FlowCreditCount"/> from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainInt input, out FlowCreditCount credits)
    {
        var value = input.Value;
        if (value < MinimumValue || value > MaximumValue)
        {
            credits = default;
            return false;
        }

        credits = new FlowCreditCount(NonNegativeInt.From(input));
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FlowCreditCount"/> as a JSON integer.</summary>
public sealed class FlowCreditCountJsonConverter : JsonConverter<FlowCreditCount>
{
    /// <inheritdoc />
    public override FlowCreditCount Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        FlowCreditCount.From(PlainInt.From(reader.GetInt32()));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, FlowCreditCount value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Primitive.Value);
}

/// <summary>
/// Tier 2 bounded inter-request wire spacing in milliseconds (<c>[0, 3_600_000]</c>).
/// </summary>
[JsonConverter(typeof(SpacingMillisecondsJsonConverter))]
public readonly record struct SpacingMilliseconds
{
    private const int MinimumValue = 0;
    private const int MaximumValue = 3_600_000;

    private readonly NonNegativeInt _primitive;
    private SpacingMilliseconds(NonNegativeInt primitive) => _primitive = primitive;

    /// <summary>Zero milliseconds spacing.</summary>
    public static SpacingMilliseconds Zero { get; } = new(NonNegativeInt.Zero);

    /// <summary>Underlying Tier 1 <see cref="NonNegativeInt"/> value.</summary>
    public NonNegativeInt Primitive => _primitive;

    /// <summary>Creates a validated <see cref="SpacingMilliseconds"/> from <paramref name="input"/>.</summary>
    public static SpacingMilliseconds From(PlainInt input)
    {
        var value = NonNegativeInt.From(input).Value;
        if (value < MinimumValue || value > MaximumValue)
        {
            throw new ArgumentOutOfRangeException(nameof(input), value, $"Spacing milliseconds must be within [{MinimumValue}, {MaximumValue}].");
        }

        return new SpacingMilliseconds(NonNegativeInt.From(input));
    }

    /// <summary>Attempts to create a <see cref="SpacingMilliseconds"/> from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainInt input, out SpacingMilliseconds spacing)
    {
        var value = input.Value;
        if (value < MinimumValue || value > MaximumValue)
        {
            spacing = default;
            return false;
        }

        spacing = new SpacingMilliseconds(NonNegativeInt.From(input));
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="SpacingMilliseconds"/> as a JSON integer.</summary>
public sealed class SpacingMillisecondsJsonConverter : JsonConverter<SpacingMilliseconds>
{
    /// <inheritdoc />
    public override SpacingMilliseconds Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        SpacingMilliseconds.From(PlainInt.From(reader.GetInt32()));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, SpacingMilliseconds value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Primitive.Value);
}

/// <summary>
/// Tier 2 bounded Fair-Scheduler / HTB tributary weight (<c>[1, 100]</c>).
/// </summary>
[JsonConverter(typeof(TributaryWeightJsonConverter))]
public readonly record struct TributaryWeight
{
    private const int MinimumValue = 1;
    private const int MaximumValue = 100;

    private readonly PositiveInt _primitive;
    private TributaryWeight(PositiveInt primitive) => _primitive = primitive;

    /// <summary>Default neutral weight (1).</summary>
    public static TributaryWeight Default { get; } = new(PositiveInt.From(PlainInt.From(1)));

    /// <summary>Underlying Tier 1 <see cref="PositiveInt"/> value.</summary>
    public PositiveInt Primitive => _primitive;

    /// <summary>Creates a validated <see cref="TributaryWeight"/> from <paramref name="input"/>.</summary>
    public static TributaryWeight From(PlainInt input)
    {
        var value = PositiveInt.From(input).Value;
        if (value < MinimumValue || value > MaximumValue)
        {
            throw new ArgumentOutOfRangeException(nameof(input), value, $"Tributary weight must be within [{MinimumValue}, {MaximumValue}].");
        }

        return new TributaryWeight(PositiveInt.From(input));
    }

    /// <summary>Attempts to create a <see cref="TributaryWeight"/> from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainInt input, out TributaryWeight weight)
    {
        var value = input.Value;
        if (value < MinimumValue || value > MaximumValue)
        {
            weight = default;
            return false;
        }

        weight = new TributaryWeight(PositiveInt.From(input));
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="TributaryWeight"/> as a JSON integer.</summary>
public sealed class TributaryWeightJsonConverter : JsonConverter<TributaryWeight>
{
    /// <inheritdoc />
    public override TributaryWeight Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        TributaryWeight.From(PlainInt.From(reader.GetInt32()));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, TributaryWeight value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Primitive.Value);
}

/// <summary>
/// Tier 2 canonical ASCII snake_case flow-control decision reason code.
/// </summary>
[JsonConverter(typeof(FlowReasonCodeJsonConverter))]
public readonly partial record struct FlowReasonCode
{
    private readonly LowercaseString _primitive;
    private FlowReasonCode(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Permit granted immediately.</summary>
    public static FlowReasonCode Granted { get; } = From(PlainString.From("granted"));

    /// <summary>Deferred by GCRA virtual-time pacing.</summary>
    public static FlowReasonCode GcraDeferred { get; } = From(PlainString.From("gcra_deferred"));

    /// <summary>Deferred by external HTTP Retry-After or 429 cooldown.</summary>
    public static FlowReasonCode RetryAfter { get; } = From(PlainString.From("retry_after"));

    /// <summary>Throttled by Loop B soft host/device resource pressure.</summary>
    public static FlowReasonCode SoftPressure { get; } = From(PlainString.From("soft_pressure"));

    /// <summary>Paused by Loop B hard host/device resource pressure.</summary>
    public static FlowReasonCode HardPressure { get; } = From(PlainString.From("hard_pressure"));

    /// <summary>Cold-lane work shed by CoDel sojourn guard.</summary>
    public static FlowReasonCode CodelShed { get; } = From(PlainString.From("codel_shed"));

    /// <summary>OS background execution quota exhausted and checkpointed.</summary>
    public static FlowReasonCode QuotaExhausted { get; } = From(PlainString.From("quota_exhausted"));

    /// <summary>Cloud push backend or channel unreachable.</summary>
    public static FlowReasonCode CloudUnreachable { get; } = From(PlainString.From("cloud_unreachable"));

    /// <summary>Credit pool exhausted; caller must yield.</summary>
    public static FlowReasonCode CreditsExhausted { get; } = From(PlainString.From("credits_exhausted"));

    /// <summary>No due work across active tributaries.</summary>
    public static FlowReasonCode Idle { get; } = From(PlainString.From("idle"));

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> value.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Creates a validated <see cref="FlowReasonCode"/> from <paramref name="input"/>.</summary>
    public static FlowReasonCode From(PlainString input)
    {
        if (!TryFrom(input, out FlowReasonCode code))
        {
            throw new ArgumentException($"Invalid flow reason code '{input}'. Expected ASCII snake_case [a-z0-9_]{{1,64}}.", nameof(input));
        }

        return code;
    }

    /// <summary>Attempts to create a <see cref="FlowReasonCode"/> from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainString input, out FlowReasonCode code)
    {
        if (!LowercaseString.TryFromNormalized(input.Trim(), out LowercaseString lowered)
            || !SnakeCasePattern().IsMatch(lowered.Value))
        {
            code = default;
            return false;
        }

        code = new FlowReasonCode(lowered);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();

    [GeneratedRegex("^[a-z0-9_]{1,64}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex SnakeCasePattern();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FlowReasonCode"/> as a lowercase string.</summary>
public sealed class FlowReasonCodeJsonConverter : CanonicalBrandJsonConverter<FlowReasonCode>
{
    /// <inheritdoc />
    protected override FlowReasonCode ParseFromJson(PlainString raw) => FlowReasonCode.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(FlowReasonCode value) => value.Primitive;
}

/// <summary>
/// Tier 2 canonical SEDA pipeline stage identifier.
/// </summary>
[JsonConverter(typeof(FlowStageIdJsonConverter))]
public readonly partial record struct FlowStageId
{
    private readonly LowercaseString _primitive;
    private FlowStageId(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Stage 1: sequential in-memory admission &amp; frontier.</summary>
    public static FlowStageId Admission { get; } = From(PlainString.From("admission"));

    /// <summary>Stage 2: parallel network fetch / send I/O.</summary>
    public static FlowStageId FetchIo { get; } = From(PlainString.From("fetch_io"));

    /// <summary>Stage 3: parallel CPU parse and projection.</summary>
    public static FlowStageId ParseTransform { get; } = From(PlainString.From("parse_transform"));

    /// <summary>Stage 4: serialized durable SQLite commit sink.</summary>
    public static FlowStageId CommitSink { get; } = From(PlainString.From("commit_sink"));

    /// <summary>Side bulkhead: single-flight WAF challenge minting.</summary>
    public static FlowStageId WafMint { get; } = From(PlainString.From("waf_mint"));

    /// <summary>Side bulkhead: Admin DuckDB analytics projection.</summary>
    public static FlowStageId AnalyticsDuckDb { get; } = From(PlainString.From("analytics_duckdb"));

    /// <summary>Side bulkhead: outbound Cloud Push notification dispatch.</summary>
    public static FlowStageId PushDispatch { get; } = From(PlainString.From("push_dispatch"));

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> value.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Creates a validated <see cref="FlowStageId"/> from <paramref name="input"/>.</summary>
    public static FlowStageId From(PlainString input)
    {
        if (!TryFrom(input, out FlowStageId id))
        {
            throw new ArgumentException($"Invalid flow stage id '{input}'. Expected ASCII snake_case [a-z0-9_]{{1,64}}.", nameof(input));
        }

        return id;
    }

    /// <summary>Attempts to create a <see cref="FlowStageId"/> from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainString input, out FlowStageId id)
    {
        if (!LowercaseString.TryFromNormalized(input.Trim(), out LowercaseString lowered)
            || !StageIdPattern().IsMatch(lowered.Value))
        {
            id = default;
            return false;
        }

        id = new FlowStageId(lowered);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();

    [GeneratedRegex("^[a-z0-9_]{1,64}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex StageIdPattern();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FlowStageId"/> as a lowercase string.</summary>
public sealed class FlowStageIdJsonConverter : CanonicalBrandJsonConverter<FlowStageId>
{
    /// <inheritdoc />
    protected override FlowStageId ParseFromJson(PlainString raw) => FlowStageId.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(FlowStageId value) => value.Primitive;
}

/// <summary>
/// Tier 2 opaque correlation identifier for an active flow-control permit lease.
/// </summary>
[JsonConverter(typeof(FlowPermitLeaseIdJsonConverter))]
public readonly record struct FlowPermitLeaseId
{
    private readonly NonEmptyString _primitive;
    private FlowPermitLeaseId(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> value.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Creates a validated <see cref="FlowPermitLeaseId"/> from <paramref name="input"/>.</summary>
    public static FlowPermitLeaseId From(PlainString input) => new(NonEmptyString.From(input));

    /// <summary>Attempts to create a <see cref="FlowPermitLeaseId"/> from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainString input, out FlowPermitLeaseId leaseId)
    {
        if (!NonEmptyString.TryFrom(input, out NonEmptyString parsed))
        {
            leaseId = default;
            return false;
        }

        leaseId = new FlowPermitLeaseId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FlowPermitLeaseId"/> as a string.</summary>
public sealed class FlowPermitLeaseIdJsonConverter : CanonicalBrandJsonConverter<FlowPermitLeaseId>
{
    /// <inheritdoc />
    protected override FlowPermitLeaseId ParseFromJson(PlainString raw) => FlowPermitLeaseId.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(FlowPermitLeaseId value) => value.Primitive;
}

/// <summary>
/// Tier 2 bounded ASCII push-event deduplication token (<c>1..128</c> printable non-whitespace chars).
/// </summary>
[JsonConverter(typeof(PushEventIdJsonConverter))]
public readonly partial record struct PushEventId
{
    private readonly NonEmptyString _primitive;
    private PushEventId(NonEmptyString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="NonEmptyString"/> value.</summary>
    public NonEmptyString Primitive => _primitive;

    /// <summary>Creates a validated <see cref="PushEventId"/> from <paramref name="input"/>.</summary>
    public static PushEventId From(PlainString input)
    {
        if (!TryFrom(input, out PushEventId eventId))
        {
            throw new ArgumentException("PushEventId must be 1..128 printable ASCII non-whitespace characters.", nameof(input));
        }

        return eventId;
    }

    /// <summary>Attempts to create a <see cref="PushEventId"/> from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainString input, out PushEventId eventId)
    {
        if (!NonEmptyString.TryFrom(input.Trim(), out NonEmptyString trimmed)
            || !EventIdPattern().IsMatch(trimmed.Value))
        {
            eventId = default;
            return false;
        }

        eventId = new PushEventId(trimmed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();

    [GeneratedRegex(@"^[\x21-\x7E]{1,128}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex EventIdPattern();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="PushEventId"/> as a string.</summary>
public sealed class PushEventIdJsonConverter : CanonicalBrandJsonConverter<PushEventId>
{
    /// <inheritdoc />
    protected override PushEventId ParseFromJson(PlainString raw) => PushEventId.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(PushEventId value) => value.Primitive;
}

/// <summary>
/// Tier 2 redacted device push-notification registration token (FCM/APNs, length <c>16..4096</c>).
/// <see cref="ToString"/> unconditionally returns <c>"[REDACTED]"</c> so tokens never leak into logs
/// or telemetry; secure storage/transport boundaries call <see cref="ExposeSecretForBoundary"/>.
/// </summary>
[JsonConverter(typeof(DevicePushTokenJsonConverter))]
public readonly record struct DevicePushToken
{
    private const int MinimumLength = 16;
    private const int MaximumLength = 4096;
    private const string RedactedPlaceholder = "[REDACTED]";

    private readonly NonEmptyString _secret;
    private DevicePushToken(NonEmptyString secret) => _secret = secret;

    /// <summary>Creates a validated <see cref="DevicePushToken"/> from <paramref name="input"/>.</summary>
    public static DevicePushToken From(PlainString input)
    {
        if (!TryFrom(input, out DevicePushToken token))
        {
            throw new ArgumentException($"DevicePushToken must be {MinimumLength}..{MaximumLength} non-whitespace characters.", nameof(input));
        }

        return token;
    }

    /// <summary>Attempts to create a <see cref="DevicePushToken"/> from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainString input, out DevicePushToken token)
    {
        if (!NonEmptyString.TryFrom(input.Trim(), out NonEmptyString trimmed)
            || trimmed.Value.Length < MinimumLength
            || trimmed.Value.Length > MaximumLength
            || trimmed.Value.Any(char.IsWhiteSpace))
        {
            token = default;
            return false;
        }

        token = new DevicePushToken(trimmed);
        return true;
    }

    /// <summary>Exposes the raw push token strictly at secure storage or HTTPS transport boundaries.</summary>
    public NonEmptyString ExposeSecretForBoundary() => _secret;

    /// <inheritdoc />
    public override string ToString() => RedactedPlaceholder;
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="DevicePushToken"/> as <c>"[REDACTED]"</c>.</summary>
public sealed class DevicePushTokenJsonConverter : JsonConverter<DevicePushToken>
{
    /// <inheritdoc />
    public override DevicePushToken Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        DevicePushToken.From(PlainString.From(reader.GetString() ?? string.Empty));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, DevicePushToken value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString());
}

/// <summary>
/// Orthogonal Mobile data-delivery mode (<c>Q1</c>): <see cref="LocalStandalone"/> scrapes directly
/// on-device within OS caps; <see cref="CloudPush"/> receives 24/7 pushes from Admin with zero local scraping.
/// </summary>
[JsonConverter(typeof(MobileSyncModeJsonConverter))]
public enum MobileSyncMode
{
    /// <summary>Direct on-device scraping within OS background caps (zero cloud dependency).</summary>
    LocalStandalone = 0,

    /// <summary>24/7 push delivery from Admin + Platform API v1 delta sync (0 RPM local scraping).</summary>
    CloudPush = 1,
}

/// <summary>Wire conversions for <see cref="MobileSyncMode"/>.</summary>
public static class MobileSyncModeExtensions
{
    /// <summary>Returns the canonical lowercase wire identifier.</summary>
    public static LowercaseString ToWire(this MobileSyncMode mode) => mode switch
    {
        MobileSyncMode.LocalStandalone => LowercaseString.FromNormalized(PlainString.From("local_standalone")),
        MobileSyncMode.CloudPush => LowercaseString.FromNormalized(PlainString.From("cloud_push")),
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown MobileSyncMode value."),
    };

    /// <summary>Attempts to parse a wire or enum name into <see cref="MobileSyncMode"/>.</summary>
    public static bool TryParse(PlainString raw, out MobileSyncMode mode)
    {
        if (!LowercaseString.TryFromNormalized(raw.Trim(), out LowercaseString lowered))
        {
            mode = default;
            return false;
        }

        switch (lowered.Value)
        {
            case "local_standalone":
            case "localstandalone":
                mode = MobileSyncMode.LocalStandalone;
                return true;
            case "cloud_push":
            case "cloudpush":
                mode = MobileSyncMode.CloudPush;
                return true;
            default:
                mode = default;
                return false;
        }
    }

    /// <summary>Parses <paramref name="raw"/> or returns <paramref name="fallback"/>.</summary>
    public static MobileSyncMode ParseOrDefault(PlainString raw, MobileSyncMode fallback = MobileSyncMode.LocalStandalone) =>
        TryParse(raw, out MobileSyncMode parsed) ? parsed : fallback;
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="MobileSyncMode"/> as a lowercase string.</summary>
public sealed class MobileSyncModeJsonConverter : CanonicalBrandJsonConverter<MobileSyncMode>
{
    /// <inheritdoc />
    protected override MobileSyncMode ParseFromJson(PlainString raw) =>
        MobileSyncModeExtensions.TryParse(raw, out MobileSyncMode parsed)
            ? parsed
            : throw new JsonException($"Invalid MobileSyncMode '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(MobileSyncMode value) => value.ToWire();
}

/// <summary>
/// Orthogonal build distribution track (<c>-p:DistributionTrack=sideload|store</c>) controlling
/// Play Store <c>G2</c> manifest compliance vs. sideloaded persistent capabilities.
/// </summary>
[JsonConverter(typeof(DistributionTrackJsonConverter))]
public enum DistributionTrack
{
    /// <summary>Personal sideload APK build (permits <c>specialUse</c> foreground service).</summary>
    Sideload = 0,

    /// <summary>Google Play / Apple App Store compliant build (strips sideload-only manifest declarations).</summary>
    Store = 1,
}

/// <summary>Wire conversions for <see cref="DistributionTrack"/>.</summary>
public static class DistributionTrackExtensions
{
    /// <summary>Returns the canonical lowercase wire identifier.</summary>
    public static LowercaseString ToWire(this DistributionTrack track) => track switch
    {
        DistributionTrack.Sideload => LowercaseString.FromNormalized(PlainString.From("sideload")),
        DistributionTrack.Store => LowercaseString.FromNormalized(PlainString.From("store")),
        _ => throw new ArgumentOutOfRangeException(nameof(track), track, "Unknown DistributionTrack value."),
    };

    /// <summary>Attempts to parse a wire name into <see cref="DistributionTrack"/>.</summary>
    public static bool TryParse(PlainString raw, out DistributionTrack track)
    {
        if (!LowercaseString.TryFromNormalized(raw.Trim(), out LowercaseString lowered))
        {
            track = default;
            return false;
        }

        switch (lowered.Value)
        {
            case "sideload":
                track = DistributionTrack.Sideload;
                return true;
            case "store":
                track = DistributionTrack.Store;
                return true;
            default:
                track = default;
                return false;
        }
    }
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="DistributionTrack"/> as a lowercase string.</summary>
public sealed class DistributionTrackJsonConverter : CanonicalBrandJsonConverter<DistributionTrack>
{
    /// <inheritdoc />
    protected override DistributionTrack ParseFromJson(PlainString raw) =>
        DistributionTrackExtensions.TryParse(raw, out DistributionTrack parsed)
            ? parsed
            : throw new JsonException($"Invalid DistributionTrack '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(DistributionTrack value) => value.ToWire();
}

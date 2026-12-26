using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Tier 2 branded identifier for a host surface configuration envelope
/// (<c>desktop</c>, <c>mobile</c>, <c>admin</c>, <c>telegram</c>). One
/// envelope per app host declares that surface's numeric bound rows.
/// </summary>
[JsonConverter(typeof(ConfigEnvelopeIdJsonConverter))]
public readonly partial record struct ConfigEnvelopeId
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_.-]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("config envelope id"));
    private readonly LowercaseString _primitive;

    private ConfigEnvelopeId(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="ConfigEnvelopeId"/> from <paramref name="input"/>.</summary>
    public static ConfigEnvelopeId From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="ConfigEnvelopeId"/>.</summary>
    public static bool TryFrom(PlainString input, out ConfigEnvelopeId id)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            id = default;
            return false;
        }

        id = new ConfigEnvelopeId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="ConfigEnvelopeId"/>.</summary>
public sealed class ConfigEnvelopeIdJsonConverter : CanonicalBrandJsonConverter<ConfigEnvelopeId>
{
    /// <inheritdoc />
    protected override ConfigEnvelopeId ParseFromJson(PlainString raw) => ConfigEnvelopeId.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(ConfigEnvelopeId value) => value.AsPlain();
}

/// <summary>
/// Tier 2 branded identifier for the reason a configuration bound layer
/// imposes a constraint (<c>system_safety</c>, <c>source_tolerance</c>,
/// <c>surface_envelope</c>, <c>channel_environment</c>, <c>plan_entitlement</c>,
/// <c>user_request</c>). Audit/telemetry vocabulary only.
/// </summary>
[JsonConverter(typeof(BoundReasonCodeJsonConverter))]
public readonly partial record struct BoundReasonCode
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_.-]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("bound reason code"));
    private readonly LowercaseString _primitive;

    private BoundReasonCode(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="BoundReasonCode"/> from <paramref name="input"/>.</summary>
    public static BoundReasonCode From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="BoundReasonCode"/>.</summary>
    public static bool TryFrom(PlainString input, out BoundReasonCode id)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            id = default;
            return false;
        }

        id = new BoundReasonCode(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="BoundReasonCode"/>.</summary>
public sealed class BoundReasonCodeJsonConverter : CanonicalBrandJsonConverter<BoundReasonCode>
{
    /// <inheritdoc />
    protected override BoundReasonCode ParseFromJson(PlainString raw) => BoundReasonCode.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(BoundReasonCode value) => value.AsPlain();
}

/// <summary>
/// The six ordered configuration-bound layers. Lower ordinal = higher safety;
/// the tie-break law attributes equal bounds to the lower-ordinal layer so a
/// plan upgrade is never sold when a safety layer ties the cap.
/// </summary>
public enum BoundLimitingLayer
{
    /// <summary>Layer 1 — global safety guardrail owned by Foundation/Capabilities.</summary>
    System = 0,

    /// <summary>Layer 2 — remote-site tolerance declared by <c>ISourceDescriptor</c>.</summary>
    Source = 1,

    /// <summary>Layer 3 — host surface envelope (<c>ISurfaceConfigEnvelope</c>).</summary>
    Surface = 2,

    /// <summary>Layer 4 — release channel × environment policy.</summary>
    ChannelEnvironment = 3,

    /// <summary>Layer 5 — commercial plan entitlement bounds.</summary>
    Plan = 4,

    /// <summary>Layer 6 — the user's stored/requested value.</summary>
    User = 5,
}

/// <summary>
/// Which direction is safer when bound layers are disjoint and the resolver
/// must fail closed. <see cref="HigherIsSafer"/> applies to interval/cadence
/// settings (slowest safe floor wins); <see cref="LowerIsSafer"/> applies to
/// rate/concurrency settings (lowest ceiling wins).
/// </summary>
public enum ConfigBoundDirection
{
    /// <summary>Intervals/cadence — on disjoint bounds, the highest minimum wins.</summary>
    HigherIsSafer = 0,

    /// <summary>Rates/concurrency — on disjoint bounds, the lowest maximum wins.</summary>
    LowerIsSafer = 1,
}

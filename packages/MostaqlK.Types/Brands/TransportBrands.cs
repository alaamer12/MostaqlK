using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Closed transport tier enum declared per source on <see cref="MostaqlK.Types.Shapes.TransportRequirement"/>.
/// <see cref="Auto"/> is resolved to an <see cref="EffectiveTransportTier"/> before dispatch.
/// </summary>
[JsonConverter(typeof(TransportTierJsonConverter))]
public enum TransportTier
{
    /// <summary>Managed <c>HttpClient</c>/<c>SocketsHttpHandler</c> baseline (cost 1).</summary>
    Requests,

    /// <summary>Browser TLS/H2 impersonation engine via <c>ICffiHttpEngine</c> (cost 3).</summary>
    Cffi,

    /// <summary>Source-bespoke transport contributed inside the source module.</summary>
    Custom,

    /// <summary>Adaptive Requests↔Cffi escalation ladder with persisted hysteresis.</summary>
    Auto,
}

/// <summary>Wire conversions for <see cref="TransportTier"/>.</summary>
public static class TransportTierExtensions
{
    /// <summary>Returns the canonical lowercase wire identifier.</summary>
    public static LowercaseString ToWire(this TransportTier tier) => tier switch
    {
        TransportTier.Requests => LowercaseString.FromNormalized(PlainString.From("requests")),
        TransportTier.Cffi => LowercaseString.FromNormalized(PlainString.From("cffi")),
        TransportTier.Custom => LowercaseString.FromNormalized(PlainString.From("custom")),
        TransportTier.Auto => LowercaseString.FromNormalized(PlainString.From("auto")),
        _ => throw new ArgumentOutOfRangeException(nameof(tier), tier, "Unknown TransportTier value."),
    };

    /// <summary>Attempts to parse a wire name into <see cref="TransportTier"/>.</summary>
    public static bool TryParse(PlainString raw, out TransportTier tier)
    {
        if (!LowercaseString.TryFromNormalized(raw.Trim(), out LowercaseString lowered))
        {
            tier = default;
            return false;
        }

        switch (lowered.Value)
        {
            case "requests": tier = TransportTier.Requests; return true;
            case "cffi": tier = TransportTier.Cffi; return true;
            case "custom": tier = TransportTier.Custom; return true;
            case "auto": tier = TransportTier.Auto; return true;
            default: tier = default; return false;
        }
    }

    /// <summary>Parses <paramref name="raw"/> or returns <paramref name="fallback"/>.</summary>
    public static TransportTier ParseOrDefault(PlainString raw, TransportTier fallback = TransportTier.Requests) =>
        TryParse(raw, out TransportTier parsed) ? parsed : fallback;
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="TransportTier"/> as a flat lowercase string.</summary>
public sealed class TransportTierJsonConverter : CanonicalBrandJsonConverter<TransportTier>
{
    /// <inheritdoc />
    protected override TransportTier ParseFromJson(PlainString raw) =>
        TransportTierExtensions.TryParse(raw, out TransportTier parsed)
            ? parsed
            : throw new JsonException($"Invalid TransportTier '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(TransportTier value) => value.ToWire();
}

/// <summary>
/// Closed concrete transport tier reachable by plugins. <see cref="Auto"/> is deliberately
/// absent: the compiler proves the adaptive tier can never reach a concrete plugin.
/// </summary>
[JsonConverter(typeof(EffectiveTransportTierJsonConverter))]
public enum EffectiveTransportTier
{
    /// <summary>Managed HTTP baseline.</summary>
    Requests,

    /// <summary>Browser TLS/H2 impersonation engine.</summary>
    Cffi,

    /// <summary>Source-bespoke custom transport.</summary>
    Custom,
}

/// <summary>Wire conversions for <see cref="EffectiveTransportTier"/>.</summary>
public static class EffectiveTransportTierExtensions
{
    /// <summary>Returns the canonical lowercase wire identifier.</summary>
    public static LowercaseString ToWire(this EffectiveTransportTier tier) => tier switch
    {
        EffectiveTransportTier.Requests => LowercaseString.FromNormalized(PlainString.From("requests")),
        EffectiveTransportTier.Cffi => LowercaseString.FromNormalized(PlainString.From("cffi")),
        EffectiveTransportTier.Custom => LowercaseString.FromNormalized(PlainString.From("custom")),
        _ => throw new ArgumentOutOfRangeException(nameof(tier), tier, "Unknown EffectiveTransportTier value."),
    };

    /// <summary>Attempts to parse a wire name into <see cref="EffectiveTransportTier"/>.</summary>
    public static bool TryParse(PlainString raw, out EffectiveTransportTier tier)
    {
        if (!LowercaseString.TryFromNormalized(raw.Trim(), out LowercaseString lowered))
        {
            tier = default;
            return false;
        }

        switch (lowered.Value)
        {
            case "requests": tier = EffectiveTransportTier.Requests; return true;
            case "cffi": tier = EffectiveTransportTier.Cffi; return true;
            case "custom": tier = EffectiveTransportTier.Custom; return true;
            default: tier = default; return false;
        }
    }
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="EffectiveTransportTier"/>.</summary>
public sealed class EffectiveTransportTierJsonConverter : CanonicalBrandJsonConverter<EffectiveTransportTier>
{
    /// <inheritdoc />
    protected override EffectiveTransportTier ParseFromJson(PlainString raw) =>
        EffectiveTransportTierExtensions.TryParse(raw, out EffectiveTransportTier parsed)
            ? parsed
            : throw new JsonException($"Invalid EffectiveTransportTier '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(EffectiveTransportTier value) => value.ToWire();
}

/// <summary>
/// Closed transport outcome classification emitted by <c>HttpFailurePolicy</c> and consumed by
/// the pure <c>TransportLadderDecider</c> — the 3-way error class that decides
/// retry-same-rung vs escalate vs abort.
/// </summary>
[JsonConverter(typeof(TransportSignalKindJsonConverter))]
public enum TransportSignalKind
{
    /// <summary>2xx success — ladder wins.</summary>
    Clean,

    /// <summary>HTTP 429 — abort with Retry-After (Delta and HTTP-Date); never escalate.</summary>
    RateLimited429,

    /// <summary>TLS/WAF/Cloudflare challenge block — escalate to next rung when enabled.</summary>
    TlsOrWafBlocked,

    /// <summary>Source WAF JS challenge (HTTP 202 / <c>gokuProps</c>) — mint &amp; retry once.</summary>
    WafTokenRequired,

    /// <summary>HTTP 404/410 or not-found code — terminal missing.</summary>
    Missing,

    /// <summary>Other 4xx (400/401/403-below-threshold/405/412) — terminal client error.</summary>
    ClientError4xx,

    /// <summary>5xx — retryable only for idempotent requests with attempts remaining.</summary>
    ServerError5xx,

    /// <summary>Timeout/DNS/TLS transport failure — retryable when idempotent.</summary>
    TransientNetwork,

    /// <summary>SSRF/redirect/downgrade/body-cap security violation — never retried.</summary>
    SecurityViolation,
}

/// <summary>Snake-case wire conversions for <see cref="TransportSignalKind"/>.</summary>
public static class TransportSignalKindExtensions
{
    /// <summary>Returns the canonical lowercase snake_case wire string.</summary>
    public static LowercaseString ToWire(this TransportSignalKind kind) => kind switch
    {
        TransportSignalKind.Clean => LowercaseString.FromNormalized(PlainString.From("clean")),
        TransportSignalKind.RateLimited429 => LowercaseString.FromNormalized(PlainString.From("rate_limited_429")),
        TransportSignalKind.TlsOrWafBlocked => LowercaseString.FromNormalized(PlainString.From("tls_or_waf_blocked")),
        TransportSignalKind.WafTokenRequired => LowercaseString.FromNormalized(PlainString.From("waf_token_required")),
        TransportSignalKind.Missing => LowercaseString.FromNormalized(PlainString.From("missing")),
        TransportSignalKind.ClientError4xx => LowercaseString.FromNormalized(PlainString.From("client_error_4xx")),
        TransportSignalKind.ServerError5xx => LowercaseString.FromNormalized(PlainString.From("server_error_5xx")),
        TransportSignalKind.TransientNetwork => LowercaseString.FromNormalized(PlainString.From("transient_network")),
        TransportSignalKind.SecurityViolation => LowercaseString.FromNormalized(PlainString.From("security_violation")),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown TransportSignalKind value."),
    };

    /// <summary>Attempts to parse a snake_case wire string into <see cref="TransportSignalKind"/>.</summary>
    public static bool TryParse(PlainString raw, out TransportSignalKind kind)
    {
        if (!LowercaseString.TryFromNormalized(raw.Trim(), out LowercaseString lowered))
        {
            kind = default;
            return false;
        }

        switch (lowered.Value)
        {
            case "clean": kind = TransportSignalKind.Clean; return true;
            case "rate_limited_429": kind = TransportSignalKind.RateLimited429; return true;
            case "tls_or_waf_blocked": kind = TransportSignalKind.TlsOrWafBlocked; return true;
            case "waf_token_required": kind = TransportSignalKind.WafTokenRequired; return true;
            case "missing": kind = TransportSignalKind.Missing; return true;
            case "client_error_4xx": kind = TransportSignalKind.ClientError4xx; return true;
            case "server_error_5xx": kind = TransportSignalKind.ServerError5xx; return true;
            case "transient_network": kind = TransportSignalKind.TransientNetwork; return true;
            case "security_violation": kind = TransportSignalKind.SecurityViolation; return true;
            default: kind = default; return false;
        }
    }

    /// <summary>
    /// Signals that terminate the ladder unconditionally — never retried, never escalated.
    /// <see cref="TransportSignalKind.ClientError4xx"/> is excluded: it is terminal only when the
    /// failure carried an HTTP status, a fact the kind alone cannot express.
    /// </summary>
    public static PlainBool IsTerminal(this TransportSignalKind kind) => PlainBool.From(kind is
        TransportSignalKind.Missing
        or TransportSignalKind.SecurityViolation
        or TransportSignalKind.WafTokenRequired);

    /// <summary>Parses <paramref name="raw"/> or returns <paramref name="fallback"/>.</summary>
    public static TransportSignalKind ParseOrDefault(PlainString raw, TransportSignalKind fallback = TransportSignalKind.Clean) =>
        TryParse(raw, out TransportSignalKind parsed) ? parsed : fallback;
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="TransportSignalKind"/> as a flat snake_case string.</summary>
public sealed class TransportSignalKindJsonConverter : CanonicalBrandJsonConverter<TransportSignalKind>
{
    /// <inheritdoc />
    protected override TransportSignalKind ParseFromJson(PlainString raw) =>
        TransportSignalKindExtensions.TryParse(raw, out TransportSignalKind parsed)
            ? parsed
            : throw new JsonException($"Invalid TransportSignalKind '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(TransportSignalKind value) => value.ToWire();
}

/// <summary>
/// Closed per-rung witness outcome inside <c>TransportAuditTrail</c>.
/// </summary>
[JsonConverter(typeof(RungOutcomeKindJsonConverter))]
public enum RungOutcomeKind
{
    /// <summary>The rung produced the winning response.</summary>
    Won,

    /// <summary>The rung failed transiently and will be retried.</summary>
    Retried,

    /// <summary>The rung failed and the ladder escalated to the next tier.</summary>
    Escalated,

    /// <summary>The rung was skipped because a budget guard denied it.</summary>
    SkippedBudget,

    /// <summary>The rung was skipped because the plugin/engine is unavailable.</summary>
    SkippedUnavailable,

    /// <summary>The rung aborted the ladder terminally.</summary>
    AbortedTerminal,
}

/// <summary>Snake-case wire conversions for <see cref="RungOutcomeKind"/>.</summary>
public static class RungOutcomeKindExtensions
{
    /// <summary>Returns the canonical lowercase snake_case wire string.</summary>
    public static LowercaseString ToWire(this RungOutcomeKind kind) => kind switch
    {
        RungOutcomeKind.Won => LowercaseString.FromNormalized(PlainString.From("won")),
        RungOutcomeKind.Retried => LowercaseString.FromNormalized(PlainString.From("retried")),
        RungOutcomeKind.Escalated => LowercaseString.FromNormalized(PlainString.From("escalated")),
        RungOutcomeKind.SkippedBudget => LowercaseString.FromNormalized(PlainString.From("skipped_budget")),
        RungOutcomeKind.SkippedUnavailable => LowercaseString.FromNormalized(PlainString.From("skipped_unavailable")),
        RungOutcomeKind.AbortedTerminal => LowercaseString.FromNormalized(PlainString.From("aborted_terminal")),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown RungOutcomeKind value."),
    };

    /// <summary>Attempts to parse a snake_case wire string into <see cref="RungOutcomeKind"/>.</summary>
    public static bool TryParse(PlainString raw, out RungOutcomeKind kind)
    {
        if (!LowercaseString.TryFromNormalized(raw.Trim(), out LowercaseString lowered))
        {
            kind = default;
            return false;
        }

        switch (lowered.Value)
        {
            case "won": kind = RungOutcomeKind.Won; return true;
            case "retried": kind = RungOutcomeKind.Retried; return true;
            case "escalated": kind = RungOutcomeKind.Escalated; return true;
            case "skipped_budget": kind = RungOutcomeKind.SkippedBudget; return true;
            case "skipped_unavailable": kind = RungOutcomeKind.SkippedUnavailable; return true;
            case "aborted_terminal": kind = RungOutcomeKind.AbortedTerminal; return true;
            default: kind = default; return false;
        }
    }
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="RungOutcomeKind"/> as a flat snake_case string.</summary>
public sealed class RungOutcomeKindJsonConverter : CanonicalBrandJsonConverter<RungOutcomeKind>
{
    /// <inheritdoc />
    protected override RungOutcomeKind ParseFromJson(PlainString raw) =>
        RungOutcomeKindExtensions.TryParse(raw, out RungOutcomeKind parsed)
            ? parsed
            : throw new JsonException($"Invalid RungOutcomeKind '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(RungOutcomeKind value) => value.ToWire();
}

/// <summary>
/// Closed reason a persisted <c>source_transport_state</c> row transitioned tiers.
/// </summary>
[JsonConverter(typeof(TransportTransitionReasonJsonConverter))]
public enum TransportTransitionReason
{
    /// <summary>First observation — state row created at <c>requests</c>.</summary>
    Initial,

    /// <summary>A clean <c>Requests</c> probe succeeded — de-escalated from <c>cffi</c>.</summary>
    CleanWin,

    /// <summary>TLS/WAF block escalated <c>requests</c> → <c>cffi</c>.</summary>
    TlsBlock,

    /// <summary>Consecutive 403 blocks reached <c>EscalationThreshold</c>.</summary>
    ConsecutiveBlocks,

    /// <summary><c>next_probe_at_utc</c> elapsed — single <c>requests</c> probe emitted.</summary>
    ProbeDue,

    /// <summary>Operator reset via Admin <c>:resetLadder</c>.</summary>
    ManualReset,
}

/// <summary>Snake-case wire conversions for <see cref="TransportTransitionReason"/>.</summary>
public static class TransportTransitionReasonExtensions
{
    /// <summary>Returns the canonical lowercase snake_case wire string.</summary>
    public static LowercaseString ToWire(this TransportTransitionReason reason) => reason switch
    {
        TransportTransitionReason.Initial => LowercaseString.FromNormalized(PlainString.From("initial")),
        TransportTransitionReason.CleanWin => LowercaseString.FromNormalized(PlainString.From("clean_win")),
        TransportTransitionReason.TlsBlock => LowercaseString.FromNormalized(PlainString.From("tls_block")),
        TransportTransitionReason.ConsecutiveBlocks => LowercaseString.FromNormalized(PlainString.From("consecutive_blocks")),
        TransportTransitionReason.ProbeDue => LowercaseString.FromNormalized(PlainString.From("probe_due")),
        TransportTransitionReason.ManualReset => LowercaseString.FromNormalized(PlainString.From("manual_reset")),
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "Unknown TransportTransitionReason value."),
    };

    /// <summary>Attempts to parse a snake_case wire string into <see cref="TransportTransitionReason"/>.</summary>
    public static bool TryParse(PlainString raw, out TransportTransitionReason reason)
    {
        if (!LowercaseString.TryFromNormalized(raw.Trim(), out LowercaseString lowered))
        {
            reason = default;
            return false;
        }

        switch (lowered.Value)
        {
            case "initial": reason = TransportTransitionReason.Initial; return true;
            case "clean_win": reason = TransportTransitionReason.CleanWin; return true;
            case "tls_block": reason = TransportTransitionReason.TlsBlock; return true;
            case "consecutive_blocks": reason = TransportTransitionReason.ConsecutiveBlocks; return true;
            case "probe_due": reason = TransportTransitionReason.ProbeDue; return true;
            case "manual_reset": reason = TransportTransitionReason.ManualReset; return true;
            default: reason = default; return false;
        }
    }
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="TransportTransitionReason"/> as a flat snake_case string.</summary>
public sealed class TransportTransitionReasonJsonConverter : CanonicalBrandJsonConverter<TransportTransitionReason>
{
    /// <inheritdoc />
    protected override TransportTransitionReason ParseFromJson(PlainString raw) =>
        TransportTransitionReasonExtensions.TryParse(raw, out TransportTransitionReason parsed)
            ? parsed
            : throw new JsonException($"Invalid TransportTransitionReason '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(TransportTransitionReason value) => value.ToWire();
}

/// <summary>
/// Tier 2 validated impersonation profile key (<c>^[a-z0-9][a-z0-9_]*$</c>) naming a
/// TLS/H2 fingerprint the <c>ICffiHttpEngine</c> adapter maps to a concrete profile.
/// </summary>
[JsonConverter(typeof(ImpersonationProfileJsonConverter))]
public readonly partial record struct ImpersonationProfile
{
    [GeneratedRegex(@"^[a-z0-9][a-z0-9_]*$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("impersonation profile"));
    private readonly LowercaseString _primitive;

    private ImpersonationProfile(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Latest stable Chrome impersonation profile.</summary>
    public static ImpersonationProfile ChromeLatest { get; } =
        new(LowercaseString.FromNormalized(PlainString.From("chrome_latest")));

    /// <summary>Chrome 131 impersonation profile.</summary>
    public static ImpersonationProfile Chrome131 { get; } =
        new(LowercaseString.FromNormalized(PlainString.From("chrome_131")));

    /// <summary>Safari on iOS impersonation profile.</summary>
    public static ImpersonationProfile SafariIos { get; } =
        new(LowercaseString.FromNormalized(PlainString.From("safari_ios")));

    /// <summary>Creates a validated <see cref="ImpersonationProfile"/> from <paramref name="input"/>.</summary>
    public static ImpersonationProfile From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into an <see cref="ImpersonationProfile"/>.</summary>
    public static bool TryFrom(PlainString input, out ImpersonationProfile profile)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            profile = default;
            return false;
        }

        profile = new ImpersonationProfile(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="ImpersonationProfile"/>.</summary>
public sealed class ImpersonationProfileJsonConverter : CanonicalBrandJsonConverter<ImpersonationProfile>
{
    /// <inheritdoc />
    protected override ImpersonationProfile ParseFromJson(PlainString raw) => ImpersonationProfile.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(ImpersonationProfile value) => value.AsPlain();
}

/// <summary>
/// Tier 2 branded custom transport plugin key (<c>^[a-z0-9_.-]{3,64}$</c>, UTF-8 NFC),
/// built on Tier 1 <see cref="LowercaseString"/>.
/// </summary>
[JsonConverter(typeof(TransportPluginKeyJsonConverter))]
public readonly partial record struct TransportPluginKey
{
    [GeneratedRegex(@"^[a-z0-9_.-]{3,64}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("transport plugin key"));
    private readonly LowercaseString _primitive;

    private TransportPluginKey(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="TransportPluginKey"/> from <paramref name="input"/>.</summary>
    public static TransportPluginKey From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="TransportPluginKey"/>.</summary>
    public static bool TryFrom(PlainString input, out TransportPluginKey key)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            key = default;
            return false;
        }

        key = new TransportPluginKey(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="TransportPluginKey"/>.</summary>
public sealed class TransportPluginKeyJsonConverter : CanonicalBrandJsonConverter<TransportPluginKey>
{
    /// <inheritdoc />
    protected override TransportPluginKey ParseFromJson(PlainString raw) => TransportPluginKey.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(TransportPluginKey value) => value.AsPlain();
}

/// <summary>
/// Tier 2 branded immutable ladder audit rule identifier (<c>^[a-z0-9_.-]{3,64}$</c>) —
/// names like <c>sec.approved_uri</c>, <c>escalate.tls_or_waf</c>, <c>win.clean</c>.
/// </summary>
[JsonConverter(typeof(LadderRuleIdJsonConverter))]
public readonly partial record struct LadderRuleId
{
    [GeneratedRegex(@"^[a-z0-9_.-]{3,64}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex KeyPattern();

    private static readonly NonEmptyString BrandLabel = NonEmptyString.From(PlainString.From("ladder rule id"));
    private readonly LowercaseString _primitive;

    private LadderRuleId(LowercaseString primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="LowercaseString"/> primitive.</summary>
    public LowercaseString Primitive => _primitive;

    /// <summary>Converts to a Tier 1 <see cref="PlainString"/> for boundary output.</summary>
    public PlainString AsPlain() => _primitive;

    /// <summary>Creates a validated <see cref="LadderRuleId"/> from <paramref name="input"/>.</summary>
    public static LadderRuleId From(PlainString input) =>
        new(BrandCreationHelper.ParseLowercasePattern(input, KeyPattern(), BrandLabel));

    /// <summary>Attempts to parse and normalize <paramref name="input"/> into a <see cref="LadderRuleId"/>.</summary>
    public static bool TryFrom(PlainString input, out LadderRuleId id)
    {
        if (!BrandCreationHelper.TryParseLowercasePattern(input, KeyPattern(), out LowercaseString parsed))
        {
            id = default;
            return false;
        }

        id = new LadderRuleId(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="LadderRuleId"/>.</summary>
public sealed class LadderRuleIdJsonConverter : CanonicalBrandJsonConverter<LadderRuleId>
{
    /// <inheritdoc />
    protected override LadderRuleId ParseFromJson(PlainString raw) => LadderRuleId.From(raw);

    /// <inheritdoc />
    protected override PlainString ToWire(LadderRuleId value) => value.AsPlain();
}

/// <summary>Tier 2 positive per-rung transport cost unit built on <see cref="PositiveInt"/> (<c>Requests</c>=1, <c>Cffi</c>=3).</summary>
[JsonConverter(typeof(TransportCostUnitsJsonConverter))]
public readonly record struct TransportCostUnits
{
    private readonly PositiveInt _primitive;
    private TransportCostUnits(PositiveInt primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="PositiveInt"/> primitive.</summary>
    public PositiveInt Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainInt"/>.</summary>
    public static TransportCostUnits From(PlainInt input) => new(PositiveInt.From(input));

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="TransportCostUnits"/> as a JSON integer.</summary>
public sealed class TransportCostUnitsJsonConverter : JsonConverter<TransportCostUnits>
{
    /// <inheritdoc />
    public override TransportCostUnits Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        TransportCostUnits.From(PlainInt.From(reader.GetInt32()));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, TransportCostUnits value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Primitive.Value);
}

/// <summary>
/// Tier 2 non-negative accumulated transport cost spent across a ladder run, built on
/// <see cref="NonNegativeInt"/>. Distinct from <see cref="TransportCostUnits"/> (which is
/// strictly positive per rung) so zero-attempt exhaustion (e.g. <c>TR-004</c>) represents
/// zero spent cost cleanly without throwing.
/// </summary>
[JsonConverter(typeof(SpentTransportCostJsonConverter))]
public readonly record struct SpentTransportCost
{
    private readonly NonNegativeInt _primitive;
    private SpentTransportCost(NonNegativeInt primitive) => _primitive = primitive;

    /// <summary>Zero spent transport cost (no rung dispatched).</summary>
    public static SpentTransportCost Zero { get; } = new(NonNegativeInt.Zero);

    /// <summary>Underlying Tier 1 <see cref="NonNegativeInt"/> primitive.</summary>
    public NonNegativeInt Primitive => _primitive;

    /// <summary>Creation point from <see cref="PlainInt"/>.</summary>
    public static SpentTransportCost From(PlainInt input) => new(NonNegativeInt.From(input));

    /// <summary>Attempts to create a <see cref="SpentTransportCost"/> from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainInt input, out SpentTransportCost cost)
    {
        if (!NonNegativeInt.TryFrom(input, out NonNegativeInt parsed))
        {
            cost = default;
            return false;
        }

        cost = new SpentTransportCost(parsed);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="SpentTransportCost"/> as a JSON integer.</summary>
public sealed class SpentTransportCostJsonConverter : JsonConverter<SpentTransportCost>
{
    /// <inheritdoc />
    public override SpentTransportCost Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        SpentTransportCost.From(PlainInt.From(reader.GetInt32()));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, SpentTransportCost value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Primitive.Value);
}

/// <summary>
/// Tier 2 bounded sliced deadline budget in milliseconds (<c>[100, 120000]</c>) built on
/// <see cref="PositiveInt"/> — prevents <c>N × timeout</c> stacking across rungs.
/// </summary>
[JsonConverter(typeof(DeadlineBudgetMsJsonConverter))]
public readonly record struct DeadlineBudgetMs
{
    private const int MinimumValue = 100;

    /// <summary>Maximum allowed budget (120 s).</summary>
    private const int MaximumValue = 120_000;

    private readonly PositiveInt _primitive;
    private DeadlineBudgetMs(PositiveInt primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="PositiveInt"/> primitive.</summary>
    public PositiveInt Primitive => _primitive;

    /// <summary>Creates a validated <see cref="DeadlineBudgetMs"/> from <paramref name="input"/>.</summary>
    public static DeadlineBudgetMs From(PlainInt input)
    {
        var value = PositiveInt.From(input).Value;
        if (value < MinimumValue || value > MaximumValue)
        {
            throw new ArgumentOutOfRangeException(nameof(input), value, $"Deadline budget must be within [{MinimumValue}, {MaximumValue}] ms.");
        }

        return new DeadlineBudgetMs(PositiveInt.From(input));
    }

    /// <summary>Attempts to create a <see cref="DeadlineBudgetMs"/> from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainInt input, out DeadlineBudgetMs budget)
    {
        var value = input.Value;
        if (value < MinimumValue || value > MaximumValue)
        {
            budget = default;
            return false;
        }

        budget = new DeadlineBudgetMs(PositiveInt.From(input));
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="DeadlineBudgetMs"/> as a JSON integer.</summary>
public sealed class DeadlineBudgetMsJsonConverter : JsonConverter<DeadlineBudgetMs>
{
    /// <inheritdoc />
    public override DeadlineBudgetMs Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        DeadlineBudgetMs.From(PlainInt.From(reader.GetInt32()));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, DeadlineBudgetMs value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Primitive.Value);
}

/// <summary>
/// Tier 2 bounded consecutive-block escalation threshold (<c>[1, 10]</c>) built on
/// <see cref="PositiveInt"/>.
/// </summary>
[JsonConverter(typeof(EscalationThresholdJsonConverter))]
public readonly record struct EscalationThreshold
{
    private const int MinimumValue = 1;

    /// <summary>Maximum allowed threshold (10).</summary>
    private const int MaximumValue = 10;

    private readonly PositiveInt _primitive;
    private EscalationThreshold(PositiveInt primitive) => _primitive = primitive;

    /// <summary>Underlying Tier 1 <see cref="PositiveInt"/> primitive.</summary>
    public PositiveInt Primitive => _primitive;

    /// <summary>Creates a validated <see cref="EscalationThreshold"/> from <paramref name="input"/>.</summary>
    public static EscalationThreshold From(PlainInt input)
    {
        var value = PositiveInt.From(input).Value;
        if (value < MinimumValue || value > MaximumValue)
        {
            throw new ArgumentOutOfRangeException(nameof(input), value, $"Escalation threshold must be within [{MinimumValue}, {MaximumValue}].");
        }

        return new EscalationThreshold(PositiveInt.From(input));
    }

    /// <summary>Attempts to create an <see cref="EscalationThreshold"/> from <paramref name="input"/>.</summary>
    public static bool TryFrom(PlainInt input, out EscalationThreshold threshold)
    {
        var value = input.Value;
        if (value < MinimumValue || value > MaximumValue)
        {
            threshold = default;
            return false;
        }

        threshold = new EscalationThreshold(PositiveInt.From(input));
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => _primitive.ToString();
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="EscalationThreshold"/> as a JSON integer.</summary>
public sealed class EscalationThresholdJsonConverter : JsonConverter<EscalationThreshold>
{
    /// <inheritdoc />
    public override EscalationThreshold Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        EscalationThreshold.From(PlainInt.From(reader.GetInt32()));

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, EscalationThreshold value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Primitive.Value);
}

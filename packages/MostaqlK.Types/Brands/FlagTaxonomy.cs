using System.Text.Json;
using System.Text.Json.Serialization;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Types.Brands;

/// <summary>
/// Release channel a flag evaluation or targeting rule applies to. Mirrors the
/// build-channel axis (<c>stable</c>/<c>canary</c>) stamped by
/// <c>ChannelIdentity</c>; kept as a closed enum so flag targeting never parses
/// raw strings.
/// </summary>
[JsonConverter(typeof(ReleaseChannelJsonConverter))]
public enum ReleaseChannel
{
    /// <summary>Stable channel — the default production track.</summary>
    Stable = 0,

    /// <summary>Canary channel — early-access track with isolated identities.</summary>
    Canary = 1,
}

/// <summary>Wire and storage conversions for <see cref="ReleaseChannel"/>.</summary>
public static class ReleaseChannelExtensions
{
    /// <summary>Returns the canonical lowercase wire identifier.</summary>
    public static LowercaseString ToWire(this ReleaseChannel channel) => channel switch
    {
        ReleaseChannel.Stable => LowercaseString.FromNormalized(PlainString.From("stable")),
        ReleaseChannel.Canary => LowercaseString.FromNormalized(PlainString.From("canary")),
        _ => throw new ArgumentOutOfRangeException(nameof(channel), channel, "Unknown ReleaseChannel value."),
    };

    /// <summary>Attempts to parse a wire name into <see cref="ReleaseChannel"/>.</summary>
    public static bool TryParse(PlainString raw, out ReleaseChannel channel) =>
        EnumPrimitives.TryParse(raw, out channel);

    /// <summary>Parses <paramref name="raw"/> or returns <paramref name="fallback"/>.</summary>
    public static ReleaseChannel ParseOrDefault(PlainString raw, ReleaseChannel fallback = ReleaseChannel.Stable) =>
        EnumPrimitives.TryParseOrDefault(raw, fallback);
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="ReleaseChannel"/> as its wire name.</summary>
public sealed class ReleaseChannelJsonConverter : CanonicalBrandJsonConverter<ReleaseChannel>
{
    /// <inheritdoc />
    protected override ReleaseChannel ParseFromJson(PlainString raw) =>
        ReleaseChannelExtensions.TryParse(raw, out ReleaseChannel parsed)
            ? parsed
            : throw new JsonException($"Invalid ReleaseChannel '{raw}'.");

    /// <summary>Parses <paramref name="raw"/> or returns <paramref name="fallback"/>.</summary>
    protected override PlainString ToWire(ReleaseChannel value) => value.ToWire();
}

/// <summary>
/// Closed flag taxonomy. The type answers <em>why the flag exists</em> and fixes
/// the key prefix and safe-default posture; see the scale-tier naming contract
/// <c>&lt;type&gt;.&lt;domain&gt;.&lt;sub_feature&gt;.&lt;scope&gt;</c>.
/// </summary>
[JsonConverter(typeof(FlagTypeJsonConverter))]
public enum FlagType
{
    /// <summary>Kill switch / module gate — long-lived, safe default ON.</summary>
    Ops = 0,

    /// <summary>Gradual rollout — short-lived, safe default OFF, cleanup ticket required.</summary>
    Release = 1,

    /// <summary>A/B or multivariate experiment — very short-lived, safe default OFF (control).</summary>
    Experiment = 2,

    /// <summary>Entitlement/permission — permanent, safe default OFF (deny), lives near RBAC.</summary>
    Permission = 3,
}

/// <summary>Wire, key-prefix, and storage conversions for <see cref="FlagType"/>.</summary>
public static class FlagTypeExtensions
{
    /// <summary>Returns the two-to-three-letter key prefix (<c>ops</c>/<c>rel</c>/<c>exp</c>/<c>perm</c>).</summary>
    public static LowercaseString ToKeyPrefix(this FlagType type) => type switch
    {
        FlagType.Ops => LowercaseString.FromNormalized(PlainString.From("ops")),
        FlagType.Release => LowercaseString.FromNormalized(PlainString.From("rel")),
        FlagType.Experiment => LowercaseString.FromNormalized(PlainString.From("exp")),
        FlagType.Permission => LowercaseString.FromNormalized(PlainString.From("perm")),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown FlagType value."),
    };

    /// <summary>Returns the storage name used by the <c>ff_definitions.type</c> CHECK constraint.</summary>
    public static LowercaseString ToStorageName(this FlagType type) => type switch
    {
        FlagType.Ops => LowercaseString.FromNormalized(PlainString.From("ops")),
        FlagType.Release => LowercaseString.FromNormalized(PlainString.From("release")),
        FlagType.Experiment => LowercaseString.FromNormalized(PlainString.From("experiment")),
        FlagType.Permission => LowercaseString.FromNormalized(PlainString.From("permission")),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown FlagType value."),
    };

    /// <summary>Attempts to parse a storage name, key prefix, or enum name into <see cref="FlagType"/>.</summary>
    public static bool TryParse(PlainString raw, out FlagType type)
    {
        if (!LowercaseString.TryFromNormalized(raw.Trim(), out LowercaseString lowered))
        {
            type = default;
            return false;
        }

        switch (lowered.Value)
        {
            case "ops":
                type = FlagType.Ops;
                return true;
            case "release":
            case "rel":
                type = FlagType.Release;
                return true;
            case "experiment":
            case "exp":
                type = FlagType.Experiment;
                return true;
            case "permission":
            case "perm":
                type = FlagType.Permission;
                return true;
            default:
                return EnumPrimitives.TryParse(raw, out type);
        }
    }

    /// <summary>Parses <paramref name="raw"/> or returns <paramref name="fallback"/>.</summary>
    public static FlagType ParseOrDefault(PlainString raw, FlagType fallback = FlagType.Ops) =>
        TryParse(raw, out FlagType parsed) ? parsed : fallback;
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FlagType"/> as its storage name.</summary>
public sealed class FlagTypeJsonConverter : CanonicalBrandJsonConverter<FlagType>
{
    /// <inheritdoc />
    protected override FlagType ParseFromJson(PlainString raw) =>
        FlagTypeExtensions.TryParse(raw, out FlagType parsed)
            ? parsed
            : throw new JsonException($"Invalid FlagType '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(FlagType value) => value.ToStorageName();
}

/// <summary>
/// Enforcement posture of a flag. <see cref="SoftGate"/> flags degrade to their
/// safe default on provider failure; <see cref="HardOff"/> flags have had their
/// entry points cut in code and only a dormant re-enable path remains.
/// </summary>
[JsonConverter(typeof(FlagModeJsonConverter))]
public enum FlagMode
{
    /// <summary>Runtime-evaluated gate; provider failure falls back to the safe default.</summary>
    SoftGate = 0,

    /// <summary>Code-closed feature; entry points removed, reopen per dossier.</summary>
    HardOff = 1,
}

/// <summary>Wire conversions for <see cref="FlagMode"/>.</summary>
public static class FlagModeExtensions
{
    /// <summary>Returns the canonical snake_case wire identifier.</summary>
    public static LowercaseString ToWire(this FlagMode mode) => mode switch
    {
        FlagMode.SoftGate => LowercaseString.FromNormalized(PlainString.From("soft_gate")),
        FlagMode.HardOff => LowercaseString.FromNormalized(PlainString.From("hard_off")),
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown FlagMode value."),
    };

    /// <summary>Attempts to parse a snake_case wire name or enum name into <see cref="FlagMode"/>.</summary>
    public static bool TryParse(PlainString raw, out FlagMode mode)
    {
        if (!LowercaseString.TryFromNormalized(raw.Trim(), out LowercaseString lowered))
        {
            mode = default;
            return false;
        }

        switch (lowered.Value)
        {
            case "soft_gate":
                mode = FlagMode.SoftGate;
                return true;
            case "hard_off":
                mode = FlagMode.HardOff;
                return true;
            default:
                return EnumPrimitives.TryParse(raw, out mode);
        }
    }

    /// <summary>Parses <paramref name="raw"/> or returns <paramref name="fallback"/>.</summary>
    public static FlagMode ParseOrDefault(PlainString raw, FlagMode fallback = FlagMode.SoftGate) =>
        TryParse(raw, out FlagMode parsed) ? parsed : fallback;
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FlagMode"/> as its wire name.</summary>
public sealed class FlagModeJsonConverter : CanonicalBrandJsonConverter<FlagMode>
{
    /// <inheritdoc />
    protected override FlagMode ParseFromJson(PlainString raw) =>
        FlagModeExtensions.TryParse(raw, out FlagMode parsed)
            ? parsed
            : throw new JsonException($"Invalid FlagMode '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(FlagMode value) => value.ToWire();
}

/// <summary>
/// Lifecycle status of a flag definition. <see cref="Draft"/> and unreleased
/// <see cref="Release"/>/<see cref="Experiment"/> flags are never delivered to
/// consumer endpoints; <see cref="Retired"/> keys are tombstoned, never reused.
/// </summary>
[JsonConverter(typeof(FlagStatusJsonConverter))]
public enum FlagStatus
{
    /// <summary>Defined but not yet live; excluded from consumer delivery.</summary>
    Draft = 0,

    /// <summary>Gradual rollout in progress.</summary>
    RollingOut = 1,

    /// <summary>Fully enabled.</summary>
    On = 2,

    /// <summary>Fully disabled but still live (kill switch at rest).</summary>
    Off = 3,

    /// <summary>Removed from evaluation; key reserved forever against reuse.</summary>
    Retired = 4,
}

/// <summary>Wire conversions for <see cref="FlagStatus"/>.</summary>
public static class FlagStatusExtensions
{
    /// <summary>Returns the canonical snake_case wire/storage identifier.</summary>
    public static LowercaseString ToWire(this FlagStatus status) => status switch
    {
        FlagStatus.Draft => LowercaseString.FromNormalized(PlainString.From("draft")),
        FlagStatus.RollingOut => LowercaseString.FromNormalized(PlainString.From("rolling_out")),
        FlagStatus.On => LowercaseString.FromNormalized(PlainString.From("on")),
        FlagStatus.Off => LowercaseString.FromNormalized(PlainString.From("off")),
        FlagStatus.Retired => LowercaseString.FromNormalized(PlainString.From("retired")),
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "Unknown FlagStatus value."),
    };

    /// <summary>Attempts to parse a snake_case wire name or enum name into <see cref="FlagStatus"/>.</summary>
    public static bool TryParse(PlainString raw, out FlagStatus status)
    {
        if (!LowercaseString.TryFromNormalized(raw.Trim(), out LowercaseString lowered))
        {
            status = default;
            return false;
        }

        switch (lowered.Value)
        {
            case "draft":
                status = FlagStatus.Draft;
                return true;
            case "rolling_out":
                status = FlagStatus.RollingOut;
                return true;
            case "on":
                status = FlagStatus.On;
                return true;
            case "off":
                status = FlagStatus.Off;
                return true;
            case "retired":
                status = FlagStatus.Retired;
                return true;
            default:
                return EnumPrimitives.TryParse(raw, out status);
        }
    }

    /// <summary>Parses <paramref name="raw"/> or returns <paramref name="fallback"/>.</summary>
    public static FlagStatus ParseOrDefault(PlainString raw, FlagStatus fallback = FlagStatus.Draft) =>
        TryParse(raw, out FlagStatus parsed) ? parsed : fallback;
}

/// <summary><see cref="JsonConverter{T}"/> serializing <see cref="FlagStatus"/> as its wire name.</summary>
public sealed class FlagStatusJsonConverter : CanonicalBrandJsonConverter<FlagStatus>
{
    /// <inheritdoc />
    protected override FlagStatus ParseFromJson(PlainString raw) =>
        FlagStatusExtensions.TryParse(raw, out FlagStatus parsed)
            ? parsed
            : throw new JsonException($"Invalid FlagStatus '{raw}'.");

    /// <inheritdoc />
    protected override PlainString ToWire(FlagStatus value) => value.ToWire();
}

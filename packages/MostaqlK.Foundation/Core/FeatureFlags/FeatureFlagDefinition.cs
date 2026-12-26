using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.FeatureFlags;

/// <summary>
/// Immutable metadata for one registered flag — the functional-core counterpart
/// of a <c>ff_definitions</c> row. Catalogs in owning tiers/apps construct these;
/// the engine never mutates them.
/// </summary>
/// <param name="Key">Canonical scale-tier key (<c>&lt;type&gt;.&lt;domain&gt;...&lt;/c>).</param>
/// <param name="Type">Why the flag exists; fixes key prefix and safe-default posture.</param>
/// <param name="Mode">Soft-gate vs hard-off enforcement posture.</param>
/// <param name="Status">Lifecycle status; draft/unreleased flags are never delivered to consumers.</param>
/// <param name="Parent">Ancestor flag key forming the prerequisite ceiling; <see langword="null"/> for roots.</param>
/// <param name="Owner">Owning team/app.</param>
/// <param name="SafeDefault">Value used when every source fails or is absent.</param>
/// <param name="ReviewBy">ISO-8601 date (<c>yyyy-MM-dd</c>) by which the flag must be revisited.</param>
/// <param name="CleanupTicket">Required for <see cref="FlagType.Release"/>/<see cref="FlagType.Experiment"/>.</param>
/// <param name="Description">One-line feature description (never a ticket or person name).</param>
public sealed record FeatureFlagDefinition(
    FeatureFlagKey Key,
    FlagType Type,
    FlagMode Mode,
    FlagStatus Status,
    FeatureFlagKey? Parent,
    NonEmptyString Owner,
    PlainBool SafeDefault,
    PlainString? ReviewBy = null,
    NonEmptyString? CleanupTicket = null,
    NonEmptyString? Description = null);

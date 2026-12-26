using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Access;

/// <summary>One soul's recorded step inside an <see cref="AccessAuditTrail"/>.</summary>
/// <param name="Soul">Identifying soul id.</param>
/// <param name="Tier">Tier rank the soul evaluated at.</param>
/// <param name="Outcome">Wire outcome tag: <c>pass</c>, <c>pass_with_caveat</c>, or <c>decide</c>.</param>
/// <param name="Detail">Optional human/machine detail (verdict kind or caveat text).</param>
public sealed record AccessSoulTrace(
    AccessSoulId Soul,
    AccessTierRank Tier,
    NonEmptyString Outcome,
    NonEmptyString? Detail = null);

/// <summary>A non-fatal capability caveat collected when a soul passes with degraded support.</summary>
/// <param name="Soul">Soul that produced the caveat.</param>
/// <param name="Message">Human-readable caveat (already localized upstream when applicable).</param>
public sealed record AccessCaveat(AccessSoulId Soul, NonEmptyString Message);

/// <summary>
/// Ordered record of every soul step taken during one evaluation — the audit
/// trail carried by <c>Allowed</c>/<c>Degraded</c> verdicts and embedded in
/// denial verdicts for operator forensics.
/// </summary>
/// <param name="Steps">Steps in evaluation order (ascending tier).</param>
/// <param name="Caveats">Caveats collected from <c>PassWithCaveat</c> steps.</param>
public sealed record AccessAuditTrail(
    IReadOnlyList<AccessSoulTrace> Steps,
    IReadOnlyList<AccessCaveat> Caveats)
{
    /// <summary>Empty trail for evaluations that never ran (defensive default).</summary>
    public static AccessAuditTrail Empty { get; } = new([], []);
}

using MostaqlK.Types.Brands;

namespace MostaqlK.Core.Access;

/// <summary>
/// One independent authority in the access ladder. Implementations are pure:
/// synchronous, zero I/O, zero clocks, zero exceptions for business denials —
/// all inputs arrive via <see cref="AccessContext"/>. Each soul answers one
/// question at its fixed tier; the pipeline owns ordering and short-circuiting.
/// </summary>
public interface IAccessSoul
{
    /// <summary>Stable soul identifier for registration validation and audit trails.</summary>
    public AccessSoulId Id { get; }

    /// <summary>Fixed tier rank — lower wins; unique across the pipeline.</summary>
    public AccessTierRank Tier { get; }

    /// <summary>Evaluates this soul against <paramref name="context"/>.</summary>
    public SoulStepOutcome Evaluate(AccessContext context);
}

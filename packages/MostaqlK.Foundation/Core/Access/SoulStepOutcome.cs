using Dunet;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Access;

/// <summary>
/// One soul's contribution to a pipeline evaluation. <c>Pass</c> and
/// <c>PassWithCaveat</c> let the ladder continue; <c>Decide</c> short-circuits
/// with a terminal verdict (denials) — souls never throw for business denials.
/// </summary>
[Union]
public abstract partial record SoulStepOutcome
{
    /// <summary>Soul passes cleanly; evaluation continues.</summary>
    public static SoulStepOutcome Pass { get; } = new SoulPass();

    /// <summary>Soul passes with a non-fatal caveat; evaluation continues and the caveat is recorded.</summary>
    public static SoulStepOutcome PassWithCaveat(AccessSoulId soul, NonEmptyString message) =>
        new SoulPassWithCaveat(soul, message);

    /// <summary>Soul decides the evaluation; remaining souls are skipped.</summary>
    public static SoulStepOutcome Decide(AccessVerdict verdict) => new SoulDecide(verdict);

    /// <summary>Clean pass — no caveat, evaluation continues.</summary>
    public partial record SoulPass();

    /// <summary>Pass with caveat — evaluation continues; caveat surfaces on <c>Degraded</c>.</summary>
    /// <param name="Soul">Soul that produced the caveat.</param>
    /// <param name="Message">Caveat text.</param>
    public partial record SoulPassWithCaveat(AccessSoulId Soul, NonEmptyString Message);

    /// <summary>Terminal decision — the verdict ends the ladder.</summary>
    /// <param name="Verdict">The terminal access verdict.</param>
    public partial record SoulDecide(AccessVerdict Verdict);
}

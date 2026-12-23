namespace MostaqlK.Telegram.Core;

/// <summary>
/// Bugfree Rule #7 notation table for alert rendering: three wire profiles with fixed
/// budgets. <see cref="StandardCard"/> is the single-project alert, <see cref="CompactAlert"/>
/// the minimal fallback when budget pressure demands it, <see cref="DigestItem"/> one row of a
/// batched digest (header carries the count, items stay one line + link).
/// </summary>
public enum TelegramMessageProfile
{
    StandardCard,
    CompactAlert,
    DigestItem,
}

/// <summary>Per-field /fc support level — computed by the caller via CapabilityEvaluator.</summary>
public enum FieldSupport
{
    /// <summary>Render the value; a listing omission renders the Bugfree "—" placeholder.</summary>
    Full,

    /// <summary>Render with a caveat marker (the source reports the field unreliably).</summary>
    Partial,

    /// <summary>Omit the line entirely — never render "0" or "—" for an unsupported field.</summary>
    Unavailable,
}

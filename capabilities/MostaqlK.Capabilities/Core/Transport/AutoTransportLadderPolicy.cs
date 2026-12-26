using MostaqlK.Core;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.Types.Shapes;

namespace MostaqlK.Core.Transport;

/// <summary>
/// Persisted per-source ladder position mirrored from <c>runtime.transport_state</c> /
/// <c>source_transport_state</c> (schema owned by <c>TransportStateSchemaModule</c>). Pure input —
/// the Runtime store reads the row, this policy never touches SQLite.
/// </summary>
public sealed record PersistedTransportLadderState(
    EffectiveTransportTier ActiveTier,
    UtcInstant? NextProbeAtUtc);

/// <summary>Which concrete rung the start policy selected for this attempt.</summary>
public enum AutoStartKind
{
    /// <summary>Run the <c>Requests</c> rung.</summary>
    Requests,

    /// <summary>Run the <c>Cffi</c> rung (persisted active tier, probe not yet due).</summary>
    Cffi,

    /// <summary>Run exactly one <c>Requests</c> probe; a clean result de-escalates back to <c>Requests</c>.</summary>
    RequestsProbe,

    /// <summary>Run the source-declared <c>Custom</c> plugin rung.</summary>
    Custom,
}

/// <summary>
/// Outcome of <see cref="AutoTransportLadderPolicy.DecideStart"/>: the selected rung, whether this
/// attempt is the single scheduled probe, whether <c>Auto</c> degraded to <c>Requests</c>-only
/// because <c>ICffiHttpEngine</c> is unavailable (caller emits <c>TR-003</c>), and the ladder rule
/// that decided it.
/// </summary>
public sealed record AutoStartDecision(
    AutoStartKind Kind,
    EffectiveTransportTier Tier,
    PlainBool IsProbe,
    PlainBool CffiDegraded,
    LadderRuleId RuleId);

/// <summary>
/// Pure start-of-ladder policy: resolves the declared <see cref="TransportRequirement"/> plus
/// persisted hysteresis into the concrete <see cref="EffectiveTransportTier"/> the dispatch
/// matrix may run. Zero I/O, zero clocks — <paramref name="now"/> is supplied by the interpret
/// boundary.
/// </summary>
public static class AutoTransportLadderPolicy
{
    /// <summary>
    /// Resolves the starting rung for <paramref name="requirement"/>.
    /// Fixed tiers pass through (<c>Custom</c> included — plugin resolution is the dispatch
    /// matrix's job, not this policy's). <c>Cffi</c> mandatory without an engine is
    /// <c>TR-004</c> (<see cref="Result{T}.Err"/>). <c>Auto</c> without an engine degrades to
    /// <c>Requests</c>-only (<see cref="AutoStartDecision.CffiDegraded"/> → caller warns TR-003);
    /// with an engine it honours persisted hysteresis: stay on <c>Cffi</c> until
    /// <c>next_probe_at_utc</c>, then emit exactly one <c>Requests</c> probe.
    /// </summary>
    public static Result<AutoStartDecision> DecideStart(
        TransportRequirement requirement,
        PersistedTransportLadderState? persisted,
        UtcInstant now,
        PlainBool cffiAvailable)
    {
        ArgumentNullException.ThrowIfNull(requirement);

        return requirement.Tier switch
        {
            TransportTier.Requests => Result<AutoStartDecision>.Ok(RequestsStart()),
            TransportTier.Custom => Result<AutoStartDecision>.Ok(new AutoStartDecision(
                AutoStartKind.Custom,
                EffectiveTransportTier.Custom,
                PlainBool.False,
                PlainBool.False,
                LadderRuleId.From(PlainString.From("start.custom")))),
            TransportTier.Cffi => cffiAvailable.Value
                ? Result<AutoStartDecision>.Ok(new AutoStartDecision(
                    AutoStartKind.Cffi,
                    EffectiveTransportTier.Cffi,
                    PlainBool.False,
                    PlainBool.False,
                    LadderRuleId.From(PlainString.From("start.cffi"))))
                : Result<AutoStartDecision>.Err(TransportErrors.MandatoryCffiUnavailable()),
            TransportTier.Auto => DecideAuto(persisted, now, cffiAvailable),
            _ => throw new ArgumentOutOfRangeException(nameof(requirement), requirement.Tier, "Unknown TransportTier value."),
        };
    }

    private static Result<AutoStartDecision> DecideAuto(
        PersistedTransportLadderState? persisted,
        UtcInstant now,
        PlainBool cffiAvailable)
    {
        if (!cffiAvailable.Value)
        {
            // TR-003 path: Auto degrades to Requests-only; the interpret boundary logs the warning.
            return Result<AutoStartDecision>.Ok(new AutoStartDecision(
                AutoStartKind.Requests,
                EffectiveTransportTier.Requests,
                PlainBool.False,
                PlainBool.True,
                LadderRuleId.From(PlainString.From("start.requests"))));
        }

        if (persisted is null || persisted.ActiveTier != EffectiveTransportTier.Cffi)
        {
            return Result<AutoStartDecision>.Ok(RequestsStart());
        }

        bool probeDue = persisted.NextProbeAtUtc is { } next && now.Value >= next.Value;
        if (!probeDue)
        {
            return Result<AutoStartDecision>.Ok(new AutoStartDecision(
                AutoStartKind.Cffi,
                EffectiveTransportTier.Cffi,
                PlainBool.False,
                PlainBool.False,
                LadderRuleId.From(PlainString.From("start.stay_cffi"))));
        }

        return Result<AutoStartDecision>.Ok(new AutoStartDecision(
            AutoStartKind.RequestsProbe,
            EffectiveTransportTier.Requests,
            PlainBool.True,
            PlainBool.False,
            LadderRuleId.From(PlainString.From("start.probe_requests"))));
    }

    private static AutoStartDecision RequestsStart() => new(
        AutoStartKind.Requests,
        EffectiveTransportTier.Requests,
        PlainBool.False,
        PlainBool.False,
        LadderRuleId.From(PlainString.From("start.requests")));
}

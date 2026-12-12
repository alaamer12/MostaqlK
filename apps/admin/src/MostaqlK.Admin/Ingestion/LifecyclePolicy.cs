using MostaqlK.Admin.Components;
using MostaqlK.Core.Shorthands;
using MostaqlK.Core.Sources;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Ingestion;

/// <summary>
/// Source-neutral lifecycle policy. The only source vocabulary consumed is the descriptor's
/// completed-status text; open/closed/awarded words are deliberately not guessed here.
/// </summary>
public static class LifecyclePolicy
{
    public static readonly TimeSpan HotBoundary = TimeSpan.FromHours(2);
    public static readonly TimeSpan WarmBoundary = TimeSpan.FromHours(24);
    public static readonly TimeSpan DormantBoundary = TimeSpan.FromDays(14);
    public static readonly TimeSpan AutoCloseCheck = TimeSpan.FromDays(21.5);
    public static readonly TimeSpan CompletionMaxAge = TimeSpan.FromDays(60);

    public const double MinIntervalMinutes = 2;
    public const double MaxIntervalMinutes = 720;
    public const double WarmEndMinutes = 53.3333333333;
    public const double JitterFraction = 0.10;

    public static LifecycleDecision Compute(
        ISourceDescriptor descriptor,
        WorkLease previous,
        ProjectDetails observed,
        UtcTimestamp nowUtc,
        NonNegativeInt dueCount,
        AdminRuntimeSettings? settings = null)
    {
        var completedText = descriptor.Profile.CompletedStatusText.Value;
        var isCompleted = !string.IsNullOrWhiteSpace(completedText)
            && observed.ProjectStatus?.Primitive.Value.Contains(completedText, StringComparison.Ordinal) == true;

        var unchanged = string.Equals(previous.CurrentStatus?.Value, observed.ProjectStatus?.Primitive.Value, StringComparison.Ordinal)
            && previous.CurrentProposalCount.Primitive.Value == observed.ProposalCount.Primitive.Value
                ? previous.UnchangedStreak.Value + 1
                : 0;

        var activeCutoff = TimeSpan.FromDays(settings?.ActiveCutoffDays ?? DormantBoundary.TotalDays);
        var autoCloseCheck = TimeSpan.FromDays(settings?.AutoCloseCheckDays ?? AutoCloseCheck.TotalDays);
        var postCloseAuditCheckpoint = TimeSpan.FromDays(
            settings?.PostCloseAuditDays ?? AutoCloseCheck.TotalDays);
        var minIntervalMinutes = settings?.P2HotMinutes ?? MinIntervalMinutes;
        var jitterFraction = settings is null ? JitterFraction : settings.JitterPercent / 100.0;

        var now = nowUtc.Primitive.Value;
        var anchor = (previous.ReopenedAtUtc ?? previous.FirstObservedAtUtc).Primitive.Value;
        var activeAge = now - anchor;

        if (isCompleted)
        {
            if (activeAge >= CompletionMaxAge)
            {
                return Decision(TrackingState.Settled, DwrrScheduler.ColdLane, 0, null, unchanged, "Completed");
            }

            if (activeAge < autoCloseCheck)
            {
                var auditDelay = autoCloseCheck - activeAge;
                return Decision(
                    TrackingState.PostCloseAudit,
                    DwrrScheduler.ColdLane,
                    auditDelay.TotalMinutes,
                    now + auditDelay,
                    unchanged,
                    "Completed_AuditPending");
            }

            if (settings is not null && activeAge < postCloseAuditCheckpoint)
            {
                var auditDelay = postCloseAuditCheckpoint - activeAge;
                return Decision(
                    TrackingState.CompletionWatcher,
                    DwrrScheduler.ColdLane,
                    auditDelay.TotalMinutes,
                    now + auditDelay,
                    unchanged,
                    "Completed_Watching");
            }

            var watchDelay = settings is null
                ? CompletionMaxAge - activeAge
                : TimeSpan.FromHours(48);
            var remaining = CompletionMaxAge - activeAge;
            if (remaining < watchDelay)
            {
                watchDelay = remaining;
            }

            return Decision(
                TrackingState.CompletionWatcher,
                DwrrScheduler.ColdLane,
                watchDelay.TotalMinutes,
                now + watchDelay,
                unchanged,
                "Completed_Watching");
        }

        if (activeAge >= CompletionMaxAge)
        {
            return Decision(TrackingState.Settled, DwrrScheduler.ColdLane, 0, null, unchanged, "Expired_60d");
        }

        if (activeAge >= autoCloseCheck)
        {
            return Decision(
                TrackingState.Settled, DwrrScheduler.ColdLane, 0, null, unchanged, "Expired_DelayedClose");
        }

        if (activeAge >= activeCutoff)
        {
            var dormantDelay = autoCloseCheck - activeAge;
            return Decision(
                TrackingState.DormantTail,
                DwrrScheduler.ColdLane,
                dormantDelay.TotalMinutes,
                now + dormantDelay,
                unchanged);
        }

        double baseMinutes;
        WorkLane lane;
        if (activeAge < HotBoundary)
        {
            lane = DwrrScheduler.DiscoveryLane;
            baseMinutes = minIntervalMinutes + (activeAge.TotalHours / HotBoundary.TotalHours) * 4;
        }
        else if (activeAge < WarmBoundary)
        {
            lane = DwrrScheduler.WarmLane;
            var warmProgress = (activeAge - HotBoundary).TotalHours
                / (WarmBoundary - HotBoundary).TotalHours;
            baseMinutes = 6 + (warmProgress * (WarmEndMinutes - 6));
        }
        else
        {
            lane = DwrrScheduler.ColdLane;
            var coldProgress = (activeAge - WarmBoundary).TotalHours
                / (activeCutoff - WarmBoundary).TotalHours;
            baseMinutes = WarmEndMinutes + (coldProgress * (MaxIntervalMinutes - WarmEndMinutes));
        }

        if (activeAge > TimeSpan.FromHours(48) && unchanged >= 3)
        {
            baseMinutes = Math.Min(MaxIntervalMinutes, baseMinutes * 1.5);
        }

        var pressure = dueCount.Value >= 100 ? 1.75 : dueCount.Value >= 30 ? 1.35 : 1.0;
        var interval = Math.Clamp(Jitter.Apply(FiniteDouble.From(PlainDouble.From(baseMinutes * pressure)), NonNegativeDouble.From(PlainDouble.From(jitterFraction))).Value, minIntervalMinutes, MaxIntervalMinutes);

        return Decision(
            TrackingState.Active,
            lane,
            interval,
            now + TimeSpan.FromMinutes(interval),
            unchanged);
    }

    private static LifecycleDecision Decision(
        TrackingState state,
        WorkLane lane,
        double intervalMinutes,
        DateTimeOffset? nextCheckAtUtc,
        int unchangedStreak,
        string? closeReason = null) =>
        new(
            state,
            lane,
            NonNegativeDouble.From(PlainDouble.From(Math.Max(0.0, intervalMinutes))),
            nextCheckAtUtc is { } next ? UtcTimestamp.From(UtcInstant.From(next)) : null,
            NonNegativeInt.From(PlainInt.From(Math.Max(0, unchangedStreak))),
            closeReason is null ? null : NonEmptyString.From(PlainString.From(closeReason)));
}

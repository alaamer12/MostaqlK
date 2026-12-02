using MostaqlK.Admin.Components;
using MostaqlK.Core.Sources;
using MostaqlK.Models;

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
        DateTimeOffset nowUtc,
        int dueCount,
        AdminRuntimeSettings? settings = null)
    {
        var completedText = descriptor.Profile.CompletedStatusText;
        var isCompleted = !string.IsNullOrWhiteSpace(completedText)
            && observed.ProjectStatus?.Contains(completedText, StringComparison.Ordinal) == true;

        var unchanged = string.Equals(previous.CurrentStatus, observed.ProjectStatus, StringComparison.Ordinal)
            && previous.CurrentProposalCount == observed.ProposalCount
                ? previous.UnchangedStreak + 1
                : 0;

        var activeCutoff = TimeSpan.FromDays(settings?.ActiveCutoffDays ?? DormantBoundary.TotalDays);
        var autoCloseCheck = TimeSpan.FromDays(settings?.AutoCloseCheckDays ?? AutoCloseCheck.TotalDays);
        var postCloseAuditCheckpoint = TimeSpan.FromDays(
            settings?.PostCloseAuditDays ?? AutoCloseCheck.TotalDays);
        var minIntervalMinutes = settings?.P2HotMinutes ?? MinIntervalMinutes;
        var jitterFraction = settings is null ? JitterFraction : settings.JitterPercent / 100.0;

        var anchor = previous.ReopenedAtUtc ?? previous.FirstObservedAtUtc;
        var activeAge = nowUtc - anchor;

        if (isCompleted)
        {
            if (activeAge >= CompletionMaxAge)
            {
                return new LifecycleDecision(TrackingState.Settled, DwrrScheduler.ColdLane, 0, null, unchanged, "Completed");
            }

            if (activeAge < autoCloseCheck)
            {
                var auditDelay = autoCloseCheck - activeAge;
                return new LifecycleDecision(
                    TrackingState.PostCloseAudit,
                    DwrrScheduler.ColdLane,
                    auditDelay.TotalMinutes,
                    nowUtc + auditDelay,
                    unchanged,
                    "Completed_AuditPending");
            }

            if (settings is not null && activeAge < postCloseAuditCheckpoint)
            {
                var auditDelay = postCloseAuditCheckpoint - activeAge;
                return new LifecycleDecision(
                    TrackingState.CompletionWatcher,
                    DwrrScheduler.ColdLane,
                    auditDelay.TotalMinutes,
                    nowUtc + auditDelay,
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

            return new LifecycleDecision(
                TrackingState.CompletionWatcher,
                DwrrScheduler.ColdLane,
                watchDelay.TotalMinutes,
                nowUtc + watchDelay,
                unchanged,
                "Completed_Watching");
        }

        if (activeAge >= CompletionMaxAge)
        {
            return new LifecycleDecision(TrackingState.Settled, DwrrScheduler.ColdLane, 0, null, unchanged, "Expired_60d");
        }

        if (activeAge >= autoCloseCheck)
        {
            return new LifecycleDecision(
                TrackingState.Settled, DwrrScheduler.ColdLane, 0, null, unchanged, "Expired_DelayedClose");
        }

        if (activeAge >= activeCutoff)
        {
            var dormantDelay = autoCloseCheck - activeAge;
            return new LifecycleDecision(
                TrackingState.DormantTail,
                DwrrScheduler.ColdLane,
                dormantDelay.TotalMinutes,
                nowUtc + dormantDelay,
                unchanged);
        }

        double baseMinutes;
        int lane;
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

        var pressure = dueCount >= 100 ? 1.75 : dueCount >= 30 ? 1.35 : 1.0;
        var jitter = 1.0 - jitterFraction + (Random.Shared.NextDouble() * (2 * jitterFraction));
        var interval = Math.Clamp(baseMinutes * pressure * jitter, minIntervalMinutes, MaxIntervalMinutes);

        return new LifecycleDecision(
            TrackingState.Active,
            lane,
            interval,
            nowUtc + TimeSpan.FromMinutes(interval),
            unchanged);
    }
}

using MostaqlK.Types.Brands;

namespace MostaqlK.TestSupport.Generators;

/// <summary>
/// Seed-time status vocabulary for <see cref="WorkItemSeed"/>. Mirrors the
/// lowercase <c>admin_work_items.status</c> CHECK domain
/// (<c>pending|retryable|processing|completed|failed</c>) without depending on
/// the store's internal row types.
/// </summary>
public enum WorkItemStatusSeed
{
    /// <summary>Claimable pending work (<c>'pending'</c>).</summary>
    Pending,

    /// <summary>Failed work eligible for retry (<c>'retryable'</c>).</summary>
    Retryable,

    /// <summary>Leased in-flight work (<c>'processing'</c>).</summary>
    Processing,

    /// <summary>Finished work (<c>'completed'</c>).</summary>
    Completed,

    /// <summary>Terminally failed work (<c>'failed'</c>).</summary>
    Failed,
}

/// <summary>
/// Declarative description of one <c>admin_work_items</c> row. The seeder
/// (<see cref="MostaqlK.TestSupport.Seeding.AdminWorkItemSeeder"/>) upserts by
/// the table's <c>UNIQUE (source_id, site_project_id, kind)</c> key, so a seed
/// is idempotent per project+kind pair.
/// </summary>
/// <param name="Source">Owning source (<c>source_id</c>).</param>
/// <param name="SiteProjectId">Site-side project id (<c>site_project_id</c>).</param>
/// <param name="Kind">Work kind: <c>"enrichment"</c> or <c>"lifecycle"</c>.</param>
/// <param name="Status">Seed-time status.</param>
/// <param name="Lane">Queue lane 1-3 (<c>lane</c>).</param>
/// <param name="DueAtUtc">When the item becomes claimable (<c>due_at_utc</c>).</param>
/// <param name="IntervalMinutes">Reschedule interval in minutes (<c>interval_minutes</c>).</param>
/// <param name="AttemptCount">Prior attempt counter (<c>attempt_count</c>).</param>
/// <param name="Priority">Queue priority (<c>priority</c>): 0 normal, 1 expedited.</param>
public sealed record WorkItemSeed(
    SourceId Source,
    long SiteProjectId,
    string Kind,
    WorkItemStatusSeed Status,
    int Lane,
    DateTimeOffset DueAtUtc,
    double IntervalMinutes,
    int AttemptCount,
    int Priority)
{
    /// <summary>
    /// Lease window applied when <see cref="Status"/> is
    /// <see cref="WorkItemStatusSeed.Processing"/>; defaults to the store's
    /// <c>WorkLeaseDuration</c> (2 minutes) when null. Ignored for other statuses.
    /// </summary>
    public TimeSpan? LeaseRemaining { get; init; }
}

/// <summary>
/// The test vocabulary for <see cref="WorkItemSeed"/> rows. Every factory method
/// returns a semantically valid, immediately-claimable seed with a unique
/// <see cref="WorkItemSeed.SiteProjectId"/> per call (static counter starting at
/// 800_000, clear of <see cref="ProjectGenerator"/>'s 700_000 range) so seeds
/// never collide with project-generator ids or each other.
/// </summary>
public static class WorkItemGenerator
{
    /// <summary><c>kind</c> value for detail-enrichment work items.</summary>
    public const string EnrichmentKind = "enrichment";

    /// <summary><c>kind</c> value for listing-lifecycle work items.</summary>
    public const string LifecycleKind = "lifecycle";

    private const double DefaultIntervalMinutes = 2.0;
    private static long _nextSiteProjectId = 800_000;

    /// <summary>Next unused site project id for work-item seeds.</summary>
    public static long NextSiteProjectId() => Interlocked.Increment(ref _nextSiteProjectId);

    /// <summary>A pending enrichment work item due now (default source: mostaql, lane 1).</summary>
    public static WorkItemSeed Pending(
        SourceId? source = null,
        long? siteProjectId = null,
        int lane = 1,
        int priority = 0) =>
        Create(source, siteProjectId, lane, WorkItemStatusSeed.Pending, priority);

    /// <summary>A pending enrichment work item with expedited priority (1).</summary>
    public static WorkItemSeed Expedited(
        SourceId? source = null,
        long? siteProjectId = null,
        int lane = 1) =>
        Create(source, siteProjectId, lane, WorkItemStatusSeed.Pending, priority: 1);

    /// <summary>
    /// A leased in-flight enrichment work item. The seeder stamps
    /// <c>lease_token</c> and <c>lease_until_utc = now + leaseRemaining</c>
    /// (default 2 minutes, matching the store's lease duration).
    /// </summary>
    public static WorkItemSeed Processing(
        SourceId? source = null,
        long? siteProjectId = null,
        int lane = 1,
        TimeSpan? leaseRemaining = null)
    {
        var seed = Create(source, siteProjectId, lane, WorkItemStatusSeed.Processing, priority: 0);
        return seed with { LeaseRemaining = leaseRemaining };
    }

    /// <summary>A retryable enrichment work item (previous attempt failed, awaiting retry).</summary>
    public static WorkItemSeed Retryable(
        SourceId? source = null,
        long? siteProjectId = null,
        int lane = 1,
        int priority = 0) =>
        Create(source, siteProjectId, lane, WorkItemStatusSeed.Retryable, priority);

    private static WorkItemSeed Create(
        SourceId? source,
        long? siteProjectId,
        int lane,
        WorkItemStatusSeed status,
        int priority)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(lane, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(lane, 3);

        return new WorkItemSeed(
            Source: source ?? SourceId.Mostaql,
            SiteProjectId: siteProjectId ?? NextSiteProjectId(),
            Kind: EnrichmentKind,
            Status: status,
            Lane: lane,
            DueAtUtc: DateTimeOffset.UtcNow,
            IntervalMinutes: DefaultIntervalMinutes,
            AttemptCount: 0,
            Priority: priority);
    }
}

using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Authority;

/// <summary>
/// Emitted when an authoritative platform enablement state changes so active poll/ingestion loops
/// immediately enforce network silence or resume scheduling for <paramref name="Source"/>.
/// </summary>
/// <param name="Source">Canonical external source identifier.</param>
/// <param name="IsEnabled">New effective enablement state.</param>
public readonly record struct SourceEnablementChanged(SourceId Source, PlainBool IsEnabled) : IAuthoritySignal;

/// <summary>
/// Emitted when notification delivery or muting policy changes either globally (<c>Source == null</c>)
/// or for a single monitored source.
/// </summary>
/// <param name="Source">Target source identifier, or <c>null</c> for global policy updates.</param>
/// <param name="IsMuted">Effective suppression state.</param>
public readonly record struct NotificationPolicyChanged(SourceId? Source, PlainBool IsMuted) : IAuthoritySignal;

/// <summary>
/// Emitted after stored credentials/cookies for <paramref name="Source"/> are cleared or
/// invalidated so active crawlers and HTTP jars evict stale headers immediately.
/// </summary>
/// <param name="Source">Source whose session cookies were invalidated.</param>
public readonly record struct SessionCookiesInvalidated(SourceId Source) : IAuthoritySignal;

/// <summary>
/// Emitted when a runtime feature flag override changes so evaluators and surface guards observe
/// the override immediately.
/// </summary>
/// <param name="Flag">Normalized feature flag key.</param>
/// <param name="IsEnabled">Updated effective override state.</param>
public readonly record struct FeatureFlagOverridden(FeatureFlagKey Flag, PlainBool IsEnabled) : IAuthoritySignal;

/// <summary>
/// Emitted when a scoped feature-flag override is cleared so evaluators drop the
/// override and fall back to the normal precedence chain.
/// </summary>
/// <param name="Flag">Normalized feature flag key whose override was cleared.</param>
public readonly record struct FeatureFlagOverrideCleared(FeatureFlagKey Flag) : IAuthoritySignal;

/// <summary>
/// Emitted whenever the effective background-polling state flips (in-app toggle, Android
/// foreground-service Stop action, or any other <c>MobilePollingController</c> path) so chrome,
/// home power card, and settings surfaces repaint immediately instead of waiting for a poll tick.
/// </summary>
/// <param name="IsActive">New effective polling-active state.</param>
public readonly record struct PollingStateChanged(PlainBool IsActive) : IAuthoritySignal;

/// <summary>
/// Emitted after a <c>ProfileCrawlRunner</c> attempt persists its <c>profile_snapshots</c> row, so
/// profile surfaces reload live while a background crawl completes.
/// </summary>
/// <param name="Source">Source whose own-profile snapshot was recorded.</param>
/// <param name="Succeeded">Whether the crawl read succeeded (a failed attempt still records a row).</param>
public readonly record struct ProfileSnapshotRecorded(SourceId Source, PlainBool Succeeded) : IAuthoritySignal;

/// <summary>
/// Emitted when the local entitlement/quota snapshot cache refreshes for a subject, so access-gated
/// surfaces re-evaluate plan and quota state without waiting for the next pipeline tick.
/// </summary>
/// <param name="Subject">Account/install subject whose snapshots were refreshed.</param>
/// <param name="HasEntitlement">Whether an entitlement snapshot is now current for the subject.</param>
/// <param name="HasQuota">Whether a quota snapshot is now current for the subject.</param>
public readonly record struct AccessSnapshotUpdated(
    BucketSubjectKey Subject,
    PlainBool HasEntitlement,
    PlainBool HasQuota) : IAuthoritySignal;

/// <summary>
/// Emitted when an administrator changes a subject's billing subscription
/// (plan, status, or expiry), so entitlement snapshot caches invalidate and
/// gated surfaces re-evaluate on next read.
/// </summary>
/// <param name="Subject">Account/install whose subscription changed.</param>
/// <param name="Plan">Plan tier now assigned.</param>
/// <param name="Status">Subscription lifecycle status after the change.</param>
public readonly record struct SubjectSubscriptionChanged(
    BucketSubjectKey Subject,
    PlanTierId Plan,
    NonEmptyString Status) : IAuthoritySignal;

/// <summary>
/// Emitted when effective flow-control policy changes (user settings edit, admin override, or live
/// reconfiguration) so <c>FlowCoordinator</c> reconfigures GCRA valves and concurrency caps without restart.
/// </summary>
/// <param name="Source">Target source identifier, or <c>null</c> for host-wide policy updates.</param>
/// <param name="RequestedRpm">Updated requested rate ceiling, if changed.</param>
/// <param name="RequestedConcurrency">Updated requested concurrency ceiling, if changed.</param>
/// <param name="SafeRequests">Updated safe-spacing preference, if changed.</param>
public readonly record struct FlowPolicyChanged(
    SourceId? Source,
    RateLimitRpm? RequestedRpm,
    ConcurrencyPermitCount? RequestedConcurrency,
    PlainBool? SafeRequests) : IAuthoritySignal;

/// <summary>
/// Emitted when Mobile switches between <see cref="MobileSyncMode.LocalStandalone"/> and
/// <see cref="MobileSyncMode.CloudPush"/> so background controllers, envelopes, and push registration
/// reconcile immediately without app restart.
/// </summary>
/// <param name="Previous">Mode before the switch.</param>
/// <param name="Next">Newly selected mode.</param>
/// <param name="ChangedAtUtc">Timestamp supplied by the caller's <c>TimeProvider</c>.</param>
public readonly record struct MobileSyncModeChanged(
    MobileSyncMode Previous,
    MobileSyncMode Next,
    UtcInstant ChangedAtUtc) : IAuthoritySignal;

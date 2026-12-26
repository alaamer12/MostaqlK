using MostaqlK.Core.Authority;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Sources;

/// <summary>What the caller asked for and whether the system allowed it.</summary>
/// <param name="Applied"><see cref="PlainBool.False"/> when the write was refused (the invariant below).</param>
/// <param name="ReasonKey">
/// A stable key the UI maps to Arabic copy — never a user-facing sentence, because the row that owns
/// the copy is a descriptor, not this class.
/// </param>
public readonly record struct PlatformEnablementResult(PlainBool Applied, NonEmptyString? ReasonKey);

/// <summary>
/// Which platforms are switched on, and the one invariant that keeps the app from switching itself
/// out of existence: <b>at least one platform stays enabled.</b>
/// <para>
/// Storage is a single flat key holding the <em>disabled</em> ids
/// (<see cref="SettingsKeys.DisabledPlatforms"/>), not one boolean per platform. The invariant is a
/// property of the SET, so the set is written atomically — a per-platform flag would let a crash
/// between two writes leave every platform off. Absent/empty means every registered platform is
/// enabled, which is also what makes a newly added source enabled by default without touching the
/// key, and what makes an id left behind by a removed source inert instead of fatal.
/// </para>
/// <para>
/// Disabling a platform is <em>network silence</em>, not deletion: its stored projects, its routes
/// and deep links, its feed, filters, archive, unread badge and notification history all keep working.
/// What stops is discovery, detail/asset enrichment and toasts — and the queue holds its items so
/// re-enabling resumes them. That ruling lives here and in
/// <c>docs/reference/configuration-reference.md</c>, and nowhere else.
/// </para>
/// </summary>
public sealed class PlatformEnablement
{
    private const char Separator = ',';

    /// <summary>Stable reason key returned when attempting to disable the last enabled platform.</summary>
    public static NonEmptyString ReasonLastEnabledPlatform { get; } =
        NonEmptyString.From(PlainString.From("last-enabled-platform"));

    private readonly ISettingsRepository _settings;
    private readonly SourceRegistry _registry;
    private readonly IAuthorityBus? _authorityBus;
    private readonly ISourcesFeatureFacade? _sources;
    private readonly Lock _syncLock = new();

    public PlatformEnablement(
        ISettingsRepository settings,
        SourceRegistry registry,
        IAuthorityBus? authorityBus = null,
        ISourcesFeatureFacade? sources = null)
    {
        _settings = settings;
        _registry = registry;
        _authorityBus = authorityBus;
        _sources = sources;
    }

    /// <summary>Every registered platform id, in registry order — the rows the settings switcher renders.</summary>
    public IReadOnlyList<SourceId> AllSources => _registry.All.Select(descriptor => descriptor.Id).ToList();

    /// <summary>
    /// Effective enablement: the user's switch AND the ops rollout flag
    /// (<c>rel.sources.{id}.enabled</c> under the <c>ops.sources.module</c> ceiling).
    /// A source whose rollout flag is off reads disabled everywhere — settings rows,
    /// pipelines, and API surfaces — without writing to the user's disabled set.
    /// </summary>
    public PlainBool IsEnabled(SourceId source)
    {
        lock (_syncLock)
        {
            return PlainBool.From(!ReadDisabled().Contains(source) && IsRolloutEnabled(source));
        }
    }

    private bool IsRolloutEnabled(SourceId source) =>
        _sources?.IsSourceEnabled(source).Value ?? true;

    /// <summary>The single enabled platform when the user has one left, else null.</summary>
    public SourceId? LockedSource
    {
        get
        {
            lock (_syncLock)
            {
                var enabled = AllSources.Where(s => IsEnabled(s).Value).ToList();
                return enabled.Count == 1 ? enabled[0] : null;
            }
        }
    }

    /// <summary>
    /// Enables or disables one platform. Refuses the write that would leave zero enabled platforms —
    /// the UI also renders that switch locked, so this is the belt for a stale view or a second window.
    /// </summary>
    public PlatformEnablementResult TrySetEnabled(SourceId source, PlainBool enabled)
    {
        // The invariant belongs to the complete read-check-write transaction. Without this lock two
        // callers can both observe the same last-enabled source and both disable it.
        lock (_syncLock)
        {
            var disabled = ReadDisabled();

            if (!enabled.Value && !disabled.Contains(source))
            {
                // The invariant counts EFFECTIVE enablement: a rollout-flagged-off source
                // cannot satisfy "at least one platform stays enabled", so disabling the
                // last rollout-live source is refused even when the disabled set looks sparse.
                var effectiveRemaining = AllSources.Count(candidate =>
                    candidate != source
                    && !disabled.Contains(candidate)
                    && IsRolloutEnabled(candidate));
                if (effectiveRemaining < 1)
                {
                    return new PlatformEnablementResult(PlainBool.False, ReasonLastEnabledPlatform);
                }

                disabled.Add(source);
            }
            else if (enabled.Value)
            {
                disabled.Remove(source);
            }
            else
            {
                return new PlatformEnablementResult(PlainBool.True, null); // already disabled: nothing to write
            }

            _settings.SetGlobal(SettingsKeys.DisabledPlatforms, string.Join(Separator, disabled.Select(id => id.ToString()).Order(StringComparer.Ordinal)));
        }

        _authorityBus?.Publish(new SourceEnablementChanged(source, enabled));
        return new PlatformEnablementResult(PlainBool.True, null);
    }

    private HashSet<SourceId> ReadDisabled()
    {
        var raw = _settings.GetGlobal(SettingsKeys.DisabledPlatforms, string.Empty);
        var known = new HashSet<SourceId>(AllSources);
        var disabled = new HashSet<SourceId>();

        foreach (var token in raw.Split(Separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            // Unknown ids are skipped, not fatal: a platform that no longer exists must not take the
            // settings page (or the pipeline) down, and a typo in this key is invisible to users.
            if (SourceId.TryFrom(PlainString.From(token), out var source) && known.Contains(source))
            {
                disabled.Add(source);
            }
        }

        return disabled;
    }
}

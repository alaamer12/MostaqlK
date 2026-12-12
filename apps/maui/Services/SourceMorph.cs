using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.DesignSystem.BrandTokens;

namespace MostaqlK.Services;

/// <summary>
/// Performs the permanent source morph — the single canonical triple: persist
/// <see cref="SettingsKeys.ActiveSource"/>, re-point the status projection (which re-targets every
/// live pipeline consumer resolved through <c>ActivePipeline</c>), then swap the brand palette
/// (DynamicResource repaint). Both callers share it: the rail tile tap (<c>SourceSwitchTiles</c>)
/// and the Windows toast-activation path, where clicking another source's project notification
/// permanently morphs to that source before navigating (contract §6, owner decision). Kept in
/// cross-platform code so every build compiles it, not only the Windows target.
/// </summary>
/// <remarks>
/// <b>Two entry points, one mutation (dev30 click-path):</b>
/// <list type="bullet">
/// <item><see cref="Apply"/> — the canonical synchronous triple for NON-interactive callers (toast
/// activation, startup restore): the preference write lands before the method returns.</item>
/// <item><see cref="ApplyOptimistic"/> — the interactive rail click path: the in-memory, paint-state
/// ops (projection + palette) run synchronously so the reveal sees the new state in its own frame,
/// while the disk write is queued fire-and-forget through <see cref="DeferSet"/> (ordered,
/// last-wins). A fast local file is still a slow source (tail latency) — the click frame must never
/// await it.</item>
/// </list>
/// </remarks>
public static class SourceMorph
{
    public static void Apply(
        ISettingsRepository? settings,
        GlobalAppStatusService? globalStatus,
        IBrandTokenProvider? tokenProvider,
        SourceId source)
    {
        if (tokenProvider?.CurrentSource == source)
        {
            return;
        }

        settings?.SetGlobal(SettingsKeys.ActiveSource, source.ToString());
        globalStatus?.SetActiveProjection(source);
        tokenProvider?.SwapTo(source);
    }

    /// <summary>
    /// The optimistic click-path triple (<c>SourceSwitchTiles</c> ONLY — every other caller keeps
    /// <see cref="Apply"/>). Synchronous: <see cref="GlobalAppStatusService.SetActiveProjection"/> +
    /// <see cref="IBrandTokenProvider.SwapTo"/> (both are cheap in-memory ops; the palette repaint
    /// IS the optimistic paint). Deferred (fire-and-forget, ordered last-wins): the
    /// <see cref="SettingsKeys.ActiveSource"/> persistence, which otherwise writes
    /// <c>preferences.dat</c> synchronously on the UI thread through
    /// <see cref="MostaqlK.Core.Platform.FilePreferences"/>.
    /// </summary>
    public static void ApplyOptimistic(
        ISettingsRepository? settings,
        GlobalAppStatusService? globalStatus,
        IBrandTokenProvider? tokenProvider,
        SourceId source)
    {
        if (tokenProvider?.CurrentSource == source)
        {
            return;
        }

        DeferSet(settings, SettingsKeys.ActiveSource, source.ToString());
        globalStatus?.SetActiveProjection(source);
        tokenProvider?.SwapTo(source);
    }

    public static void DeferSet<T>(ISettingsRepository? settings, SettingKey key, T value)
    {
        if (settings is not null)
        {
            DeferredPreferences.SetGlobal(settings, key, value);
        }
    }

    public static void FlushDeferredPersistence(TimeSpan timeout)
    {
        try
        {
#pragma warning disable VSTHRD002 // FlushDeferredPersistence is a synchronous shutdown-path API; callers cannot await.
            DeferredPreferences.FlushAsync().Wait(timeout);
#pragma warning restore VSTHRD002
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SourceMorph.FlushDeferredPersistence"), ex);
        }
    }
}

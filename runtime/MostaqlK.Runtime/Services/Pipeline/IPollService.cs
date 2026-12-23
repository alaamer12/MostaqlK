using MostaqlK.Core;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Pipeline;

/// <summary>
/// Runs the periodic listing poll: fetches the current project listing page(s), diffs
/// them against known state, and enqueues genuinely new project IDs for enrichment.
/// </summary>
public interface IPollService
{
    /// <summary>Starts the periodic polling loop on the configured interval.</summary>
    public Task<Result<PlainBool>> StartAsync(CancellationToken cancellationToken = default);

    /// <summary>Stops the periodic polling loop.</summary>
    public Task StopAsync(CancellationToken cancellationToken = default);

    /// <summary>Runs a single poll cycle immediately, outside of the regular interval.</summary>
    public Task<Result<NonNegativeInt>> PollOnceAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Poll interval in seconds. Settable at runtime (see <c>SettingsViewModel</c>).
    /// </summary>
    public PollIntervalSeconds PollIntervalSeconds { get; set; }

    /// <summary>
    /// False while the user has this platform switched off in Settings: the loop keeps ticking but
    /// contacts nothing, and a forced "check now" is refused too (unlike a pause). See
    /// <c>PlatformEnablement</c> for the rule and what a disabled platform keeps working.
    /// </summary>
    public PlainBool PlatformEnabled { get; set; }

    /// <summary>Current observable status, mirrored to the tray icon (see <c>TrayIconService</c>).</summary>
    public PollServiceStatus Status { get; }

    /// <summary>Raised whenever <see cref="Status"/> changes, so the tray icon can react live.</summary>
    public event Action<PollServiceStatus>? StatusChanged;

    /// <summary>Whether the periodic loop is currently paused (manually, via the tray icon).</summary>
    public PlainBool IsPaused { get; }

    /// <summary>Toggles the paused flag (wired to the tray icon's "Pause / Resume" menu entry).</summary>
    public void SetPaused(PlainBool paused);

    /// <summary>Forces an immediate poll cycle outside of the regular timer, without waiting for the next tick.</summary>
    public void RequestCheckNow();

    /// <summary>
    /// Forces one own-profile crawl for this pipeline's source right now (the user-facing
    /// «مزامنة الآن»), bypassing the crawl cadence but keeping its gates. Returns the snapshot row
    /// the attempt produced, <c>null</c> when there was nothing to read as, or the failure.
    /// </summary>
    public Task<Result<ProfileSnapshot?>> SyncProfileNowAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Optional query parameters (e.g. category=development&amp;sort=latest) appended to
    /// the polled source's listing URL. Settable at runtime; source-shaped, never interpreted here.
    /// </summary>
    public QueryString QueryParams { get; set; }
}

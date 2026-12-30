using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.UI.Sheets;

/// <summary>Client-side feed ordering chosen in the filters sheet (descriptor facets are separate server-side query params).</summary>
public enum FeedSortMode
{
    /// <summary>Store ranking (recent/enrichment order) — the default.</summary>
    Recent = 0,

    /// <summary>Highest budget ceiling first; unparseable budgets sink to the bottom.</summary>
    BudgetDesc,

    /// <summary>Fewest proposals first.</summary>
    ProposalsAsc,
}

/// <summary>
/// Filter selections returned from the mobile project-filters bottom sheet.
/// Typed with Tier-1 primitives to eliminate boolean blindness and negative budgets.
/// </summary>
public sealed record ProjectFilterResult(
    PlainBool UnreadOnly,
    NonNegativeDecimal? MinBudget,
    NonNegativeDecimal? MaxBudget,
    FeedSortMode Sort);

/// <summary>
/// Sealed vendor boundary over <c>Plugin.Maui.BottomSheet</c> (<c>Date-Don't-Marry</c>).
/// Pages open native bottom sheets through this service rather than embedding hidden sheet
/// elements inside every page or depending on plugin types directly.
/// </summary>
public interface IMobileSheetService
{
    /// <summary>Opens the source-switcher sheet listing registered sources and unread counts.</summary>
    public Task ShowSourceSwitcherAsync(SourceId? activeSource, Func<SourceId, Task> onSelected, CancellationToken ct = default);

    /// <summary>Opens the live pipeline radar sheet hosting the shared <c>PipelineRadar</c>.</summary>
    public Task ShowPipelineRadarAsync(CancellationToken ct = default);

    /// <summary>Opens the project filters sheet and invokes <paramref name="onApplied"/> when confirmed.</summary>
    public Task ShowProjectFiltersAsync(
        ProjectFilterResult current,
        Func<ProjectFilterResult, Task> onApplied,
        MostaqlK.Core.Sources.ISourceDescriptor? descriptor = null,
        string storedQuery = "",
        Action<IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>>>? onFacetsApplied = null,
        CancellationToken ct = default);

    /// <summary>Opens a native confirmation sheet for destructive or discard-changes actions.</summary>
    public Task<bool> ShowConfirmAsync(
        string title,
        string message,
        string confirmLabel,
        string cancelLabel = "إلغاء",
        bool isDestructive = false,
        CancellationToken ct = default);

    /// <summary>Opens the platforms enable/disable manager sheet backed by <c>PlatformEnablement</c>.</summary>
    public Task ShowPlatformsManagerAsync(Action onChanged, CancellationToken ct = default);

    /// <summary>Opens the session-cookie sheet for <paramref name="source"/> backed by <c>CookieStore</c>.</summary>
    public Task ShowSessionCookieAsync(SourceId source, CancellationToken ct = default);

    /// <summary>Dismisses the currently presented sheet, if any.</summary>
    public Task DismissAsync(CancellationToken ct = default);
}

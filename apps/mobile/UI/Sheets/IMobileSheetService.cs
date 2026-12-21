using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.UI.Sheets;

/// <summary>
/// Filter selections returned from the mobile project-filters bottom sheet.
/// Typed with Tier-1 primitives to eliminate boolean blindness and negative budgets.
/// </summary>
public sealed record ProjectFilterResult(
    PlainBool UnreadOnly,
    PlainBool HighScoreOnly,
    NonNegativeDecimal? MinBudget,
    NonNegativeDecimal? MaxBudget);

/// <summary>
/// Sealed vendor boundary over <c>Plugin.Maui.BottomSheet</c> (<c>Date-Don't-Marry</c>).
/// Pages open native bottom sheets through this service rather than embedding hidden sheet
/// elements inside every page or depending on plugin types directly.
/// </summary>
public interface IMobileSheetService
{
    /// <summary>Opens the source-switcher sheet listing registered sources and unread counts.</summary>
    Task ShowSourceSwitcherAsync(SourceId? activeSource, Func<SourceId, Task> onSelected, CancellationToken ct = default);

    /// <summary>Opens the live pipeline radar sheet hosting the shared <c>PipelineRadar</c>.</summary>
    Task ShowPipelineRadarAsync(CancellationToken ct = default);

    /// <summary>Opens the project filters sheet and invokes <paramref name="onApplied"/> when confirmed.</summary>
    Task ShowProjectFiltersAsync(ProjectFilterResult current, Func<ProjectFilterResult, Task> onApplied, CancellationToken ct = default);

    /// <summary>Opens a native confirmation sheet for destructive or discard-changes actions.</summary>
    Task<bool> ShowConfirmAsync(
        string title,
        string message,
        string confirmLabel,
        string cancelLabel = "إلغاء",
        bool isDestructive = false,
        CancellationToken ct = default);

    /// <summary>Dismisses the currently presented sheet, if any.</summary>
    Task DismissAsync(CancellationToken ct = default);
}

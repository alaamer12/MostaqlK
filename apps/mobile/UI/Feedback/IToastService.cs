namespace MostaqlK.UI.Feedback;

/// <summary>
/// Sealed boundary for transient toast/snackbar feedback (<c>CommunityToolkit.Maui.Alerts.Snackbar</c>).
/// Respects system bars and IME insets, announces via TalkBack/VoiceOver, and supports optional Undo actions.
/// </summary>
public interface IToastService
{
    /// <summary>Displays a short message with an optional interactive action button.</summary>
    public Task ShowAsync(
        string message,
        string? actionLabel = null,
        Func<Task>? onAction = null,
        TimeSpan? duration = null,
        CancellationToken ct = default);
}

using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services;

/// <summary>
/// Persists the user's answer to the "close to tray vs. exit" confirmation dialog (see
/// <c>ExitConfirmationBox</c> in <c>UI/DesignSystem</c>), so a checked "remember my
/// choice" box makes every subsequent X-button click idempotent — it silently repeats the same
/// action instead of showing the dialog again.
/// </summary>
public class CloseBehaviorService : ICloseBehaviorService
{
    /// <summary>
    /// The single settings path (per-source namespacing, legacy-flat fallback, the channel-rooted
    /// store). Reading <c>Microsoft.Maui.Storage.Preferences</c> directly here worked — the static
    /// default IS the file-backed store — but it put these two keys outside the one interface every
    /// other setting goes through, so the settings page rendered a row whose value a different code
    /// path owned.
    /// </summary>
    private readonly ISettingsRepository _settings;

    public CloseBehaviorService(ISettingsRepository settings) => _settings = settings;

    /// <summary>
    /// Returns the remembered action, or <c>null</c> if the user never checked "remember my
    /// choice" (or the very first launch) — in which case the confirmation dialog must be shown.
    /// </summary>
    public virtual CloseAction? GetRememberedAction()
    {
        if (!_settings.GetGlobal(SettingsKeys.CloseBehaviorRemembered, false))
        {
            return null;
        }

        var stored = _settings.GetGlobal(SettingsKeys.CloseBehaviorAction, nameof(CloseAction.MinimizeToTray));
        return CanonicalEnum.TryParseOrDefault(PlainString.From(stored), CloseAction.MinimizeToTray, ignoreCase: PlainBool.False);
    }

    /// <summary>
    /// Stores <paramref name="action"/> so future X-button clicks skip the dialog entirely.
    /// Written synchronously (not through the deferred queue the settings page uses): this runs from
    /// the close dialog itself, milliseconds before the process is allowed to leave.
    /// </summary>
    public virtual void RememberAction(CloseAction action)
    {
        _settings.SetGlobal(SettingsKeys.CloseBehaviorRemembered, true);
        _settings.SetGlobal(SettingsKeys.CloseBehaviorAction, action.ToString());
    }

    /// <summary>Clears the remembered choice, so the confirmation dialog is shown again next time.</summary>
    public virtual void ForgetRememberedAction() => _settings.SetGlobal(SettingsKeys.CloseBehaviorRemembered, false);
}

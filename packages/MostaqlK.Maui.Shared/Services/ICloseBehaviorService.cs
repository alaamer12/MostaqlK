namespace MostaqlK.Services;

/// <summary>
/// The action taken when the user clicks the native desktop window's close button.
/// </summary>
public enum CloseAction
{
    /// <summary>Hide the window and keep running in the background tray.</summary>
    MinimizeToTray,

    /// <summary>Quit the application process.</summary>
    Exit,
}

/// <summary>
/// Host abstraction over close-to-tray preference storage so desktop hosts can prompt or remember
/// window-close behavior while mobile hosts bind <see cref="NullCloseBehaviorService"/> without
/// dragging tray semantics into <c>MostaqlK.Maui.Shared</c>.
/// </summary>
public interface ICloseBehaviorService
{
    /// <summary>
    /// Returns the remembered close action, or <see langword="null"/> when no preference is stored.
    /// </summary>
    public CloseAction? GetRememberedAction();

    /// <summary>Persists <paramref name="action"/> as the remembered close choice.</summary>
    public void RememberAction(CloseAction action);

    /// <summary>Clears any previously remembered close choice.</summary>
    public void ForgetRememberedAction();
}

/// <summary>
/// Mobile and headless no-op implementation of <see cref="ICloseBehaviorService"/>.
/// </summary>
public sealed class NullCloseBehaviorService : ICloseBehaviorService
{
    /// <inheritdoc />
    public CloseAction? GetRememberedAction() => null;

    /// <inheritdoc />
    public void RememberAction(CloseAction action) { }

    /// <inheritdoc />
    public void ForgetRememberedAction() { }
}

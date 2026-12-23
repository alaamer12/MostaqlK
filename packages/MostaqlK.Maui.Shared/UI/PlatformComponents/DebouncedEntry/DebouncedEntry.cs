using System.Windows.Input;
using Microsoft.Maui.Controls;
using MostaqlK.Core;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Extends <see cref="AppEntry"/> with keystroke debouncing: raises
/// <see cref="DebouncedTextChanged"/> (and invokes <see cref="DebouncedCommand"/>) only after
/// <see cref="DebounceMilliseconds"/> have elapsed with no further typing, using a shared
/// <see cref="Debouncer"/> so every keystroke cancels the previous pending fire and schedules a
/// fresh one.
/// </summary>
public partial class DebouncedEntry : AppEntry
{
    public static readonly BindableProperty DebounceMillisecondsProperty = BindableProperty.Create(
        nameof(DebounceMilliseconds),
        typeof(int),
        typeof(DebouncedEntry),
        defaultValue: 300);

    public static readonly BindableProperty DebouncedCommandProperty = BindableProperty.Create(
        nameof(DebouncedCommand),
        typeof(ICommand),
        typeof(DebouncedEntry));

    private MostaqlK.Core.Debouncer? _debouncer;
    private TextChangedEventArgs? _pendingArgs;
    private string? _lastNotifiedText;
    private bool _suppressNextTextChanged;

    /// <summary>How long to wait, after the last keystroke, before raising the debounced event.</summary>
    public int DebounceMilliseconds
    {
        get => (int)GetValue(DebounceMillisecondsProperty);
        set => SetValue(DebounceMillisecondsProperty, value);
    }

    /// <summary>Optional command invoked with the current <c>Text</c> once the debounce window elapses.</summary>
    public ICommand? DebouncedCommand
    {
        get => (ICommand?)GetValue(DebouncedCommandProperty);
        set => SetValue(DebouncedCommandProperty, value);
    }

    /// <summary>Raised once the debounce window elapses with no further keystrokes.</summary>
    public event EventHandler<TextChangedEventArgs>? DebouncedTextChanged;

    public DebouncedEntry()
    {
        TextChanged += OnTextChanged;
        Completed += OnCompleted;
        Unloaded += OnUnloaded;
    }

    /// <summary>
    /// Cancels any pending debounce timer and immediately raises <see cref="DebouncedTextChanged"/>
    /// and invokes <see cref="DebouncedCommand"/> with the current <c>Text</c>.
    /// </summary>
    public void FlushImmediate()
    {
        CancelPending();
        var current = Text ?? string.Empty;
        var args = _pendingArgs is { } pending && string.Equals(pending.NewTextValue, current, StringComparison.Ordinal)
            ? pending
            : new TextChangedEventArgs(_lastNotifiedText, current);
        _pendingArgs = null;
        _lastNotifiedText = current;
        RaiseDebounced(args);
    }

    /// <summary>Cancels any pending debounce without raising the debounced event.</summary>
    public void CancelPendingDebounce() => CancelPending();

    /// <summary>
    /// Clears <see cref="InputView.Text"/> WITHOUT scheduling a debounced notification — the
    /// programmatic clear must not re-fire <see cref="DebouncedTextChanged"/> 250ms later (the
    /// clear affordance already runs its own reset path synchronously).
    /// </summary>
    public void ClearWithoutDebounce()
    {
        CancelPending();
        _suppressNextTextChanged = true;
        Text = string.Empty;
    }

    private void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_suppressNextTextChanged)
        {
            _suppressNextTextChanged = false;
            _pendingArgs = null;
            return;
        }

        _pendingArgs = e;
        var delay = TimeSpan.FromMilliseconds(Math.Max(0, DebounceMilliseconds));
        var debouncer = EnsureDebouncer(delay);
        // Keep the shared helper's delay in sync with the (bindable) property — callers may
        // change DebounceMilliseconds at runtime without reconstructing this entry.
        debouncer.SetDelay(delay);
        debouncer.Schedule(ct => FireDebouncedAsync(e, ct));
    }

    private void OnCompleted(object? sender, EventArgs e) => FlushImmediate();

    private void OnUnloaded(object? sender, EventArgs e) => CancelPending();

    private MostaqlK.Core.Debouncer EnsureDebouncer(TimeSpan delay)
    {
        var current = Volatile.Read(ref _debouncer);
        if (current is not null)
        {
            return current;
        }

        var created = new MostaqlK.Core.Debouncer(delay);
        var existing = Interlocked.CompareExchange(ref _debouncer, created, null);
        if (existing is not null)
        {
            created.Dispose();
            return existing;
        }

        return created;
    }

    private void CancelPending()
    {
        var previous = Interlocked.Exchange(ref _debouncer, null);
        previous?.Dispose();
    }

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Ignored, Label = "DebouncedEntry_RestartOnKeystroke")]
    private Task FireDebouncedAsync(TextChangedEventArgs e, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.CompletedTask;
        }

        _pendingArgs = null;
        _lastNotifiedText = e.NewTextValue;
        RaiseDebounced(e);
        return Task.CompletedTask;
    }

    private void RaiseDebounced(TextChangedEventArgs e)
    {
        DebouncedTextChanged?.Invoke(this, e);

        if (DebouncedCommand?.CanExecute(e.NewTextValue) == true)
        {
            DebouncedCommand.Execute(e.NewTextValue);
        }
    }
}

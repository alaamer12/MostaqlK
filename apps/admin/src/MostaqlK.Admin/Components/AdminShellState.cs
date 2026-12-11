using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Components;

public enum AdminToastSeverity
{
    Success,
    Information,
    Warning,
    Error
}

public sealed record ToastMessage(Guid Id, NonEmptyString Message, AdminToastSeverity Severity);

public sealed class AdminShellState
{
    public SourceId? Source { get; set; }

    /// <summary>
    /// True when the shell measured a phone-width viewport. Components use it to decide layout that
    /// CSS alone cannot express, such as whether the scope filters start collapsed above the fold.
    /// </summary>
    public PlainBool CompactLayout { get; private set; } = PlainBool.False;

    public event Action? SourceChanged;
    public event Action? RefreshRequested;
    public event Action<NonEmptyString, AdminToastSeverity>? ToastRequested;

    public void SetCompactLayout(PlainBool compact)
    {
        if (CompactLayout != compact)
        {
            CompactLayout = compact;
            CompactLayoutChanged?.Invoke();
        }
    }

    public event Action? CompactLayoutChanged;

    public void SelectSource(SourceId? source) => SetSource(source, refresh: PlainBool.True);

    public void SetSource(SourceId? source, PlainBool refresh)
    {
        var changed = Source != source;
        Source = source;
        if (changed)
        {
            SourceChanged?.Invoke();
        }

        if (refresh.Value)
        {
            RefreshRequested?.Invoke();
        }
    }

    public void Refresh()
    {
        RefreshRequested?.Invoke();
    }

    public void Notify(NonEmptyString message, AdminToastSeverity severity = AdminToastSeverity.Information)
    {
        ToastRequested?.Invoke(message, severity);
    }
}

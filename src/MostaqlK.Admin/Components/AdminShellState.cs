namespace MostaqlK.Admin.Components;

public enum AdminToastSeverity
{
    Success,
    Information,
    Warning,
    Error
}

public sealed record ToastMessage(Guid Id, string Message, AdminToastSeverity Severity);

public sealed class AdminShellState
{
    public string? Source { get; set; }

    /// <summary>
    /// True when the shell measured a phone-width viewport. Components use it to decide layout that
    /// CSS alone cannot express, such as whether the scope filters start collapsed above the fold.
    /// </summary>
    public bool CompactLayout { get; private set; }

    public event Action? SourceChanged;
    public event Action? RefreshRequested;
    public event Action<string, AdminToastSeverity>? ToastRequested;

    public void SetCompactLayout(bool compact)
    {
        if (CompactLayout != compact)
        {
            CompactLayout = compact;
            CompactLayoutChanged?.Invoke();
        }
    }

    public event Action? CompactLayoutChanged;

    public void SelectSource(string? source) => SetSource(source, refresh: true);

    public void SetSource(string? source, bool refresh)
    {
        var normalized = string.IsNullOrWhiteSpace(source) || source == "all" ? null : source;
        var changed = !string.Equals(Source, normalized, StringComparison.Ordinal);
        Source = normalized;
        if (changed)
        {
            SourceChanged?.Invoke();
        }

        if (refresh)
        {
            RefreshRequested?.Invoke();
        }
    }

    public void Refresh()
    {
        RefreshRequested?.Invoke();
    }

    public void Notify(string message, AdminToastSeverity severity = AdminToastSeverity.Information)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            ToastRequested?.Invoke(message, severity);
        }
    }
}

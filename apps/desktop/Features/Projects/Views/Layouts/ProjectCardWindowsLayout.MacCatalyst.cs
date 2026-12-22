namespace MostaqlK.Features.Projects.Views.Layouts;

/// <summary>
/// MacCatalyst half of the project-card layout: <see cref="SetRowCursorCore"/> is a WinUI
/// ProtectedCursor hook — MacCatalyst has no cursor-affordance parity yet, so it stays a no-op.
/// </summary>
public partial class ProjectCardWindowsLayout
{
    partial void SetRowCursorCore(bool hand)
    {
        // No-op: pointer cursors are Windows-only; see the declaration comment.
    }
}

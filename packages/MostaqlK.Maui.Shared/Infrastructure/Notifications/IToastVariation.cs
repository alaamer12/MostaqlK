using MostaqlK.Core;
using MostaqlK.Models;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Notifications;

/// <summary>
/// Defines a variation of the Windows toast notification implementation.
/// Part of the "winToast-logic" refactoring to support multiple notification backends.
/// </summary>
public interface IToastVariation
{
    /// <summary>
    /// Performs one-time registration or initialization for this variation.
    /// </summary>
    public void EnsureRegistered();

    /// <summary>
    /// Sends a toast notification for the specified batch of projects.
    /// </summary>
    public Task<Result<PlainBool>> SendAsync(IReadOnlyList<ProjectSummary> projects);
}

using MostaqlK.Core;
using MostaqlK.Models;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services;

/// <summary>
/// Mobile fallback implementation of <see cref="INotificationSender"/> until native Android/iOS push
/// notification delivery is wired; keeps <see cref="NotificationDispatcher"/> unread history and
/// in-app badge counts fully operational.
/// </summary>
public sealed class MobileNotificationSender : INotificationSender
{
    /// <inheritdoc />
    public Task<Result<PlainBool>> SendAsync(IReadOnlyList<ProjectSummary> projects, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(projects);

        InteractionLogger.Mark(
            PlainString.From("MobileNotificationSender.SendAsync"),
            PlainString.From("A"),
            new { count = projects.Count });

        return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
    }
}

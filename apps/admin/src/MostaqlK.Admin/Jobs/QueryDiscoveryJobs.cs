using Hangfire.Server;
using MostaqlK.Admin.Services;

namespace MostaqlK.Admin.Jobs;

/// <summary>
/// Hangfire entry point for the saved-search query scheduler: one tick polls the batch of
/// due <c>api_saved_queries</c> rows through <see cref="SavedQueryPoller"/>. All fencing,
/// rate budgeting, and failure accounting live in the poller — this class only adapts the
/// Hangfire signature.
/// </summary>
public sealed class QueryDiscoveryJobs(SavedQueryPoller poller)
{
    public Task QueryDiscoveryDispatcher(PerformContext? context, CancellationToken cancellationToken) =>
        poller.PollDueAsync(cancellationToken);
}

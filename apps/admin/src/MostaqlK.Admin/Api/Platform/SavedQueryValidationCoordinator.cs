using System.Collections.Concurrent;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Runs saved-query validation pings OFF the HTTP request path. A live listing fetch queues
/// behind the source's serialized request gate (<c>WaitForDiscoveryAsync</c>) and can
/// legitimately take minutes under ingestion contention — far beyond any sane client timeout.
/// The module therefore answers <c>POST /queries</c> with <c>202 validating</c> immediately and
/// consumers re-poll the same endpoint until the row reaches <c>active</c> or the query is
/// refused.
/// <para>
/// State is deliberately in-memory: a restart simply re-validates on the next poll (the ping
/// is idempotent and rate-budgeted), and a refused query is re-pinged once per
/// <see cref="RejectedCacheTtl"/> — bounded, never a hammer. Validation tasks are never
/// observed for exceptions; every outcome is recorded in the dictionaries below.
/// </para>
/// </summary>
public sealed class SavedQueryValidationCoordinator(
    SavedQueryValidator validator,
    SavedQueryStore store,
    TimeProvider timeProvider,
    ILogger<SavedQueryValidationCoordinator> logger)
{
    /// <summary>
    /// How long a refused validation suppresses re-pings for the same query hash. Long enough
    /// to cover a consumer's whole poll window (the bot gives up after ~3 minutes), short
    /// enough that a transient site failure self-heals without operator intervention.
    /// </summary>
    private static readonly TimeSpan RejectedCacheTtl = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<string, DateTimeOffset> _rejectedAt = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Task> _inFlight = new(StringComparer.Ordinal);
    private readonly System.Threading.Lock _gate = new();

    /// <summary>Coarse lifecycle the module maps onto HTTP: still working, refused, or unknown.</summary>
    public enum QueryValidationState
    {
        /// <summary>No validation running and no recent refusal — safe to start one.</summary>
        None,

        /// <summary>A validation ping is in flight for this hash.</summary>
        Validating,

        /// <summary>The last validation refused this hash within <see cref="RejectedCacheTtl"/>.</summary>
        Rejected,
    }

    public QueryValidationState GetState(string queryHash)
    {
        if (_inFlight.ContainsKey(queryHash))
        {
            return QueryValidationState.Validating;
        }

        if (_rejectedAt.TryGetValue(queryHash, out var rejectedAt)
            && timeProvider.GetUtcNow() - rejectedAt < RejectedCacheTtl)
        {
            return QueryValidationState.Rejected;
        }

        if (_rejectedAt.Count > 0)
        {
            // Opportunistic sweep so the cache cannot grow unboundedly on hostile input.
            var cutoff = timeProvider.GetUtcNow() - RejectedCacheTtl;
            foreach (var (hash, at) in _rejectedAt)
            {
                if (at < cutoff)
                {
                    _rejectedAt.TryRemove(hash, out _);
                }
            }
        }

        return QueryValidationState.None;
    }

    /// <summary>
    /// Starts (or joins) the background validation for <paramref name="query"/>. Dedup is by
    /// query hash: N consumers pasting the same query share one ping. The returned task is
    /// hot — callers must not await it on the request path.
    /// </summary>
    public Task EnsureStarted(SavedQueryInput query)
    {
        ArgumentNullException.ThrowIfNull(query);
        // The dict slot is claimed BEFORE the work starts: a fast-completing validation
        // (e.g. disabled source returns synchronously) must still remove its own entry —
        // registering after the fact would leave a completed task marked "validating"
        // forever. The TCS keeps the stored task non-faulting; nobody observes it.
        lock (_gate)
        {
            if (_inFlight.TryGetValue(query.QueryHash, out var running))
            {
                return running;
            }

            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _inFlight[query.QueryHash] = completion.Task;
            _ = RunAsync(query, completion);
            return completion.Task;
        }
    }

    private async Task RunAsync(SavedQueryInput query, TaskCompletionSource completion)
    {
        try
        {
            var validation = await validator.ValidateAsync(query, CancellationToken.None)
                .ConfigureAwait(false);

            if (validation.Accepted.Value)
            {
                await store.UpsertAsync(
                    query, PlainBool.True, validation.ProjectCount, CancellationToken.None)
                    .ConfigureAwait(false);
                _rejectedAt.TryRemove(query.QueryHash, out _);
            }
            else
            {
                _rejectedAt[query.QueryHash] = timeProvider.GetUtcNow();
            }
        }
        catch (Exception exception)
        {
            // Infrastructure failure (rate limiter, DB, unexpected): NOT a query refusal —
            // leave no rejected-cache entry so the next poll retries the ping.
            logger.LogWarning(exception,
                "Saved-query validation for {Source} failed with an infrastructure error; will retry on next poll.",
                query.Source);
        }
        finally
        {
            _inFlight.TryRemove(query.QueryHash, out _);
            completion.TrySetResult();
        }
    }
}

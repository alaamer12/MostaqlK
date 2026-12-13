using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services.Pipeline;

/// <summary>
/// Fail-closed readiness gate: every source network path awaits it before it reads a cookie or sends a
/// request, so settings, schema, secrets and cookie jars are initialized first. A failed initialization
/// is reported once and then retried by the next wait — one transient cookie-store fault must not
/// decide that the pipeline is dead for the rest of the process.
/// </summary>
public sealed class SourceReadiness
{
    private readonly Lock _gate = new();
    private Func<Task>? _initialize;
    private Task? _initialization;
    private Task? _faultReported;

    public void Initialize(Func<Task> initialize)
    {
        ArgumentNullException.ThrowIfNull(initialize);
        lock (_gate)
        {
            _initialize ??= initialize;
            _initialization ??= Task.Run(_initialize);
        }
    }

    public async Task WaitAsync(CancellationToken cancellationToken = default)
    {
        Task initialization;
        lock (_gate)
        {
            if (_initialize is null)
            {
                throw new InvalidOperationException("Source readiness has not been initialized.");
            }

            initialization = _initialization ??= Task.Run(_initialize, CancellationToken.None);
        }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await initialization.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Whatever the reason this attempt did not complete, it must not stay cached: a waiter that
            // was cancelled while the attempt faulted would otherwise replay that exception into every
            // later fetch and the pipeline would stay dead for the rest of the process.
            lock (_gate)
            {
                if (ReferenceEquals(_initialization, initialization))
                {
                    _initialization = null;
                }
            }

            if (!cancellationToken.IsCancellationRequested)
            {
                ReportOnce(initialization, ex);
            }

            throw;
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    private void ReportOnce(Task initialization, Exception exception)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_faultReported, initialization))
            {
                return;
            }

            _faultReported = initialization;
        }

        EngineCrashReporter.Report(PlainString.From("SourceReadiness.Initialize"), exception);
    }
}

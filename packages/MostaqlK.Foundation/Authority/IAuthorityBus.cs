namespace MostaqlK.Core.Authority;

/// <summary>
/// Neutral intra-application authority channel decoupling authoritative state writers (settings,
/// enablement, cookie management, feature flag overrides) from live local enforcers (background
/// ingestion pipelines, notification dispatchers, UI subscribers).
/// </summary>
public interface IAuthorityBus
{
    /// <summary>
    /// Publishes an immutable authority signal to all active subscribers registered for
    /// <typeparamref name="TSignal"/>.
    /// </summary>
    /// <typeparam name="TSignal">Concrete signal payload type.</typeparam>
    /// <param name="signal">Signal payload to dispatch.</param>
    public void Publish<TSignal>(TSignal signal) where TSignal : IAuthoritySignal;

    /// <summary>
    /// Registers a subscriber for signals of type <typeparamref name="TSignal"/> and returns a
    /// disposable handle that removes the subscription cleanly.
    /// </summary>
    /// <typeparam name="TSignal">Concrete signal payload type.</typeparam>
    /// <param name="handler">Callback invoked inside a fault-isolated dispatch envelope.</param>
    /// <returns>An <see cref="IDisposable"/> token that detaches the handler on disposal.</returns>
    public IDisposable Subscribe<TSignal>(Action<AuthorityEnvelope<TSignal>> handler) where TSignal : IAuthoritySignal;
}

using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Http.Transport;

/// <summary>
/// One concrete transport rung behind the ladder dispatch matrix. Plugins perform a SINGLE
/// request/response exchange: no redirects, no URL policy, no body-cap enforcement beyond what
/// <see cref="TransportSendRequest.MaxBodyBytes"/> declares — Ladder A owns all of that.
/// Errors are values: a failing plugin returns <see cref="Result{T}.Err"/> whose
/// <see cref="DomainError"/> <see cref="HttpFailurePolicy.ClassifyTransport"/> maps to a
/// <see cref="TransportSignalKind"/>.
/// </summary>
public interface ITransportPlugin
{
    /// <summary>The concrete tier this plugin serves (<see cref="EffectiveTransportTier"/> — <c>Auto</c> can never appear).</summary>
    public EffectiveTransportTier Tier { get; }

    /// <summary>Cost units charged per attempt against the ladder budget (<c>Requests</c>=1, <c>Cffi</c>=3).</summary>
    public TransportCostUnits CostUnits { get; }

    /// <summary>False when the host cannot serve this tier (e.g. no Cffi engine) — the rung is skipped, never crashed.</summary>
    public PlainBool IsAvailable { get; }

    /// <summary>Bounded retries allowed on the same rung for retryable signals.</summary>
    public NonNegativeInt MaxRetries { get; }

    /// <summary>Sends one request and returns the bounded response, or a classifiable <see cref="DomainError"/>.</summary>
    public Task<Result<TransportSendResponse>> SendAsync(
        ISourceDescriptor descriptor,
        TransportSendRequest request,
        CancellationToken cancellationToken);
}

/// <summary>
/// Host-provided browser TLS/H2 impersonation engine consumed by <see cref="CffiTransportPlugin"/>.
/// Each host ships exactly one adapter (Admin linux-x64 native <c>.so</c>, Desktop Windows
/// <c>.dll</c>, iOS/MacCatalyst <c>NSUrlSessionHandler</c>, Android
/// <c>AndroidMessageHandler</c>) plus <see cref="UnavailableCffiHttpEngine"/> as the honest
/// fallback. Runtime never references a vendor package — <c>TransportVendorImportWallGate</c>
/// enforces the seam.
/// </summary>
public interface ICffiHttpEngine : IAsyncDisposable
{
    /// <summary>False when this host has no engine (e.g. unavailable adapter) — Auto degrades per TR-003, mandatory Cffi fails TR-004.</summary>
    public PlainBool IsAvailable { get; }

    /// <summary>The impersonation profiles this engine can actually serve.</summary>
    public IReadOnlyList<ImpersonationProfile> SupportedProfiles { get; }

    /// <summary>Performs one impersonated exchange; errors are values classifiable by <see cref="HttpFailurePolicy.ClassifyTransport"/>.</summary>
    public Task<Result<TransportSendResponse>> SendAsync(
        ISourceDescriptor descriptor,
        TransportSendRequest request,
        ImpersonationProfile profile,
        CancellationToken cancellationToken);
}

/// <summary>
/// The honest fallback engine: reports itself unavailable so <c>Auto</c> degrades to
/// <c>Requests</c>-only (TR-003) and mandatory <c>Cffi</c> fails cleanly (TR-004) instead of
/// crashing at first use.
/// </summary>
public sealed class UnavailableCffiHttpEngine : ICffiHttpEngine
{
    /// <summary>Shared singleton — the unavailable engine is stateless.</summary>
    public static UnavailableCffiHttpEngine Instance { get; } = new();

    private UnavailableCffiHttpEngine()
    {
    }

    /// <inheritdoc />
    public PlainBool IsAvailable => PlainBool.False;

    /// <inheritdoc />
    public IReadOnlyList<ImpersonationProfile> SupportedProfiles { get; } = [];

    /// <inheritdoc />
    public Task<Result<TransportSendResponse>> SendAsync(
        ISourceDescriptor descriptor,
        TransportSendRequest request,
        ImpersonationProfile profile,
        CancellationToken cancellationToken)
        => Task.FromResult(Result<TransportSendResponse>.Err(
            TransportErrors.CffiEngineFailure(
                new InvalidOperationException("No ICffiHttpEngine is available on this host."),
                descriptor.DisplayNameLatin)));

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>
/// OCP seam for source-bespoke transports (<see cref="TransportTier.Custom"/>): a source module
/// contributes exactly one plugin keyed by <see cref="TransportPluginKey"/>; the registry fails
/// loudly (TR-002) on duplicates and the pipeline fails loudly (TR-001) on missing keys. Sources
/// never edit pipeline, registry, or host code to add a Custom transport.
/// </summary>
public interface ISourceTransportContribution
{
    /// <summary>The plugin key this contribution serves (<c>^[a-z0-9_.-]{3,64}$</c>).</summary>
    public TransportPluginKey Key { get; }

    /// <summary>Builds the plugin instance for <paramref name="descriptor"/> (per-source construction is allowed).</summary>
    public ITransportPlugin CreatePlugin(ISourceDescriptor descriptor);
}

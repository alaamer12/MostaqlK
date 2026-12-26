using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Services.Pipeline;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Http.Transport;

/// <summary>
/// Minimal per-source <see cref="ISourceRequestGate"/> for hosts without the Admin
/// <c>SourceRateController</c> (Desktop/Mobile): a single <see cref="TokenBucketRateLimiter"/>
/// paced at the descriptor's <see cref="ISourceDescriptor.DefaultRequestsPerMinute"/> so the
/// pipeline's <c>budget.rate_gate</c> rung is live on every host, not silently skipped.
/// </summary>
public sealed class DescriptorRequestGate : ISourceRequestGate
{
    private readonly TokenBucketRateLimiter _limiter;

    /// <summary>Creates the gate at <paramref name="descriptor"/>'s declared default RPM.</summary>
    public DescriptorRequestGate(ISourceDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        _limiter = new TokenBucketRateLimiter(descriptor.DefaultRequestsPerMinute, PlainBool.True);
    }

    /// <inheritdoc />
    public Task WaitAsync(SourceRequestKind kind, CancellationToken cancellationToken = default) =>
        _limiter.WaitForTokenAsync(cancellationToken);
}

/// <summary>
/// Startup bootstrap that registers a <see cref="DescriptorRequestGate"/> for every source in
/// the <see cref="SourceRegistry"/>. Resolved eagerly by the MAUI hosts right after
/// <c>builder.Build()</c> (same pattern as <c>SourcePipelineOrchestrator</c>) so gates exist
/// before the first fetch — registration is idempotent per factory instance.
/// </summary>
public sealed class SourceRequestGateBootstrap
{
    /// <summary>Registers one gate per registered source descriptor.</summary>
    public SourceRequestGateBootstrap(IHttpClientPolicyFactory policies, SourceRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(policies);
        ArgumentNullException.ThrowIfNull(registry);

        foreach (var descriptor in registry.All)
        {
            policies.RegisterRequestGate(descriptor.Id, new DescriptorRequestGate(descriptor));
        }
    }
}

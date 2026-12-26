using MostaqlK.Types.Brands;

namespace MostaqlK.Core.Access;

/// <summary>
/// Cross-surface read facade over the access vessel (ADR-0021). Hosts compose the
/// <see cref="AccessPipeline"/> once at the composition root and register this
/// facade as a singleton; UI and services ask for an <see cref="AccessVerdict"/>
/// by supplying an <see cref="AccessContext"/> and never see souls, probes, or
/// the pipeline itself (FacadeBoundaryGate G10).
/// </summary>
public interface IAccessVerdictFacade
{
    /// <summary>
    /// Runs the fixed-tier soul ladder for <paramref name="context"/> and returns
    /// the verdict plus audit trail. Never throws for denied access — denials are
    /// verdicts; only malformed pipeline/context input throws.
    /// </summary>
    public AccessVerdict Evaluate(AccessContext context);
}

/// <summary><see cref="IAccessVerdictFacade"/> backed by a prebuilt <see cref="AccessPipeline"/>.</summary>
public sealed class AccessVerdictFacade : IAccessVerdictFacade
{
    private readonly AccessPipeline _pipeline;

    /// <summary>Initializes the facade over <paramref name="pipeline"/>.</summary>
    public AccessVerdictFacade(AccessPipeline pipeline)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        _pipeline = pipeline;
    }

    /// <inheritdoc />
    public AccessVerdict Evaluate(AccessContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return _pipeline.Evaluate(context);
    }
}

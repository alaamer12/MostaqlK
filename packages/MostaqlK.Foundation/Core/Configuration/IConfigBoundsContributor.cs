using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Configuration;

/// <summary>
/// OCP seam for bound layers that are not the surface envelope or the user
/// value: System safety guardrails, per-source tolerance, Channel ×
/// Environment policy, and Plan entitlement bounds. Implementations are pure
/// — <see cref="GetConstraints"/> performs zero I/O and reads only the
/// materialized request.
/// </summary>
public interface IConfigBoundsContributor
{
    /// <summary>The layer this contributor speaks for.</summary>
    public BoundLimitingLayer Layer { get; }

    /// <summary>Returns this layer's bound rows applicable to <paramref name="request"/>.</summary>
    public IReadOnlyList<ConfigBoundConstraint> GetConstraints(ConfigResolutionRequest request);
}

/// <summary>
/// Plan-layer contributor: projects <see cref="ConfigResolutionRequest.Entitlement"/>'s
/// <c>ConfigBounds</c> into plan-layer constraints. Domain-pure — the snapshot
/// already carries per-setting <see cref="NumericBound"/> rows; this adapter
/// only stamps the layer and remediation fields.
/// </summary>
public sealed class PlanConfigBoundsContributor : IConfigBoundsContributor
{
    /// <inheritdoc />
    public BoundLimitingLayer Layer => BoundLimitingLayer.Plan;

    /// <inheritdoc />
    public IReadOnlyList<ConfigBoundConstraint> GetConstraints(ConfigResolutionRequest request)
    {
        if (request.Entitlement is null)
        {
            return [];
        }

        var rows = new List<ConfigBoundConstraint>();
        var reason = BoundReasonCode.From(PlainString.From("plan_entitlement"));

        if (request.Entitlement.ScopedConfigBounds is { Count: > 0 } scopedBounds)
        {
            foreach (var entry in scopedBounds)
            {
                if (entry.Key != request.Key)
                {
                    continue;
                }

                if (entry.Surface is { } surface && surface != request.Surface)
                {
                    continue;
                }

                if (entry.Source is { } source && source != request.Source)
                {
                    continue;
                }

                rows.Add(new ConfigBoundConstraint(
                    BoundLimitingLayer.Plan,
                    entry.Key,
                    entry.Bound,
                    reason,
                    EnvelopeId: null,
                    RequiredPlan: entry.RequiredPlan,
                    UpgradeActionKey: entry.UpgradeActionKey,
                    Message: entry.Message));
            }

            return rows;
        }

        foreach (var (key, bound) in request.Entitlement.ConfigBounds)
        {
            if (key != request.Key)
            {
                continue;
            }

            // The snapshot's plan is the plan IMPOSED, not the plan that lifts the bound —
            // RequiredPlan stays null so the outcome never claims a wrong upgrade target.
            rows.Add(new ConfigBoundConstraint(
                BoundLimitingLayer.Plan,
                key,
                bound,
                reason));
        }

        return rows;
    }
}

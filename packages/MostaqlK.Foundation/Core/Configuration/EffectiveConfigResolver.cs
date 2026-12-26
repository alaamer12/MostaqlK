using MostaqlK.Core.Access;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Configuration;

/// <summary>
/// The six-layer configuration-bounds engine. Intersects every bound
/// constraint applicable to a setting — System safety, Source tolerance,
/// Surface envelope, Channel × Environment, Plan entitlement — via
/// <c>EffectiveMin = max(Mins)</c>, <c>EffectiveMax = min(Maxes)</c>, clamps
/// the requested value, and attributes the binding layer with safety-first
/// tie-breaking. Disjoint intervals fail closed per
/// <see cref="ConfigBoundDirection"/>. Pure: zero I/O, zero clocks.
/// </summary>
public sealed class EffectiveConfigResolver
{
    private readonly IReadOnlyList<IConfigBoundsContributor> _contributors;
    private readonly IReadOnlyList<ISurfaceConfigEnvelope> _envelopes;

    /// <summary>
    /// Creates a resolver.
    /// </summary>
    /// <param name="contributors">Bound-layer contributors (System, Source, ChannelEnvironment, Plan, ...).</param>
    /// <param name="envelopes">Surface envelopes; the one matching <see cref="ConfigResolutionRequest.Surface"/> contributes the Surface layer.</param>
    /// <exception cref="ArgumentException">Two envelopes claim the same surface.</exception>
    public EffectiveConfigResolver(
        IEnumerable<IConfigBoundsContributor> contributors,
        IEnumerable<ISurfaceConfigEnvelope>? envelopes = null)
    {
        _contributors = contributors?.ToList() ?? throw new ArgumentNullException(nameof(contributors));
        _envelopes = envelopes?.ToList() ?? [];
        var duplicate = _envelopes
            .GroupBy(e => e.Surface)
            .FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new ArgumentException($"Duplicate surface config envelope for '{duplicate.Key}'.", nameof(envelopes));
        }
    }

    /// <summary>Resolves <paramref name="request"/> into an effective value with provenance.</summary>
    public EffectiveNumericResolution Resolve(ConfigResolutionRequest request)
    {
        var constraints = CollectConstraints(request);
        var mins = constraints.Where(c => c.Bound.Min.HasValue).ToList();
        var maxs = constraints.Where(c => c.Bound.Max.HasValue).ToList();

        PlainInt? effectiveMin = mins.Count == 0 ? null : PlainInt.From(mins.Max(c => c.Bound.Min!.Value.Value));
        PlainInt? effectiveMax = maxs.Count == 0 ? null : PlainInt.From(maxs.Min(c => c.Bound.Max!.Value.Value));

        if (effectiveMin.HasValue && effectiveMax.HasValue && effectiveMin.Value.Value > effectiveMax.Value.Value)
        {
            // Tie-break: equal bound values attribute to the lowest-ordinal (highest-safety) layer.
            var minOwner = mins
                .Where(c => c.Bound.Min == effectiveMin)
                .OrderBy(c => (int)c.Layer)
                .First();
            var maxOwner = maxs
                .Where(c => c.Bound.Max == effectiveMax)
                .OrderBy(c => (int)c.Layer)
                .First();
            return Disjoint(request, constraints, effectiveMin.Value, effectiveMax.Value, minOwner, maxOwner);
        }

        // Tie-break: equal bound values attribute to the lowest-ordinal (highest-safety) layer.
        var minBinding = mins
            .Where(c => c.Bound.Min == effectiveMin)
            .OrderBy(c => (int)c.Layer)
            .FirstOrDefault();
        var maxBinding = maxs
            .Where(c => c.Bound.Max == effectiveMax)
            .OrderBy(c => (int)c.Layer)
            .FirstOrDefault();

        var requested = request.Requested.Value;
        var lo = effectiveMin?.Value ?? int.MinValue;
        var hi = effectiveMax?.Value ?? int.MaxValue;
        var effectiveValue = Math.Clamp(requested, lo, hi);
        var effective = PlainInt.From(effectiveValue);

        if (effectiveValue == requested)
        {
            return new EffectiveNumericResolution(
                request.Key, request.Requested, effective, effectiveMin, effectiveMax,
                BoundLimitingLayer.User, ConfigClampOutcome.Unclamped, constraints);
        }

        // The binding side is whichever bound the requested value crossed.
        var binding = requested < lo ? minBinding! : maxBinding!;
        return new EffectiveNumericResolution(
            request.Key, request.Requested, effective, effectiveMin, effectiveMax,
            binding.Layer, OutcomeFor(binding), constraints);
    }

    private List<ConfigBoundConstraint> CollectConstraints(ConfigResolutionRequest request)
    {
        var rows = new List<ConfigBoundConstraint>();
        foreach (var contributor in _contributors)
        {
            foreach (var constraint in contributor.GetConstraints(request))
            {
                if (constraint.Key == request.Key)
                {
                    rows.Add(constraint);
                }
            }
        }

        var envelope = _envelopes.FirstOrDefault(e => e.Surface == request.Surface);
        if (envelope is not null)
        {
            foreach (var bound in envelope.Bounds)
            {
                if (bound.Key == request.Key && bound.Layer == BoundLimitingLayer.Surface)
                {
                    rows.Add(bound with { EnvelopeId = envelope.Id });
                }
            }
        }

        return rows;
    }

    private static ConfigClampOutcome OutcomeFor(ConfigBoundConstraint binding)
    {
        return binding.Layer switch
        {
            BoundLimitingLayer.Surface => new ConfigClampOutcome.ConfigClampedBySurface(
                binding.EnvelopeId ?? throw new InvalidOperationException(
                    "Surface-layer constraint reached the outcome mapper without an EnvelopeId."),
                binding.ReasonCode, binding.Message),
            BoundLimitingLayer.Plan => new ConfigClampOutcome.ConfigClampedByPlan(
                binding.RequiredPlan, binding.UpgradeActionKey, binding.Message),
            _ => new ConfigClampOutcome.ConfigClampedBySafety(binding.Layer, binding.ReasonCode, binding.Message),
        };
    }

    private static EffectiveNumericResolution Disjoint(
        ConfigResolutionRequest request,
        List<ConfigBoundConstraint> constraints,
        PlainInt effectiveMin,
        PlainInt effectiveMax,
        ConfigBoundConstraint minOwner,
        ConfigBoundConstraint maxOwner)
    {
        var reason = BoundReasonCode.From(PlainString.From("disjoint_bounds"));
        var outcome = new ConfigClampOutcome.ConfigDisjointFallback(minOwner.Layer, maxOwner.Layer, reason);
        // Fail closed: rates/concurrency take the lowest ceiling; intervals take
        // the highest floor — whichever side exists wins per direction.
        var effective = request.Direction == ConfigBoundDirection.LowerIsSafer
            ? effectiveMax
            : effectiveMin;

        return new EffectiveNumericResolution(
            request.Key, request.Requested, effective, effectiveMin, effectiveMax,
            request.Direction == ConfigBoundDirection.LowerIsSafer ? maxOwner.Layer : minOwner.Layer,
            outcome, constraints);
    }
}

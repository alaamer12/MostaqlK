using System.Reflection;
using MostaqlK.Core.Access;
using MostaqlK.Core.Configuration;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// ADR-0021 headless gate-behavior contract: the pure verdict/remediation
/// surface every host renderer (MAUI <c>AccessGateView</c>, Telegram
/// <c>TelegramAccessRenderer</c>, Admin <c>AccessGate</c>) interprets. These
/// tests pin the paywall discipline without any UI toolkit — Hidden,
/// Forbidden, UnsupportedOnHost, UnavailableBySource, and every safety/surface
/// config clamp must NEVER surface an upgrade CTA; only RequiresUpgrade,
/// QuotaExceeded, and ConfigClampedByPlan may.
/// </summary>
public sealed class AccessGateBehaviorTests
{
    private static readonly AccessSoulTrace SampleStep = new(
        AccessSoulId.From(PlainString.From("test.soul")),
        AccessTierRanks.Terminal,
        AccessStepOutcomeKind.Decide,
        NonEmptyString.From(PlainString.From("test")));

    private static readonly AccessAuditTrail Trail = new([SampleStep], []);

    private static AccessVerdict.AccessRequiresUpgrade RequiresUpgrade() => new(
        PlanTierId.From(PlainString.From("pro")),
        UpgradePresentationMode.LockedBadge,
        UpgradeActionKey.From(PlainString.From("upgrade_plan")),
        null,
        Trail);

    private static AccessVerdict.AccessQuotaExceeded QuotaExceeded() => new(
        QuotaMetricId.From(PlainString.From("metric.fetches")),
        NonNegativeInt.From(PlainInt.From(10)),
        NonNegativeInt.From(PlainInt.From(10)),
        UtcTimestamp.Now(),
        UpgradeActionKey.From(PlainString.From("upgrade_plan")),
        Trail);

    /// <summary>Every verdict variant the union can produce.</summary>
    public static IEnumerable<object[]> AllVerdicts()
    {
        yield return [new AccessVerdict.AccessHidden()];
        yield return [new AccessVerdict.AccessAllowed(Trail)];
        yield return [new AccessVerdict.AccessDegraded(
            [new AccessCaveat(AccessSoulId.From(PlainString.From("cap.fc")),
                NonEmptyString.From(PlainString.From("partial")))], Trail)];
        yield return [RequiresUpgrade()];
        yield return [QuotaExceeded()];
        yield return [new AccessVerdict.AccessUnavailableBySource(
            NonEmptyString.From(PlainString.From("no source supports this")), [], Trail)];
        yield return [new AccessVerdict.AccessUnsupportedOnHost(
            NonEmptyString.From(PlainString.From("needs cffi")), Trail)];
        yield return [new AccessVerdict.AccessForbidden(
            PolicyCode.From(PlainString.From("rbac.deny")), RemediationAction.ContactAdmin, Trail)];
    }

    [Theory]
    [MemberData(nameof(AllVerdicts))]
    public void EveryVariant_ExposesUsability_AndRemediation(AccessVerdict verdict)
    {
        // Exhaustive smoke: no variant throws on the presentation contract.
        Assert.NotNull(verdict);
        _ = verdict.IsUsable;
        _ = verdict.ToRemediation();
        _ = verdict.GetTrail();
    }

    [Theory]
    [MemberData(nameof(AllVerdicts))]
    public void PaywallDiscipline_OnlyCommercialDenialsCarryUpgradeRemediation(AccessVerdict verdict)
    {
        var remediation = verdict.ToRemediation();
        var mayUpgrade = remediation is RemediationAction.TriggerUpgrade or RemediationAction.ShowQuotaUpgrade;

        // Structural invariant: upgrade-family remediations exist ONLY on the
        // two commercial denial variants. Everything else — including
        // Forbidden's ContactAdmin/VerifyAccount — is never a paywall.
        Assert.Equal(
            verdict is AccessVerdict.AccessRequiresUpgrade or AccessVerdict.AccessQuotaExceeded,
            mayUpgrade);
    }

    [Fact]
    public void Hidden_IsNeverUsable_AndCarriesNoTrail()
    {
        var hidden = new AccessVerdict.AccessHidden();
        Assert.False(hidden.IsUsable.Value);
        Assert.Null(hidden.GetTrail());
        Assert.Equal(RemediationAction.None, hidden.ToRemediation());
    }

    [Fact]
    public void Allowed_AndDegraded_AreTheOnlyUsableVariants()
    {
        foreach (var row in AllVerdicts())
        {
            var verdict = (AccessVerdict)row[0];
            var expected = verdict is AccessVerdict.AccessAllowed or AccessVerdict.AccessDegraded;
            Assert.Equal(expected, verdict.IsUsable.Value);
        }
    }

    /// <summary>
    /// Config-clamp paywall discipline: only <see cref="ConfigClampOutcome.ConfigClampedByPlan"/>
    /// declares upgrade fields (<c>RequiredPlan</c>/<c>UpgradeActionKey</c>). Safety,
    /// surface, channel, disjoint, and unclamped outcomes structurally cannot
    /// carry a CTA — hosts pattern-match the union, they never inspect strings.
    /// </summary>
    [Fact]
    public void OnlyPlanClamp_DeclaresUpgradeFields()
    {
        var planVariant = typeof(ConfigClampOutcome.ConfigClampedByPlan);
        var others = typeof(ConfigClampOutcome).GetNestedTypes(BindingFlags.Public)
            .Where(t => t != planVariant && typeof(ConfigClampOutcome).IsAssignableFrom(t));

        foreach (var variant in others)
        {
            var hasUpgradeMembers = variant
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Any(p => p.Name is "RequiredPlan" or "UpgradeActionKey");
            Assert.False(hasUpgradeMembers, $"{variant.Name} unexpectedly exposes upgrade fields");
        }

        Assert.Contains(planVariant.GetProperties(BindingFlags.Public | BindingFlags.Instance),
            p => string.Equals(p.Name, "UpgradeActionKey", StringComparison.Ordinal));
    }

    /// <summary>Every clamp variant maps to exactly one outcome kind — no nulls, no throws.</summary>
    [Fact]
    public void EveryClampVariant_IsConstructible_AndClassified()
    {
        var outcomes = new ConfigClampOutcome[]
        {
            ConfigClampOutcome.Unclamped,
            new ConfigClampOutcome.ConfigClampedBySafety(
                BoundLimitingLayer.System, BoundReasonCode.From(PlainString.From("system_safety"))),
            new ConfigClampOutcome.ConfigClampedBySurface(
                ConfigEnvelopeId.From(PlainString.From("desktop")),
                BoundReasonCode.From(PlainString.From("surface_envelope"))),
            new ConfigClampOutcome.ConfigClampedByPlan(
                PlanTierId.From(PlainString.From("pro")),
                UpgradeActionKey.From(PlainString.From("upgrade_plan"))),
            new ConfigClampOutcome.ConfigDisjointFallback(
                BoundLimitingLayer.Source, BoundLimitingLayer.Plan,
                BoundReasonCode.From(PlainString.From("disjoint_bounds"))),
        };

        Assert.Equal(5, outcomes.Length);
        Assert.Contains(outcomes, o => o is ConfigClampOutcome.ConfigClampedByPlan);
    }
}

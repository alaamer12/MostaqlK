using MostaqlK.Core.Capabilities;
using MostaqlK.Core.Environment;
using MostaqlK.Core.FeatureFlags;
using MostaqlK.Runtime.Features.Flags;
using MostaqlK.Sources.Upwork;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Ring 3 — upwork Desktop-Canary E2E proof: the real <see cref="UpworkSource"/>
/// descriptor flows through the real <see cref="MostaqlKFlags.Catalog"/> →
/// <see cref="RuntimeFeatureFlagEvaluator"/> → <see cref="SourcesFeatureFacade"/>
/// chain exactly as the desktop host wires it. The rollout flag
/// (<c>rel.sources.upwork.enabled</c>) ships OFF; enabling it — and only it —
/// surfaces the source, while the <c>ops.sources.module.enabled</c> ancestor
/// ceiling still kills every source at once. Surface/channel scoping is a mount
/// concern (only <c>apps/desktop/MauiProgram.cs</c> calls
/// <c>AddUpworkSource()</c>); this suite proves the flag half of that contract.
/// </summary>
public sealed class UpworkRolloutTests
{
    private static RuntimeFeatureFlagEvaluator DesktopCanaryEvaluator(
        IReadOnlyDictionary<FeatureFlagKey, PlainBool>? overrides = null) =>
        new(
            FeatureSurface.MauiDesktop,
            MostaqlKFlags.Catalog,
            contextFactory: static () => new FlagEvaluationContext(
                FeatureSurface.MauiDesktop,
                ReleaseChannel.Canary,
                EnvironmentContext.Mode),
            runtimeOverrides: overrides,
            readEnv: static _ => null);

    [Fact]
    public void Upwork_source_ships_off_by_default_on_desktop_canary()
    {
        var facade = new SourcesFeatureFacade(DesktopCanaryEvaluator());

        Assert.False(facade.IsSourceEnabled(UpworkSource.Instance.Id).Value);
        // Control: the shipped-on sibling sources stay enabled under the same context.
        Assert.True(facade.IsSourceEnabled(SourceId.From(PlainString.From("mostaql"))).Value);
        Assert.True(facade.IsSourceEnabled(SourceId.From(PlainString.From("nafezly"))).Value);
    }

    [Fact]
    public void Upwork_source_enables_only_when_rollout_flag_is_on()
    {
        var evaluator = DesktopCanaryEvaluator(new Dictionary<FeatureFlagKey, PlainBool>
        {
            [MostaqlKFlags.RelSourcesUpwork] = PlainBool.True,
        });
        var facade = new SourcesFeatureFacade(evaluator);

        Assert.True(facade.IsSourceEnabled(UpworkSource.Instance.Id).Value);
        // The decision carries rollout provenance, not a silent default.
        var result = evaluator.Evaluate(MostaqlKFlags.RelSourcesUpwork);
        Assert.Equal(FlagDecisionOrigin.Override, result.Origin);
    }

    [Fact]
    public void Sources_module_kill_switch_cascades_to_upwork()
    {
        var evaluator = DesktopCanaryEvaluator(new Dictionary<FeatureFlagKey, PlainBool>
        {
            [MostaqlKFlags.RelSourcesUpwork] = PlainBool.True,
            [MostaqlKFlags.OpsSourcesModule] = PlainBool.False,
        });
        var facade = new SourcesFeatureFacade(evaluator);

        Assert.False(facade.IsSourcesModuleEnabled.Value);
        Assert.False(facade.IsSourceEnabled(UpworkSource.Instance.Id).Value);
        var result = evaluator.Evaluate(MostaqlKFlags.RelSourcesUpwork);
        Assert.Equal(FlagDecisionOrigin.AncestorCeiling, result.Origin);
    }

    [Fact]
    public void Upwork_descriptor_declares_the_manifest_the_facade_path_consumes()
    {
        // The E2E chain ends at real descriptor data: SourceId, capability manifest,
        // and lexicon are the facts hosts render — none of them branch on the source
        // name in shared code (G1/G7 contract).
        Assert.Equal("upwork", UpworkSource.Instance.Id.AsPlain().Value);
        Assert.True(UpworkSource.Instance.CapabilityManifest.Declarations.Count > 0);
        Assert.True(UpworkSource.Instance.Lexicon.Terms.Count > 0);
        Assert.Equal(TransportTier.Auto, UpworkSource.Instance.Transport.Tier);
    }
}

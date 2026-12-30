using MostaqlK.Core.Access;
using MostaqlK.Core.ConfigBounds;
using MostaqlK.Core.Configuration;
using MostaqlK.Core.Environment;
using MostaqlK.Core.Sources;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// ADR-0021 six-layer bounds golden matrix: the
/// <see cref="EffectiveConfigResolver"/> intersection law across System → Source
/// → Surface → Channel×Environment → Plan → User, including the safety-first
/// tie-break (a plan upgrade is never sold when a safety layer ties the cap)
/// and the disjoint-interval fail-closed path.
/// </summary>
public sealed class EffectiveConfigResolverTests
{
    private static readonly SettingKey Rpm = SettingsKeys.MaxRequestsPerMinute;
    private static readonly BucketSubjectKey Subject = BucketSubjectKey.From(PlainString.From("subject-bounds"));

    private static ConfigResolutionRequest Request(
        int requested,
        FeatureSurface surface,
        SourceId? source = null,
        EntitlementSnapshot? entitlement = null,
        ReleaseChannel channel = ReleaseChannel.Stable,
        EnvironmentMode environment = EnvironmentMode.Production,
        ConfigBoundDirection direction = ConfigBoundDirection.LowerIsSafer) =>
        new(
            Rpm,
            PlainInt.From(requested),
            surface,
            channel,
            environment,
            source,
            entitlement,
            direction);

    private static EntitlementSnapshot PlanWithRpmMax(int maxRpm, string planId = "free") =>
        new(
            Subject,
            PlanTierId.From(PlainString.From(planId)),
            new HashSet<FeatureId>(),
            new Dictionary<SettingKey, NumericBound>
            {
                [Rpm] = new NumericBound(null, PlainInt.From(maxRpm)),
            },
            UtcTimestamp.Now());

    private static EffectiveConfigResolver Resolver(
        IEnumerable<ISurfaceConfigEnvelope>? envelopes = null,
        IEnumerable<IConfigBoundsContributor>? extra = null)
    {
        var contributors = new List<IConfigBoundsContributor>
        {
            new SystemConfigBoundsContributor(),
            new SourceConfigBoundsContributor(id => id == SourceId.Mostaql
                ? MostaqlSource.Instance
                : NafezlySource.Instance),
            new ChannelEnvironmentConfigBoundsContributor(),
            new PlanConfigBoundsContributor(),
        };
        if (extra is not null)
        {
            contributors.AddRange(extra);
        }

        return new EffectiveConfigResolver(
            contributors,
            envelopes ?? SurfaceConfigEnvelopes.All);
    }

    [Fact]
    public void Admin120_X_Nafezly6_X_Requested50_Effective6_ClampedBySafetySource()
    {
        var resolution = Resolver().Resolve(Request(
            requested: 50,
            surface: FeatureSurface.AdminWeb,
            source: SourceId.From(PlainString.From("nafezly"))));

        Assert.Equal(6, resolution.Effective.Value);
        Assert.Equal(BoundLimitingLayer.Source, resolution.LimitingLayer);
        var safety = Assert.IsType<ConfigClampOutcome.ConfigClampedBySafety>(resolution.Outcome);
        Assert.Equal(BoundLimitingLayer.Source, safety.Layer);
    }

    [Fact]
    public void Mobile10_X_Mostaql60_X_Requested30_Effective10_ClampedBySurface()
    {
        var resolution = Resolver().Resolve(Request(
            requested: 30,
            surface: FeatureSurface.MauiAndroid,
            source: SourceId.Mostaql));

        Assert.Equal(10, resolution.Effective.Value);
        Assert.Equal(BoundLimitingLayer.Surface, resolution.LimitingLayer);
        var surface = Assert.IsType<ConfigClampOutcome.ConfigClampedBySurface>(resolution.Outcome);
        Assert.Equal(ConfigEnvelopeId.From(PlainString.From("mobile_android")).ToString(), surface.EnvelopeId.ToString());
    }

    [Fact]
    public void Desktop24_X_Tampered5000_Effective24_ClampedBySurface()
    {
        // A tampered stored value (5000 RPM) can never escape the surface envelope.
        var resolution = Resolver().Resolve(Request(
            requested: 5000,
            surface: FeatureSurface.MauiDesktop,
            source: SourceId.Mostaql));

        Assert.Equal(24, resolution.Effective.Value);
        Assert.Equal(BoundLimitingLayer.Surface, resolution.LimitingLayer);
        Assert.IsType<ConfigClampOutcome.ConfigClampedBySurface>(resolution.Outcome);
    }

    [Fact]
    public void Desktop24_X_Mostaql60_X_PlanFree4_X_Requested15_Effective4_ClampedByPlan()
    {
        var resolution = Resolver().Resolve(Request(
            requested: 15,
            surface: FeatureSurface.MauiDesktop,
            source: SourceId.Mostaql,
            entitlement: PlanWithRpmMax(4)));

        Assert.Equal(4, resolution.Effective.Value);
        Assert.Equal(BoundLimitingLayer.Plan, resolution.LimitingLayer);
        Assert.IsType<ConfigClampOutcome.ConfigClampedByPlan>(resolution.Outcome);
    }

    [Fact]
    public void TieBreak_Source6_Plan6_Requested50_ClampedBySafetySource_NeverPlan()
    {
        // Source max=6 (Nafezly) and Plan max=6 tie the ceiling: safety-first
        // attribution must pick Source — never sell an upgrade that cannot lift the cap.
        var resolution = Resolver().Resolve(Request(
            requested: 50,
            surface: FeatureSurface.AdminWeb,
            source: SourceId.From(PlainString.From("nafezly")),
            entitlement: PlanWithRpmMax(6)));

        Assert.Equal(6, resolution.Effective.Value);
        Assert.Equal(BoundLimitingLayer.Source, resolution.LimitingLayer);
        var safety = Assert.IsType<ConfigClampOutcome.ConfigClampedBySafety>(resolution.Outcome);
        Assert.Equal(BoundLimitingLayer.Source, safety.Layer);
    }

    [Fact]
    public void DisjointInterval_Min20_Vs_Max6_FailsClosed_LowerIsSafer()
    {
        // Channel×Environment declares a 20 RPM floor while the source ceiling
        // is 6 — disjoint. LowerIsSafer (rates) fails closed to the lowest ceiling.
        var channelEnv = new ChannelEnvironmentConfigBoundsContributor(
            new Dictionary<(SettingKey, ReleaseChannel, EnvironmentMode), NumericBound>
            {
                [(Rpm, ReleaseChannel.Stable, EnvironmentMode.Production)] =
                    new NumericBound(PlainInt.From(20), null),
            });

        var resolution = Resolver(extra: [channelEnv]).Resolve(Request(
            requested: 50,
            surface: FeatureSurface.AdminWeb,
            source: SourceId.From(PlainString.From("nafezly"))));

        Assert.Equal(6, resolution.Effective.Value);
        var disjoint = Assert.IsType<ConfigClampOutcome.ConfigDisjointFallback>(resolution.Outcome);
        Assert.Equal(BoundLimitingLayer.ChannelEnvironment, disjoint.MinOwner);
        Assert.Equal(BoundLimitingLayer.Source, disjoint.MaxOwner);
    }

    [Fact]
    public void Unclamped_WhenRequestedInsideEveryLayer()
    {
        var resolution = Resolver().Resolve(Request(
            requested: 20,
            surface: FeatureSurface.MauiDesktop,
            source: SourceId.Mostaql));

        Assert.Equal(20, resolution.Effective.Value);
        Assert.Equal(BoundLimitingLayer.User, resolution.LimitingLayer);
        Assert.IsType<ConfigClampOutcome.ConfigUnclamped>(resolution.Outcome);
    }

    [Fact]
    public void DuplicateSurfaceEnvelopes_ThrowAtConstruction()
    {
        Assert.Throws<ArgumentException>(() => new EffectiveConfigResolver(
            [new SystemConfigBoundsContributor()],
            [SurfaceConfigEnvelopes.Desktop, SurfaceConfigEnvelopes.Desktop]));
    }

    /// <summary>Exposes the resolver's evaluated-constraint provenance for audit assertions.</summary>
    [Fact]
    public void Resolution_CarriesEveryParticipatingConstraint()
    {
        var resolution = Resolver().Resolve(Request(
            requested: 50,
            surface: FeatureSurface.AdminWeb,
            source: SourceId.From(PlainString.From("nafezly"))));

        Assert.Contains(resolution.EvaluatedConstraints, c => c.Layer == BoundLimitingLayer.System);
        Assert.Contains(resolution.EvaluatedConstraints, c => c.Layer == BoundLimitingLayer.Source);
        Assert.Contains(resolution.EvaluatedConstraints, c => c.Layer == BoundLimitingLayer.Surface);
    }

    [Fact]
    public void Telegram_Envelope_PinsRpmAndWorkersToZero()
    {
        var resolution = Resolver().Resolve(Request(
            requested: 10,
            surface: FeatureSurface.TelegramBot,
            source: SourceId.Mostaql));

        Assert.Equal(0, resolution.Effective.Value);
        Assert.Equal(BoundLimitingLayer.Surface, resolution.LimitingLayer);
    }

    [Fact]
    public void DisjointInterval_HigherIsSafer_FailsClosedToMaxFloor()
    {
        var channelEnv = new ChannelEnvironmentConfigBoundsContributor(
            new Dictionary<(SettingKey, ReleaseChannel, EnvironmentMode), NumericBound>
            {
                [(Rpm, ReleaseChannel.Stable, EnvironmentMode.Production)] =
                    new NumericBound(PlainInt.From(20), null),
            });

        var resolution = Resolver(extra: [channelEnv]).Resolve(Request(
            requested: 5,
            surface: FeatureSurface.AdminWeb,
            source: SourceId.From(PlainString.From("nafezly")),
            direction: ConfigBoundDirection.HigherIsSafer));

        Assert.Equal(20, resolution.Effective.Value);
        var disjoint = Assert.IsType<ConfigClampOutcome.ConfigDisjointFallback>(resolution.Outcome);
        Assert.Equal(BoundLimitingLayer.ChannelEnvironment, disjoint.MinOwner);
        Assert.Equal(BoundLimitingLayer.Source, disjoint.MaxOwner);
    }

    [Fact]
    public void ScopedPlanBound_AppliesOnlyToMatchingSurfaceAndSource()
    {
        var scopedEntitlement = new EntitlementSnapshot(
            Subject,
            PlanTierId.From(PlainString.From("free")),
            new HashSet<FeatureId>(),
            new Dictionary<SettingKey, NumericBound>(),
            UtcTimestamp.Now(),
            [
                new PlanConfigBound(
                    Rpm,
                    new NumericBound(null, PlainInt.From(3)),
                    Surface: FeatureSurface.MauiAndroid,
                    Source: SourceId.Mostaql,
                    RequiredPlan: PlanTierId.From(PlainString.From("pro")),
                    UpgradeActionKey: UpgradeActionKey.From(PlainString.From("upgrade_pro")),
                    Message: NonEmptyString.From(PlainString.From("Upgrade for higher mobile rate"))),
            ]);

        var android = Resolver().Resolve(Request(
            requested: 10,
            surface: FeatureSurface.MauiAndroid,
            source: SourceId.Mostaql,
            entitlement: scopedEntitlement));
        Assert.Equal(3, android.Effective.Value);
        var planClamp = Assert.IsType<ConfigClampOutcome.ConfigClampedByPlan>(android.Outcome);
        Assert.Equal("pro", planClamp.RequiredPlan?.ToString());
        Assert.Equal("Upgrade for higher mobile rate", planClamp.Message?.Value);

        var desktop = Resolver().Resolve(Request(
            requested: 10,
            surface: FeatureSurface.MauiDesktop,
            source: SourceId.Mostaql,
            entitlement: scopedEntitlement));
        Assert.Equal(10, desktop.Effective.Value);
        Assert.IsType<ConfigClampOutcome.ConfigUnclamped>(desktop.Outcome);
    }
}

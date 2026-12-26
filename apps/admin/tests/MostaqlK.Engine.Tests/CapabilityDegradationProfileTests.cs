using MostaqlK.Core.Capabilities;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Ring 1 — <see cref="CapabilityDegradationProfiles"/> profile-table contract
/// (Bugfree Rule #7): every <see cref="CapabilitySurfaceKind"/> has exactly one
/// declarative row, <see cref="CapabilityDegradationProfile.DegradeFor"/> maps
/// coverage × flag state deterministically, flag-off always wins over coverage,
/// and unknown enum members fail fast.
/// </summary>
public sealed class CapabilityDegradationProfileTests
{
    public static IEnumerable<object[]> AllSurfaces =>
        Enum.GetValues<CapabilitySurfaceKind>().Select(s => new object[] { s });

    [Theory]
    [MemberData(nameof(AllSurfaces))]
    public void Every_surface_kind_has_a_registered_profile(CapabilitySurfaceKind surface)
    {
        var profile = CapabilityDegradationProfiles.Find(surface);

        Assert.NotNull(profile);
        Assert.Equal(surface, profile.Surface);
        Assert.Equal(profile, CapabilityDegradationProfiles.Require(surface));
    }

    [Theory]
    [MemberData(nameof(AllSurfaces))]
    public void Flag_disabled_always_wins_over_any_coverage(CapabilitySurfaceKind surface)
    {
        var profile = CapabilityDegradationProfiles.Require(surface);

        foreach (var coverage in Enum.GetValues<CapabilityCoverageMode>())
        {
            Assert.Equal(
                profile.OnFlagDisabled,
                profile.DegradeFor(coverage, PlainBool.True));
        }
    }

    [Theory]
    [MemberData(nameof(AllSurfaces))]
    public void Coverage_maps_to_its_declared_mode_when_flag_is_on(CapabilitySurfaceKind surface)
    {
        var profile = CapabilityDegradationProfiles.Require(surface);

        Assert.Equal(profile.OnSupported, profile.DegradeFor(CapabilityCoverageMode.Full, PlainBool.False));
        Assert.Equal(profile.OnPartial, profile.DegradeFor(CapabilityCoverageMode.Partial, PlainBool.False));
        Assert.Equal(profile.OnUnsupported, profile.DegradeFor(CapabilityCoverageMode.Unavailable, PlainBool.False));
    }

    [Fact]
    public void Shipped_profiles_hide_unsupported_and_flag_off_everywhere()
    {
        // Zero-leak contract: no surface may render fake content for gated capabilities.
        foreach (var surface in Enum.GetValues<CapabilitySurfaceKind>())
        {
            var profile = CapabilityDegradationProfiles.Require(surface);
            Assert.Equal(CapabilityDegradeMode.Full, profile.OnSupported);
            Assert.Equal(CapabilityDegradeMode.Partial, profile.OnPartial);
            Assert.Equal(CapabilityDegradeMode.Hidden, profile.OnUnsupported);
            Assert.Equal(CapabilityDegradeMode.Hidden, profile.OnFlagDisabled);
        }
    }

    [Fact]
    public void Require_throws_on_undefined_surface_kind()
    {
        var undefined = (CapabilitySurfaceKind)int.MaxValue;

        Assert.Throws<ArgumentOutOfRangeException>(() => CapabilityDegradationProfiles.Require(undefined));
    }

    [Fact]
    public void DegradeFor_throws_on_undefined_coverage_mode()
    {
        var profile = CapabilityDegradationProfiles.Require(CapabilitySurfaceKind.MauiCard);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            profile.DegradeFor((CapabilityCoverageMode)int.MaxValue, PlainBool.False));
    }

    /// <summary>
    /// Ring 3 G8 — the zero-fake-zero matrix: across every surface kind and every
    /// (coverage × flag) combination, a degraded verdict can NEVER resolve to
    /// <see cref="CapabilityDegradeMode.Full"/>. Full is only honest when the source
    /// fully covers the capability AND the rollout flag is on; every other cell must
    /// degrade to Partial or Hidden so no surface can render fabricated content.
    /// </summary>
    [Fact]
    public void Zero_fake_zero_matrix_no_degraded_cell_renders_full()
    {
        var coverages = Enum.GetValues<CapabilityCoverageMode>();
        var flagStates = new[] { PlainBool.False, PlainBool.True };

        foreach (var surface in Enum.GetValues<CapabilitySurfaceKind>())
        {
            var profile = CapabilityDegradationProfiles.Require(surface);
            foreach (var coverage in coverages)
            {
                foreach (var flagDisabled in flagStates)
                {
                    var mode = profile.DegradeFor(coverage, flagDisabled);
                    var honestFull = coverage == CapabilityCoverageMode.Full && !flagDisabled.Value;
                    if (!honestFull)
                    {
                        Assert.NotEqual(CapabilityDegradeMode.Full, mode);
                    }
                }
            }
        }
    }
}

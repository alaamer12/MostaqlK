using System.Globalization;
using MostaqlK.Core.Platform;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class PlatformShorthandsTests
{
    private sealed class SampleFeature(string label)
    {
        public string Label { get; } = label;
    }

    private static NonEmptyString Text(string value) => NonEmptyString.From(PlainString.From(value));

    [Theory]
    [InlineData(AppPlatform.Windows, "desktop")]
    [InlineData(AppPlatform.MacCatalyst, "desktop")]
    [InlineData(AppPlatform.Android, "mobile")]
    [InlineData(AppPlatform.iOS, "mobile")]
    [InlineData(AppPlatform.Headless, "admin")]
    public void Surface_select_for_maps_each_platform_to_its_surface(AppPlatform platform, string expected)
    {
        AppPlatform? previous = CurrentPlatform.SwapForTests(platform);
        try
        {
            string actual = SurfaceSelect.For("desktop", "mobile", "admin", "web");
            Assert.Equal(expected, actual);
        }
        finally
        {
            CurrentPlatform.SwapForTests(previous);
        }
    }

    [Theory]
    [InlineData(AppPlatform.Windows, "desktop-value")]
    [InlineData(AppPlatform.MacCatalyst, "desktop-value")]
    [InlineData(AppPlatform.Android, "mobile-value")]
    [InlineData(AppPlatform.iOS, "mobile-value")]
    [InlineData(AppPlatform.Headless, null)]
    public void Surface_select_for_client_returns_default_for_headless_admin(AppPlatform platform, string? expected)
    {
        AppPlatform? previous = CurrentPlatform.SwapForTests(platform);
        try
        {
            string? actual = SurfaceSelect.ForClient("desktop-value", "mobile-value");
            Assert.Equal(expected, actual);

            int numeric = SurfaceSelect.ForClient(desktop: 10, mobile: 20);
            int expectedNumeric = platform switch
            {
                AppPlatform.Windows or AppPlatform.MacCatalyst => 10,
                AppPlatform.Android or AppPlatform.iOS => 20,
                _ => 0,
            };
            Assert.Equal(expectedNumeric, numeric);
        }
        finally
        {
            CurrentPlatform.SwapForTests(previous);
        }
    }

    [Fact]
    public void Surface_select_when_callbacks_fire_only_for_matching_surface_and_guard_null()
    {
        AppPlatform? previous = CurrentPlatform.SwapForTests(AppPlatform.Windows);
        try
        {
            int desktopCalls = 0;
            int mobileCalls = 0;
            int adminCalls = 0;
            int webCalls = 0;

            SurfaceSelect.WhenDesktop(() => desktopCalls++);
            SurfaceSelect.WhenMobile(() => mobileCalls++);
            SurfaceSelect.WhenAdmin(() => adminCalls++);
            SurfaceSelect.WhenWeb(() => webCalls++);

            Assert.Equal((1, 0, 0, 0), (desktopCalls, mobileCalls, adminCalls, webCalls));

            CurrentPlatform.SwapForTests(AppPlatform.iOS);
            SurfaceSelect.WhenDesktop(() => desktopCalls++);
            SurfaceSelect.WhenMobile(() => mobileCalls++);
            SurfaceSelect.WhenAdmin(() => adminCalls++);
            SurfaceSelect.WhenWeb(() => webCalls++);

            Assert.Equal((1, 1, 0, 0), (desktopCalls, mobileCalls, adminCalls, webCalls));

            CurrentPlatform.SwapForTests(AppPlatform.Headless);
            SurfaceSelect.WhenDesktop(() => desktopCalls++);
            SurfaceSelect.WhenMobile(() => mobileCalls++);
            SurfaceSelect.WhenAdmin(() => adminCalls++);
            SurfaceSelect.WhenWeb(() => webCalls++);

            Assert.Equal((1, 1, 1, 0), (desktopCalls, mobileCalls, adminCalls, webCalls));

            Assert.Throws<ArgumentNullException>(() => SurfaceSelect.WhenDesktop(null!));
            Assert.Throws<ArgumentNullException>(() => SurfaceSelect.WhenMobile(null!));
            Assert.Throws<ArgumentNullException>(() => SurfaceSelect.WhenAdmin(null!));
            Assert.Throws<ArgumentNullException>(() => SurfaceSelect.WhenWeb(null!));
        }
        finally
        {
            CurrentPlatform.SwapForTests(previous);
        }
    }

    [Fact]
    public void Channel_select_switches_between_stable_and_canary_and_guards_null()
    {
        string? previous = ChannelIdentity.SetHostChannel(string.Empty);
        try
        {
            Assert.False(ChannelSelect.IsCanary.Value);
            Assert.True(ChannelSelect.IsStable.Value);
            Assert.Equal("stable-val", ChannelSelect.For("stable-val", "canary-val"));

            int stableHits = 0;
            int canaryHits = 0;
            ChannelSelect.WhenStable(() => stableHits++);
            ChannelSelect.WhenCanary(() => canaryHits++);
            Assert.Equal((1, 0), (stableHits, canaryHits));

            ChannelIdentity.SetHostChannel(".Canary");

            Assert.True(ChannelSelect.IsCanary.Value);
            Assert.False(ChannelSelect.IsStable.Value);
            Assert.Equal("canary-val", ChannelSelect.For("stable-val", "canary-val"));

            ChannelSelect.WhenStable(() => stableHits++);
            ChannelSelect.WhenCanary(() => canaryHits++);
            Assert.Equal((1, 1), (stableHits, canaryHits));

            Assert.Throws<ArgumentNullException>(() => ChannelSelect.WhenCanary(null!));
            Assert.Throws<ArgumentNullException>(() => ChannelSelect.WhenStable(null!));
        }
        finally
        {
            ChannelIdentity.SetHostChannel(previous);
        }
    }

    [Fact]
    public void Channel_select_with_suffix_appends_case_aware_channel_suffix_and_rejects_default()
    {
        string? previous = ChannelIdentity.SetHostChannel(string.Empty);
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        try
        {
            NonEmptyString baseId = Text("com.mostaqlk");
            Assert.Equal("com.mostaqlk", ChannelSelect.WithSuffix(baseId).Value);
            Assert.Equal("com.mostaqlk", ChannelSelect.WithSuffix(baseId, PlainBool.True).Value);

            ChannelIdentity.SetHostChannel(".Canary");
            Assert.Equal("com.mostaqlk.Canary", ChannelSelect.WithSuffix(baseId).Value);
            Assert.Equal("com.mostaqlk.Canary", ChannelSelect.WithSuffix(baseId, PlainBool.False).Value);

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            ChannelIdentity.SetHostChannel(".CANARY_III");
            Assert.Equal("com.mostaqlk.canary_iii", ChannelSelect.WithSuffix(baseId, PlainBool.True).Value);

            Assert.Throws<ArgumentException>(() => ChannelSelect.WithSuffix(default));
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            ChannelIdentity.SetHostChannel(previous);
        }
    }

    [Fact]
    public async Task Capability_token_available_executes_sync_and_async_branches()
    {
        var feature = new SampleFeature("tray");
        CapabilityToken<SampleFeature> token = CapabilityToken<SampleFeature>.Available(feature);

        Assert.True(token.IsSupported.Value);
        Assert.Null(token.UnsupportedReason);
        Assert.True(token.TryGet(out SampleFeature? extracted));
        Assert.Same(feature, extracted);

        string? syncSeen = null;
        token.WhenSupported(f => syncSeen = f.Label);
        Assert.Equal("tray", syncSeen);

        string? asyncSeen = null;
        await token.WhenSupportedAsync(f =>
        {
            asyncSeen = f.Label;
            return Task.CompletedTask;
        });
        Assert.Equal("tray", asyncSeen);

        bool fallbackCalled = false;
        string syncResult = token.ExecuteOrFallback(
            f => $"ok:{f.Label}",
            () =>
            {
                fallbackCalled = true;
                return "fallback";
            });
        Assert.Equal("ok:tray", syncResult);
        Assert.False(fallbackCalled);

        string asyncResult = await token.ExecuteOrFallbackAsync(
            f => Task.FromResult($"async:{f.Label}"),
            () =>
            {
                fallbackCalled = true;
                return Task.FromResult("fallback");
            });
        Assert.Equal("async:tray", asyncResult);
        Assert.False(fallbackCalled);

        Assert.Equal(4, token.MapOrDefault(f => f.Label.Length, -1));
    }

    [Fact]
    public async Task Capability_token_unavailable_uses_fallbacks_and_validates_arguments()
    {
        NonEmptyString reason = Text("Tray requires desktop.");
        CapabilityToken<SampleFeature> token = CapabilityToken<SampleFeature>.Unavailable(reason);

        Assert.False(token.IsSupported.Value);
        Assert.Equal(reason, token.UnsupportedReason);
        Assert.False(token.TryGet(out SampleFeature? extracted));
        Assert.Null(extracted);

        bool actionCalled = false;
        token.WhenSupported(_ => actionCalled = true);
        await token.WhenSupportedAsync(_ =>
        {
            actionCalled = true;
            return Task.CompletedTask;
        });
        Assert.False(actionCalled);

        string syncResult = token.ExecuteOrFallback(
            _ =>
            {
                actionCalled = true;
                return "action";
            },
            () => "fallback");
        Assert.Equal("fallback", syncResult);
        Assert.False(actionCalled);

        string asyncResult = await token.ExecuteOrFallbackAsync(
            _ =>
            {
                actionCalled = true;
                return Task.FromResult("action");
            },
            () => Task.FromResult("async-fallback"));
        Assert.Equal("async-fallback", asyncResult);
        Assert.False(actionCalled);

        Assert.Equal("default", token.MapOrDefault(f =>
        {
            actionCalled = true;
            return f.Label;
        }, "default"));
        Assert.False(actionCalled);

        Assert.Throws<ArgumentNullException>(() => CapabilityToken<SampleFeature>.Available(null!));
        Assert.Throws<ArgumentException>(() => CapabilityToken<SampleFeature>.Unavailable(default));
        Assert.Throws<ArgumentNullException>(() => token.WhenSupported(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => token.WhenSupportedAsync(null!));
        Assert.Throws<ArgumentNullException>(() => token.ExecuteOrFallback<string>(null!, () => "x"));
        Assert.Throws<ArgumentNullException>(() => token.ExecuteOrFallback(_ => "x", null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => token.ExecuteOrFallbackAsync<string>(null!, () => Task.FromResult("x")));
        await Assert.ThrowsAsync<ArgumentNullException>(() => token.ExecuteOrFallbackAsync(_ => Task.FromResult("x"), null!));
        Assert.Throws<ArgumentNullException>(() => token.MapOrDefault<string>(null!, "x"));
    }

    [Theory]
    [InlineData(AppPlatform.Windows, true, false, false, true)]
    [InlineData(AppPlatform.MacCatalyst, true, false, true, true)]
    [InlineData(AppPlatform.Android, false, true, false, true)]
    [InlineData(AppPlatform.iOS, false, true, true, true)]
    [InlineData(AppPlatform.Headless, false, false, false, false)]
    public void Platform_capability_group_helpers_match_expected_platforms(
        AppPlatform platform,
        bool expectDesktop,
        bool expectMobile,
        bool expectApple,
        bool expectClient)
    {
        AppPlatform? previous = CurrentPlatform.SwapForTests(platform);
        try
        {
            var feature = new SampleFeature("cap");

            Assert.Equal(expectDesktop, PlatformCapability<SampleFeature>.DesktopOnly(() => feature) is not null);
            Assert.Equal(expectMobile, PlatformCapability<SampleFeature>.MobileOnly(() => feature) is not null);
            Assert.Equal(expectApple, PlatformCapability<SampleFeature>.AppleOnly(() => feature) is not null);
            Assert.Equal(expectClient, PlatformCapability<SampleFeature>.ClientOnly(() => feature) is not null);
        }
        finally
        {
            CurrentPlatform.SwapForTests(previous);
        }
    }

    [Fact]
    public void Platform_capability_group_helpers_reject_null_factories()
    {
        Assert.Throws<ArgumentNullException>(() => PlatformCapability<SampleFeature>.DesktopOnly(null!));
        Assert.Throws<ArgumentNullException>(() => PlatformCapability<SampleFeature>.MobileOnly(null!));
        Assert.Throws<ArgumentNullException>(() => PlatformCapability<SampleFeature>.AppleOnly(null!));
        Assert.Throws<ArgumentNullException>(() => PlatformCapability<SampleFeature>.ClientOnly(null!));
    }

    [Fact]
    public void Platform_capability_resolve_token_returns_available_or_reasoned_unavailable()
    {
        AppPlatform? previous = CurrentPlatform.SwapForTests(AppPlatform.Android);
        try
        {
            var androidFeature = new SampleFeature("android-toast");
            CapabilityToken<SampleFeature> available = PlatformCapability<SampleFeature>.ResolveToken(
                windows: () => new SampleFeature("win"),
                android: () => androidFeature);

            Assert.True(available.IsSupported.Value);
            Assert.True(available.TryGet(out SampleFeature? actual));
            Assert.Same(androidFeature, actual);

            CapabilityToken<SampleFeature> missingDefault = PlatformCapability<SampleFeature>.ResolveToken(
                windows: () => new SampleFeature("win"));

            Assert.False(missingDefault.IsSupported.Value);
            Assert.NotNull(missingDefault.UnsupportedReason);
            Assert.Contains(nameof(SampleFeature), missingDefault.UnsupportedReason.Value.Value, StringComparison.Ordinal);
            Assert.Contains(nameof(AppPlatform.Android), missingDefault.UnsupportedReason.Value.Value, StringComparison.Ordinal);

            NonEmptyString customReason = Text("No tray on mobile.");
            CapabilityToken<SampleFeature> missingCustom = PlatformCapability<SampleFeature>.ResolveToken(
                windows: () => new SampleFeature("win"),
                unsupportedReason: customReason);

            Assert.False(missingCustom.IsSupported.Value);
            Assert.Equal(customReason, missingCustom.UnsupportedReason);

            CapabilityToken<SampleFeature> factoryReturnedNull = PlatformCapability<SampleFeature>.ResolveToken(
                android: () => null!,
                unsupportedReason: customReason);

            Assert.False(factoryReturnedNull.IsSupported.Value);
            Assert.Equal(customReason, factoryReturnedNull.UnsupportedReason);

            Assert.Throws<ArgumentException>(() => PlatformCapability<SampleFeature>.ResolveToken(
                windows: () => new SampleFeature("win"),
                unsupportedReason: default(NonEmptyString)));
        }
        finally
        {
            CurrentPlatform.SwapForTests(previous);
        }
    }

    [Theory]
    [InlineData("0.1.0.dev1", "1.0.4", "v0.1.0.dev1")]
    [InlineData("  0.1.0.dev1  ", "1.0.4", "v0.1.0.dev1")]
    [InlineData("v1.2.3", "1.0.4", "v1.2.3")]
    [InlineData("  V1.2.3  ", "1.0.4", "v1.2.3")]
    [InlineData(null, "1.0.4", "v1.0.4")]
    [InlineData("", "1.0.4", "v1.0.4")]
    [InlineData("   ", "1.0.4", "v1.0.4")]
    [InlineData("v", "1.0.4", "v1.0.4")]
    [InlineData("  V  ", "v1.0.4", "v1.0.4")]
    public void App_version_display_formats_consistently_across_channels(
        string? rawVersion,
        string fallbackVersion,
        string expectedStable)
    {
        string? previous = ChannelIdentity.SetHostChannel(string.Empty);
        try
        {
            PlainString? raw = rawVersion is null ? null : PlainString.From(rawVersion);
            NonEmptyString fallback = Text(fallbackVersion);

            Assert.Equal(expectedStable, AppVersionDisplay.Format(raw, fallback).Value);

            ChannelIdentity.SetHostChannel(".Canary");
            Assert.Equal(expectedStable + ".Canary", AppVersionDisplay.Format(raw, fallback).Value);
        }
        finally
        {
            ChannelIdentity.SetHostChannel(previous);
        }
    }

    [Fact]
    public void App_version_display_rejects_blank_or_prefix_only_fallback()
    {
        Assert.Throws<ArgumentException>(() => AppVersionDisplay.Format(PlainString.From("1.0.0"), default));
        Assert.Throws<ArgumentException>(() => AppVersionDisplay.Format(PlainString.From("1.0.0"), Text("v")));
    }
}

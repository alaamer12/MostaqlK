using System.Reflection;
using MostaqlK.Core.Platform;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Channel identity used to be a <c>const</c> seam in the Engine assembly, which the compiler copies
/// into every referencing assembly: the desktop baked in whichever channel the Engine dll sitting in
/// the shared output folder happened to export. These tests pin the two halves of the fix — the value
/// must be a runtime read, and it must be the host that decides it.
/// </summary>
public sealed class ChannelIdentityHostTests
{
    [Theory]
    [InlineData("Suffix")]
    [InlineData("AppName")]
    [InlineData("Aumid")]
    [InlineData("SingletonMutexName")]
    [InlineData("WakeEventName")]
    [InlineData("AppInstanceKey")]
    [InlineData("WatchdogMutexName")]
    [InlineData("StartupRunValueName")]
    [InlineData("TrayIconTempDirectoryName")]
    public void Identity_is_read_at_runtime_and_cannot_be_inlined(string name) // boundary: xUnit MemberData supplies raw literals
    {
        var literal = typeof(ChannelIdentity)
            .GetField(name, BindingFlags.Public | BindingFlags.Static)
            ?.IsLiteral ?? false;

        Assert.False(literal, $"ChannelIdentity.{name} is a const: a referencing assembly would compile the value in and keep it after the Engine is rebuilt for the other channel.");
        Assert.True(
            typeof(ChannelIdentity).GetProperty(name, BindingFlags.Public | BindingFlags.Static) is not null
            || typeof(ChannelIdentity).GetField(name, BindingFlags.Public | BindingFlags.Static) is not null,
            $"ChannelIdentity.{name} is missing.");
    }

    [Fact]
    public void Host_channel_wins_over_the_compiled_variant()
    {
        var previous = ChannelIdentity.SetHostChannel(null);
        try
        {
            // No host decision yet: this assembly's own compiled variant is the fallback.
            Assert.Equal(ChannelIdentity.BuildSuffix, ChannelIdentity.Suffix);

            ChannelIdentity.SetHostChannel(".HostDecides");

            Assert.Equal("MostaqlK.HostDecides", ChannelIdentity.AppName);
            Assert.Equal("MostaqlK.HostDecides.App", ChannelIdentity.Aumid);
            Assert.Equal(@"Local\MostaqlK.HostDecides.App.Singleton", ChannelIdentity.SingletonMutexName);
            Assert.Equal(@"Local\MostaqlK.HostDecides.App.Wake", ChannelIdentity.WakeEventName);
            Assert.Equal(@"Local\MostaqlK.HostDecides.App.Watchdog", ChannelIdentity.WatchdogMutexName);
            Assert.Equal("MostaqlK.HostDecides.App.Singleton.Instance", ChannelIdentity.AppInstanceKey);
            Assert.Equal("MostaqlK.HostDecides", ChannelIdentity.StartupRunValueName);
            Assert.Equal("MostaqlK.HostDecides_TrayIcons", ChannelIdentity.TrayIconTempDirectoryName);

            // The probe follows the same value, so a guard can never disagree with the names it guards.
            Assert.True(ChannelIdentity.IsCanary);

            ChannelIdentity.SetHostChannel(string.Empty);
            Assert.Equal("MostaqlK", ChannelIdentity.AppName);
            Assert.False(ChannelIdentity.IsCanary);
        }
        finally
        {
            ChannelIdentity.SetHostChannel(previous);
        }
    }

    [Fact]
    public void Clearing_the_host_decision_restores_the_compiled_variant()
    {
        var previous = ChannelIdentity.SetHostChannel(null);
        try
        {
            ChannelIdentity.SetHostChannel(".HostDecides");

            // The seam hands back the override it replaced, so a host (or test) can restore it.
            Assert.Equal(".HostDecides", ChannelIdentity.SetHostChannel(null));

            Assert.Equal(ChannelIdentity.BuildSuffix, ChannelIdentity.Suffix);
            Assert.Equal(ChannelIdentity.BaseAppName + ChannelIdentity.BuildSuffix, ChannelIdentity.AppName);
        }
        finally
        {
            ChannelIdentity.SetHostChannel(previous);
        }
    }
}

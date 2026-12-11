using MostaqlK.Core.Platform;
using Xunit;
using Xunit.Sdk;
using Xunit.v3;

[assembly: Parallelization(Mode = ParallelMode.None)]

namespace MostaqlK.Engine.Tests;

public sealed class PlatformIdentityTests
{
    [Fact]
    public void Uninitialized_hosts_are_headless()
    {
        var previous = CurrentPlatform.SwapForTests(null);
        try
        {
            Assert.Equal(AppPlatform.Headless, CurrentPlatform.Current);
            Assert.True(CurrentPlatform.IsHeadless.Value);
            Assert.Null(PlatformCapability<object>.WindowsOnly(() => new object()));
        }
        finally
        {
            CurrentPlatform.SwapForTests(previous);
        }
    }

    [Fact]
    public void Desktop_host_selects_windows_capabilities()
    {
        var previous = CurrentPlatform.SwapForTests(null);
        try
        {
            CurrentPlatform.Initialize(AppPlatform.Windows);

            Assert.True(CurrentPlatform.IsWindows.Value);
            var capability = new object();
            Assert.Same(capability, PlatformCapability<object>.WindowsOnly(() => capability));
            Assert.Throws<InvalidOperationException>(() => CurrentPlatform.Initialize(AppPlatform.Android));
            Assert.Equal(AppPlatform.Windows, CurrentPlatform.Current);
        }
        finally
        {
            CurrentPlatform.SwapForTests(previous);
        }
    }
}

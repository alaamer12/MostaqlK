using Android.App;
using Android.Runtime;
using MostaqlK.Background;

namespace MostaqlK;

[Application]
public class MainApplication : MauiApplication
{
    public MainApplication(IntPtr handle, JniHandleOwnership ownership)
        : base(handle, ownership)
    {
    }

    protected override MauiApp CreateMauiApp()
    {
        var app = MauiProgram.CreateMauiApp();

        // Background polling keep-alive (W2-C): CreateMauiApp has already built the DI graph
        // (IPlatformApplication.Current is set and SourcePipelineOrchestrator resolved), so the
        // active IPollService can be inspected. The service is a no-op when polling is paused
        // or the platform is disabled, and EnsureStarted never throws into startup.
        PollForegroundService.EnsureStarted(this);

        return app;
    }
}

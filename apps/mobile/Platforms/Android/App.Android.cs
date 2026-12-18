using Microsoft.Maui.ApplicationModel;
using MostaqlK.Background;

namespace MostaqlK;

/// <summary>
/// Android-specific <see cref="App"/> lifecycle hooks.
/// </summary>
public partial class App
{
    partial void OnAfterPipelineStarted()
    {
        if (Platform.AppContext is { } context)
        {
            PollForegroundService.EnsureStarted(context);
        }
    }
}

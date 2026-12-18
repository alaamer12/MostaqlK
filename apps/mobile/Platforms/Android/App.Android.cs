using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Services.Background;

namespace MostaqlK;

/// <summary>
/// Android-specific <see cref="App"/> lifecycle hooks.
/// </summary>
public partial class App
{
    partial void OnAfterPipelineStarted()
    {
        _services.GetService<IMobileBackgroundPollController>()?.EnsureSynced();
    }
}

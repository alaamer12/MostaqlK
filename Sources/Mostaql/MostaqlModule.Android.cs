using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Core.Sources;

namespace MostaqlK.Sources.Mostaql;

/// <summary>
/// Android half of the module's mint wiring: the system WebView can run the challenge's JavaScript, so
/// the profile route is attemptable here too. It is registered but <b>not yet device-verified</b> —
/// see <see cref="MostaqlK.Platforms.Android.AndroidWebViewTokenMint"/> for what has and has not been
/// measured. Compiles only for the Android target (filename-based multi-targeting), which is why the
/// shared module declares the seam as a partial method rather than naming an engine.
/// </summary>
public sealed partial class MostaqlModule
{
    partial void AddPlatformTokenMint(IServiceCollection services)
        => services.AddSingleton<ITokenMint, MostaqlK.Platforms.Android.AndroidWebViewTokenMint>();
}

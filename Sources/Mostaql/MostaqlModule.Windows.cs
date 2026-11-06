using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Core.Sources;

namespace MostaqlK.Sources.Mostaql;

/// <summary>
/// Windows half of the module's mint wiring: the platform ships an engine that can run the
/// challenge's JavaScript, so Mostaql profile pages are reachable (v4 R1.10 / D53, spike measured
/// 2026-11-06). Compiles only for the Windows target — see the filename-based multi-targeting block in
/// <c>MostaqlK.csproj</c> — which is why the shared module declares the seam as a partial method
/// instead of naming WebView2 itself.
/// </summary>
public sealed partial class MostaqlModule
{
    partial void AddPlatformTokenMint(IServiceCollection services)
        => services.AddSingleton<ITokenMint, MostaqlK.Platforms.Windows.WebView2TokenMint>();
}

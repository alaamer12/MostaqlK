using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Platforms.Android;
using MostaqlK.Services.Background;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Primitives;

namespace MostaqlK;

/// <summary>
/// Android-specific <see cref="App"/> lifecycle hooks.
/// </summary>
public partial class App
{
    private bool _debugSeedApplied;

    partial void ApplyPlatformDebugSeed(ref PlainBool explicitlySeeded)
    {
        if (_debugSeedApplied || !DebugSeedHook.IsSeedRequested)
        {
            return;
        }

        _debugSeedApplied = true;
        var seedArg = string.IsNullOrWhiteSpace(DebugSeedHook.SeedValue)
            ? "--seed-design-data"
            : $"--seed-design-data={DebugSeedHook.SeedValue}";
        var argsPlain = new[] { PlainString.From(seedArg) };
        var requested = DesignDataSeeder.ParseArguments(argsPlain);
        if (requested is null)
        {
            return;
        }

        var seeder = _services.GetRequiredService<DesignDataSeeder>();
        var mode = DesignDataSeeder.ParseSeedMode(argsPlain) ?? DesignDataSeeder.SeedMode.Mvp;
        if (requested.Value.Value)
        {
#pragma warning disable VSTHRD002 // Debug-only seed completes before shell inflation.
            var seedResult = seeder.SeedAsync(mode, CancellationToken.None).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
            InteractionLogger.Mark(
                PlainString.From("MobileApp.Debug.DesignDataSeed"),
                PlainString.From(seedResult.IsOk.Value ? "A" : "B"));
        }

        explicitlySeeded = requested.Value;
    }

    partial void OnAfterPipelineStarted()
    {
        _services.GetService<IMobileBackgroundPollController>()?.EnsureSynced();
    }
}

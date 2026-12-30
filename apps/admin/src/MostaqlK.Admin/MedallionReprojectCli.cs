using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Persistence;
using MostaqlK.Core.Primitives;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.Medallion;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Sources.Elharefa;
using MostaqlK.Sources.Elharefa.Persistence;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Sources.Mostaql.Persistence;
using MostaqlK.Sources.Nafezly;
using MostaqlK.Sources.Nafezly.Persistence;
using MostaqlK.Sources.Upwork;
using MostaqlK.Sources.Upwork.Persistence;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin;

/// <summary>
/// Offline Bronze → Silver re-projection CLI (ADR-0023):
/// <c>dotnet run -- --reproject [sourceId|--all]</c>. Streams each bound
/// source's Bronze snapshots and rewrites Silver deterministically — zero
/// network, zero enrichment. Used for post-migration backfill and schema
/// repairs. Runs before the web host like the provisioning CLI.
/// </summary>
public static class MedallionReprojectCli
{
    /// <summary>Entry point invoked from <see cref="Program"/> before host startup.</summary>
    public static async Task<PlainInt> RunAsync(IReadOnlyList<PlainString> args, AdminOptions options)
    {
        var target = args.Count > 1 ? args[1].Value : "--all";
        var factory = new SqliteConnectionFactory(
            FilePathBrand.From(PlainString.From(options.LiveDatabasePath)),
            ensureSchema: false,
            schemaModules:
            [
                new CoreSchemaModule(),
                new AdminIngestionSchemaModule(),
                new AdminAnalyticsSchemaModule(),
                new AdminPlatformApiSchemaModule(),
                new AdminFeatureFlagSchemaModule(),
                new AdminEntitlementSchemaModule(),
                new TransportStateSchemaModule(),
                new ElharefaBronzeSchemaModule(),
                new MostaqlBronzeSchemaModule(),
                new NafezlyBronzeSchemaModule(),
                new UpworkBronzeSchemaModule(),
            ]);
        await AdminDatabaseMigrator.InstallAsync(factory).ConfigureAwait(false);

        var registry = new SourceRegistry(
        [
            MostaqlSource.Instance,
            NafezlySource.Instance,
            UpworkSource.Instance,
            ElharefaSource.Instance,
        ]);
        var coordinator = new BronzeSilverCoordinator(
            factory,
            new ProjectRepository(factory, registry),
            new OwnerRepository(factory, registry),
            new ProjectBidderRepository(factory),
            [
                new BronzeSilverCoordinator.SourceMedallionBinding(new ElharefaBronzeStore(), new ElharefaProjector()),
                new BronzeSilverCoordinator.SourceMedallionBinding(new MostaqlBronzeStore(), new MostaqlProjector()),
                new BronzeSilverCoordinator.SourceMedallionBinding(new NafezlyBronzeStore(), new NafezlyProjector()),
                new BronzeSilverCoordinator.SourceMedallionBinding(new UpworkBronzeStore(), new UpworkProjector()),
            ]);

        if (string.Equals(target, "--all", StringComparison.Ordinal))
        {
            var all = await coordinator.ReprojectAllAsync().ConfigureAwait(false);
            if (all.IsError.Value)
            {
                await Console.Error.WriteLineAsync($"reproject failed: {all.Error}");
                return PlainInt.From(1);
            }

            await Console.Out.WriteLineAsync($"reproject complete: {all.Value.Value} silver detail rows rewritten");
            return PlainInt.From(0);
        }

        if (!SourceId.TryFrom(PlainString.From(target), out var source))
        {
            await Console.Error.WriteLineAsync($"Unknown source '{target}'. Use a source id or --all.");
            return PlainInt.From(2);
        }

        var result = await coordinator.ReprojectSourceAsync(source).ConfigureAwait(false);
        if (result.IsError.Value)
        {
            await Console.Error.WriteLineAsync($"reproject failed for '{target}': {result.Error}");
            return PlainInt.From(1);
        }

        await Console.Out.WriteLineAsync($"reproject '{target}' complete: {result.Value.Value} silver detail rows rewritten");
        return PlainInt.From(0);
    }
}

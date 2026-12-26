using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Persistence;
using MostaqlK.Core.Primitives;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// Provisioning CLI for Platform API consumers (contract §11): runs inside the admin host
/// before the web server starts — <c>dotnet run -- --api-provision|--api-rotate|--api-revoke|--api-list</c>.
/// Plaintext keys are printed exactly once; only salted SHA-256 hashes persist.
/// </summary>
public static class PlatformApiProvisioningCli
{
    /// <summary>Entry point invoked from <see cref="Program"/> before host startup.</summary>
    public static async Task<int> RunAsync(string[] args, AdminOptions options)
    {
        var factory = new SqliteConnectionFactory(
            FilePathBrand.From(PlainString.From(options.LiveDatabasePath)),
            ensureSchema: false,
            schemaModules:
            [
                new MostaqlK.Infrastructure.Database.Schema.CoreSchemaModule(),
                new MostaqlK.Admin.Persistence.AdminIngestionSchemaModule(),
                new MostaqlK.Admin.Persistence.AdminPlatformApiSchemaModule(),
                new MostaqlK.Infrastructure.Database.Schema.TransportStateSchemaModule(),
            ]);
        await AdminDatabaseMigrator.InstallAsync(factory).ConfigureAwait(false);

        var store = new ApiConsumerStore(factory);
        var command = args[0];
        switch (command)
        {
            case "--api-list":
                await ListAsync(factory);
                return 0;
            case "--api-provision":
                return await ProvisionAsync(store, args);
            case "--api-rotate":
                return await RotateAsync(store, args);
            case "--api-revoke":
                return await RevokeAsync(store, args);
            default:
                await Console.Error.WriteLineAsync($"Unknown command '{command}'.");
                return 2;
        }
    }

    private static async Task<int> ProvisionAsync(ApiConsumerStore store, string[] args)
    {
        // --api-provision <consumerId> <name> [scope,scope,...] [rpm]
        if (args.Length < 3)
        {
            await Console.Error.WriteLineAsync("Usage: --api-provision <consumerId> <name> [scope,scope,...] [rpm]");
            return 2;
        }

        if (!ApiConsumerId.TryFrom(PlainString.From(args[1]), out var consumerId))
        {
            await Console.Error.WriteLineAsync($"Invalid consumer id '{args[1]}'.");
            return 2;
        }

        var scopes = ParseScopes(args.Length > 3 ? args[3] : null);
        var rpm = args.Length > 4 && int.TryParse(args[4], System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed > 0 ? parsed : 60;
        var result = await store.ProvisionAsync(
            consumerId,
            NonEmptyString.From(PlainString.From(args[2])),
            scopes,
            PositiveInt.From(PlainInt.From(rpm)),
            plaintextKey: null);

        await Console.Out.WriteLineAsync($"Provisioned consumer '{result.ConsumerId}' ({result.Name.Value}).");
        await Console.Out.WriteLineAsync($"Scopes: {string.Join(", ", result.Scopes.OrderBy(s => s, StringComparer.Ordinal))}");
        await Console.Out.WriteLineAsync($"Rate limit: {result.RateLimitPerMinute.Value}/min");
        await Console.Out.WriteLineAsync();
        await Console.Out.WriteLineAsync("API key (shown ONCE — store it now, only its hash is persisted):");
        await Console.Out.WriteLineAsync(result.PlaintextKey);
        return 0;
    }

    private static async Task<int> RotateAsync(ApiConsumerStore store, string[] args)
    {
        // --api-rotate <consumerId>
        if (args.Length < 2 || !ApiConsumerId.TryFrom(PlainString.From(args[1]), out var consumerId))
        {
            await Console.Error.WriteLineAsync("Usage: --api-rotate <consumerId>");
            return 2;
        }

        var key = await store.RotateKeyAsync(consumerId, plaintextKey: null);
        await Console.Out.WriteLineAsync($"Rotated key for '{consumerId}'. Previous key remains valid as secondary during overlap.");
        await Console.Out.WriteLineAsync("New API key (shown ONCE):");
        await Console.Out.WriteLineAsync(key);
        return 0;
    }

    private static async Task<int> RevokeAsync(ApiConsumerStore store, string[] args)
    {
        // --api-revoke <consumerId>
        if (args.Length < 2 || !ApiConsumerId.TryFrom(PlainString.From(args[1]), out var consumerId))
        {
            await Console.Error.WriteLineAsync("Usage: --api-revoke <consumerId>");
            return 2;
        }

        await store.RevokeAsync(consumerId);
        await Console.Out.WriteLineAsync($"Revoked consumer '{consumerId}'.");
        return 0;
    }

    private static async Task ListAsync(SqliteConnectionFactory factory)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.consumer_id, c.name, c.status, c.rate_limit_rpm, c.created_at_utc,
                   GROUP_CONCAT(s.scope, ',') AS scopes
            FROM api_consumers c
            LEFT JOIN api_consumer_scopes s ON s.consumer_id = c.consumer_id
            GROUP BY c.consumer_id
            ORDER BY c.consumer_id;
            """;
        await using var reader = await command.ExecuteReaderAsync();
        await Console.Out.WriteLineAsync("consumer_id            name                 status   rpm  scopes");
        while (await reader.ReadAsync())
        {
            await Console.Out.WriteLineAsync($"{reader.GetString(0),-22} {reader.GetString(1),-20} {reader.GetString(2),-8} {reader.GetInt32(3),-4} {reader.GetString(5) ?? string.Empty}");
        }
    }

    private static HashSet<string> ParseScopes(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new HashSet<string>(StringComparer.Ordinal) { ApiConsumerScopes.ProjectsRead };
        }

        var scopes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!ApiConsumerScopes.All.Contains(item))
            {
                throw PlatformApiErrors.UnknownScopeArgument(item, ApiConsumerScopes.All);
            }

            scopes.Add(item);
        }

        return scopes;
    }
}

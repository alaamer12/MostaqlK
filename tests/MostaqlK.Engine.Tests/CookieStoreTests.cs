using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Security;
using MostaqlK.Services;
using MostaqlK.Sources.Mostaql;

namespace MostaqlK.Engine.Tests;

public sealed class CookieStoreTests
{
    private const string CookieHeader = "mostaql_session=secret";

    [Fact]
    public async Task ClearAsync_WhenRepositoryDeleteFails_PreservesMemoryAndStoredCookie()
    {
        await RunWithStoreAsync(async (store, repository, jar, factory) =>
        {
            Assert.Equal(1, await store.SaveFromFileContentAsync(CookieHeader));
            var updatedAt = store.UpdatedAtUtc;
            BlockSecretDeletion(factory);

            var result = await store.ClearAsync();

            Assert.True(result.IsError);
            Assert.Equal("DB-002", result.Error.Code);
            Assert.True(store.HasCookie);
            Assert.Equal(1, store.CookieCount);
            Assert.Equal(updatedAt, store.UpdatedAtUtc);
            Assert.Equal(CookieHeader, jar.SecureProvider?.Invoke());

            var stored = await repository.GetAsync(MostaqlSource.Instance.CookieSecretKey);
            Assert.True(stored.IsOk);
            Assert.Equal(CookieHeader, stored.Value);
        });
    }

    [Fact]
    public async Task ClearAsync_WhenRepositoryDeleteSucceeds_RemovesMemoryAndStoredCookie()
    {
        await RunWithStoreAsync(async (store, repository, jar, _) =>
        {
            Assert.Equal(1, await store.SaveFromFileContentAsync(CookieHeader));

            var result = await store.ClearAsync();

            Assert.True(result.IsOk);
            Assert.True(result.Value);
            Assert.False(store.HasCookie);
            Assert.Equal(0, store.CookieCount);
            Assert.Null(store.UpdatedAtUtc);
            Assert.Null(jar.SecureProvider?.Invoke());

            var stored = await repository.GetAsync(MostaqlSource.Instance.CookieSecretKey);
            Assert.True(stored.IsOk);
            Assert.Null(stored.Value);
        });
    }

    [Fact]
    public async Task ClearAsync_WhenRepositoryDoesNotConfirmDeletion_ReturnsFailureAndPreservesSession()
    {
        var repository = new StubSecretRepository { DeleteResult = false };
        var descriptor = MostaqlSource.Instance;
        var store = new CookieStore(repository, descriptor, new CookieJarProvider([descriptor]));
        Assert.Equal(1, await store.SaveFromFileContentAsync(CookieHeader));

        var result = await store.ClearAsync();

        Assert.True(result.IsError);
        Assert.Equal("DB-004", result.Error.Code);
        Assert.True(store.HasCookie);
        var stored = await repository.GetAsync(descriptor.CookieSecretKey);
        Assert.True(stored.IsOk);
        Assert.Equal(CookieHeader, stored.Value);
    }

    private static void BlockSecretDeletion(SqliteConnectionFactory factory)
    {
        using var connection = factory.CreateConnection();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TRIGGER block_secret_delete
            BEFORE DELETE ON app_secrets
            BEGIN
                SELECT RAISE(ABORT, 'secret deletion blocked for test');
            END;
            """;
        command.ExecuteNonQuery();
    }

    private static async Task RunWithStoreAsync(
        Func<CookieStore, ISecretRepository, ICookieJar, SqliteConnectionFactory, Task> test)
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-cookie-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var factory = new SqliteConnectionFactory(Path.Combine(directory, "cookies.db"));
            var repository = new SecretRepository(factory, new PlaintextSecretProtector());
            var descriptor = MostaqlSource.Instance;
            var jars = new CookieJarProvider([descriptor]);
            var store = new CookieStore(repository, descriptor, jars);

            await test(store, repository, jars.For(descriptor.Id), factory);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class StubSecretRepository : ISecretRepository
    {
        public bool DeleteResult { get; init; } = true;
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public Task<Result<string?>> GetAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<string?>.Ok(_values.TryGetValue(key, out var value) ? value : null));

        public Task<Result<bool>> SetAsync(string key, string value, CancellationToken cancellationToken = default)
        {
            _values[key] = value;
            return Task.FromResult(Result<bool>.Ok(true));
        }

        public Task<Result<bool>> DeleteAsync(string key, CancellationToken cancellationToken = default)
        {
            if (!DeleteResult)
            {
                return Task.FromResult(Result<bool>.Ok(false));
            }

            _values.Remove(key);
            return Task.FromResult(Result<bool>.Ok(true));
        }

        public Task<Result<DateTime?>> GetUpdatedAtAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<DateTime?>.Ok(_values.ContainsKey(key) ? DateTime.UtcNow : null));
    }

    private sealed class PlaintextSecretProtector : ISecretProtector
    {
        public bool IsHardwareBacked => false;
        public string Protect(string plaintext) => plaintext;
        public string? TryUnprotect(string? cipherBase64) => cipherBase64;
    }
}

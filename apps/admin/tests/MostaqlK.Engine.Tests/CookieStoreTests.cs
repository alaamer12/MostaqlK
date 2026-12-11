using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Security;
using MostaqlK.Services;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class CookieStoreTests
{
    private const string CookieHeader = "mostaql_session=secret";

    [Fact]
    public async Task ClearAsync_WhenRepositoryDeleteFails_PreservesMemoryAndStoredCookie()
    {
        await RunWithStoreAsync(async (store, repository, jar, factory) =>
        {
            var saveResult = await store.SaveFromFileContentAsync(PlainString.From(CookieHeader));
            Assert.True(saveResult.IsOk.Value);
            Assert.Equal(1, saveResult.Value.Value);
            var updatedAt = store.UpdatedAtUtc;
            BlockSecretDeletion(factory);

            var result = await store.ClearAsync();

            Assert.True(result.IsError.Value);
            Assert.Equal("DB-002", result.Error.Code.Value);
            Assert.True(store.HasCookie.Value);
            Assert.Equal(1, store.CookieCount.Value);
            Assert.Equal(updatedAt, store.UpdatedAtUtc);
            Assert.Equal(CookieHeader, jar.SecureProvider?.Invoke()?.ExposeSecretForBoundary().Value);

            var stored = await repository.GetAsync(MostaqlSource.Instance.CookieSecretKey);
            Assert.True(stored.IsOk.Value);
            Assert.Equal(CookieHeader, stored.Value?.Value);
        });
    }

    [Fact]
    public async Task ClearAsync_WhenRepositoryDeleteSucceeds_RemovesMemoryAndStoredCookie()
    {
        await RunWithStoreAsync(async (store, repository, jar, _) =>
        {
            var saveResult = await store.SaveFromFileContentAsync(PlainString.From(CookieHeader));
            Assert.True(saveResult.IsOk.Value);
            Assert.Equal(1, saveResult.Value.Value);

            var result = await store.ClearAsync();

            Assert.True(result.IsOk.Value);
            Assert.True(result.Value.Value);
            Assert.False(store.HasCookie.Value);
            Assert.Equal(0, store.CookieCount.Value);
            Assert.Null(store.UpdatedAtUtc);
            Assert.Null(jar.SecureProvider?.Invoke());

            var stored = await repository.GetAsync(MostaqlSource.Instance.CookieSecretKey);
            Assert.True(stored.IsOk.Value);
            Assert.Null(stored.Value);
        });
    }

    [Fact]
    public async Task ClearAsync_WhenRepositoryDoesNotConfirmDeletion_ReturnsFailureAndPreservesSession()
    {
        var repository = new StubSecretRepository { DeleteResult = PlainBool.False };
        var descriptor = MostaqlSource.Instance;
        var store = new CookieStore(repository, descriptor, new CookieJarProvider([descriptor]));
        var saveResult = await store.SaveFromFileContentAsync(PlainString.From(CookieHeader));
        Assert.True(saveResult.IsOk.Value);
        Assert.Equal(1, saveResult.Value.Value);

        var result = await store.ClearAsync();

        Assert.True(result.IsError.Value);
        Assert.Equal("DB-004", result.Error.Code.Value);
        Assert.True(store.HasCookie.Value);
        var stored = await repository.GetAsync(descriptor.CookieSecretKey);
        Assert.True(stored.IsOk.Value);
        Assert.Equal(CookieHeader, stored.Value?.Value);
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
            var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(Path.Combine(directory, "cookies.db"))));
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
        public PlainBool DeleteResult { get; init; } = PlainBool.True;
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public Task<Result<PlainString?>> GetAsync(SecretKey key, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<PlainString?>.Ok(_values.TryGetValue(key.ToString(), out var value) ? PlainString.From(value) : null));

        public Task<Result<PlainBool>> SetAsync(SecretKey key, NonEmptyString value, CancellationToken cancellationToken = default)
        {
            _values[key.ToString()] = value.Value;
            return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
        }

        public Task<Result<PlainBool>> DeleteAsync(SecretKey key, CancellationToken cancellationToken = default)
        {
            if (!DeleteResult.Value)
            {
                return Task.FromResult(Result<PlainBool>.Ok(PlainBool.False));
            }

            _values.Remove(key.ToString());
            return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
        }

        public Task<Result<UtcTimestamp?>> GetUpdatedAtAsync(SecretKey key, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<UtcTimestamp?>.Ok(_values.ContainsKey(key.ToString()) ? UtcTimestamp.Now() : null));
    }

    private sealed class PlaintextSecretProtector : ISecretProtector
    {
        public PlainBool IsHardwareBacked => PlainBool.False;
        public NonEmptyString Protect(NonEmptyString plaintext) => plaintext;
        public PlainString? TryUnprotect(PlainString? cipherBase64) => cipherBase64;
    }
}

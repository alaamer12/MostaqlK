using Hangfire;
using Hangfire.Storage;
using Hangfire.Storage.SQLite;
using MostaqlK.Types.Brands;

namespace MostaqlK.Admin.Hangfire;

public static class HangfireStorageFactory
{
    // The provider shares connections between lock heartbeats and job operations.
    public static SQLiteDbConnectionFactory CreateConnectionFactory(FilePathBrand databasePath) =>
        new(() => new SQLite.SQLiteConnection(
            databasePath.Primitive.Value,
            SQLite.SQLiteOpenFlags.ReadWrite | SQLite.SQLiteOpenFlags.Create | SQLite.SQLiteOpenFlags.FullMutex,
            storeDateTimeAsTicks: true)
        {
            BusyTimeout = TimeSpan.FromSeconds(10),
        });

    public static SQLiteStorage CreateStorage(FilePathBrand databasePath, SQLiteStorageOptions? options = null) =>
        new SingleReplicaSQLiteStorage(CreateConnectionFactory(databasePath), options ?? new SQLiteStorageOptions());
}

public sealed class SingleReplicaSQLiteStorage : SQLiteStorage
{
    private readonly SQLiteStorageOptions _options;

    public SingleReplicaSQLiteStorage(SQLiteDbConnectionFactory connectionFactory, SQLiteStorageOptions options)
        : base(connectionFactory, options)
    {
        _options = options;
    }

    public override IStorageConnection GetConnection() =>
        new SingleReplicaHangfireConnection(CreateAndOpenConnection(), _options, QueueProviders);
}

public sealed class SingleReplicaHangfireConnection(
    HangfireDbContext database,
    SQLiteStorageOptions options,
    PersistentJobQueueProviderCollection queueProviders)
    : HangfireSQLiteConnection(database, options, queueProviders)
{
    // Railway runs one replica; the provider's shared-connection lock heartbeat is unsafe.
    // boundary: Hangfire IStorageConnection override — the interface signature is fixed.
    public override IDisposable AcquireDistributedLock(string resource, TimeSpan timeout) => NoopLock.Instance;

    private sealed class NoopLock : IDisposable
    {
        public static NoopLock Instance { get; } = new();
        public void Dispose() { }
    }
}

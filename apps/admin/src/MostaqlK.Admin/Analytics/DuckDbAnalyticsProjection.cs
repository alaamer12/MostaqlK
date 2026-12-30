using System.Data;
using System.Globalization;
using DuckDB.NET.Data;
using Microsoft.Data.Sqlite;
using MostaqlK.Admin.Configuration;
using MostaqlK.Core;
using MostaqlK.Core.Shorthands;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Database.Schema;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using static MostaqlK.Admin.Analytics.TypedArgs;

namespace MostaqlK.Admin.Analytics;

public sealed class AnalyticsTemporaryFiles
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> Active = new(StringComparer.OrdinalIgnoreCase);

    public static IDisposable Register(FilePathBrand path)
    {
        Active[Path.GetFullPath(path.Primitive.Value)] = 1;
        return new Registration(Path.GetFullPath(path.Primitive.Value));
    }

    public static PlainBool IsActive(FilePathBrand path) => PlainBool.From(Active.ContainsKey(Path.GetFullPath(path.Primitive.Value)));

    private sealed class Registration(string path) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                Active.TryRemove(path, out _);
            }
        }
    }
}

public sealed partial class DuckDbAnalyticsProjection : IAnalyticsProjection, IDisposable
{
    private const string ProjectColumns = """
        source_id, site_project_id, project_key, title, url, owner_key,
        publish_time_number, publish_time_text, proposal_count, proposal_count_text,
        description_word_count, has_list_markers, budget_raw, budget_min, budget_max,
        budget_mid, budget_band, delivery_days, project_status, enrichment_status,
        is_unread, discovered_at, enriched_at, observed_at, content_hash, skill_count, asset_count,
        client_meta, project_type, renewal_period, executor_name, enrichment_error, enrichment_error_at,
        budget_shape, budget_currency_iso, budget_billing_unit, budget_quality_status
        """;

    private const string ObservationColumns = """
        event_id, source_id, site_project_id, project_key, observed_at, content_hash,
        discovered_at, enriched_at, project_status, proposal_count,
        budget_min, budget_max, budget_mid, budget_band, delivery_days,
        enrichment_status, owner_key, skill_count, asset_count,
        description_word_count, has_list_markers,
        budget_shape, budget_currency_iso, budget_billing_unit, budget_quality_status
        """;

    // core v14: is_unread left `projects`; the projection keeps the column fed by
    // project_read_state (row exists = read) so analytics schema stays stable.
    // Fragments are single-sourced from Runtime's ProjectReadStateSql — one owner
    // for the read-state join + unread expression across both stores.
    private const string ReadStateJoin = ProjectReadStateSql.Join;
    private const string ReadStateIsUnread = ProjectReadStateSql.IsUnreadExpression;

    private static readonly string CurrentProjectionColumns = $"""
        p.project_id, p.source_id, p.site_project_id, p.title, p.url, p.client_name,
        p.publish_time_number, p.publish_time_text, p.proposal_count, p.proposal_count_text,
        p.description, p.budget, p.delivery_days, p.project_status, p.enrichment_status,
        p.owner_id, {ReadStateIsUnread}, p.discovered_at, p.enriched_at,
        (SELECT COUNT(*) FROM project_skills s WHERE s.project_id = p.project_id),
        (SELECT COUNT(*) FROM assets a WHERE a.project_id = p.project_id),
        {CoreSchemaCatalog.SkillsAggregateSql(NonEmptyString.From(PlainString.From("p.project_id"))).Value},
        {CoreSchemaCatalog.AssetsAggregateSql(NonEmptyString.From(PlainString.From("p.project_id"))).Value},
        p.client_meta, p.project_type, p.renewal_period, p.executor_name,
        p.enrichment_error, p.enrichment_error_at,
        p.budget_shape, p.budget_min, p.budget_max, p.budget_currency,
        p.duration_shape, p.client_identity_state, p.bronze_synced_at_utc
        """;

    private static readonly string SnapshotProjectionColumns = $"""
        p.project_id, p.source_id, p.site_project_id, COALESCE(s.title, p.title), COALESCE(s.url, p.url), COALESCE(s.client_name, p.client_name),
        COALESCE(s.publish_time_number, p.publish_time_number), COALESCE(s.publish_time_text, p.publish_time_text), s.proposal_count, COALESCE(s.proposal_count_text, p.proposal_count_text),
        COALESCE(s.description, p.description), s.budget_raw, COALESCE(s.delivery_days, p.delivery_days), s.status, s.enrichment_status,
        COALESCE(s.owner_id, p.owner_id), {ReadStateIsUnread}, p.discovered_at, COALESCE(s.enriched_at, p.enriched_at),
        COALESCE(s.skill_count, (SELECT COUNT(*) FROM project_skills sk WHERE sk.project_id = p.project_id)),
        COALESCE(s.asset_count, (SELECT COUNT(*) FROM assets a WHERE a.project_id = p.project_id)),
        COALESCE(s.skills_text, {CoreSchemaCatalog.SkillsAggregateSql(NonEmptyString.From(PlainString.From("p.project_id"))).Value}),
        COALESCE(s.assets_text, {CoreSchemaCatalog.AssetsAggregateSql(NonEmptyString.From(PlainString.From("p.project_id"))).Value}),
        COALESCE(s.client_meta, p.client_meta),
        COALESCE(s.project_type, p.project_type),
        COALESCE(s.renewal_period, p.renewal_period),
        COALESCE(s.executor_name, p.executor_name),
        COALESCE(s.enrichment_error, p.enrichment_error),
        COALESCE(s.enrichment_error_at, p.enrichment_error_at)
        """;

    private readonly SqliteConnectionFactory _sqliteFactory;
    private readonly AdminOptions _options;
    private readonly AnalyticsOperationLog _operationLog;
    private readonly AnalyticsResourceProbe _resources;
    private readonly IAnalyticsOutboxStore _outbox;
    private readonly IAnalyticsArchiveCatalog _archiveCatalog;
    private readonly TimeProvider _timeProvider;
    private readonly SourceRegistry? _registry;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _tempDirectory;
    private DuckDBConnection? _connection;
    private AnalyticsReadLease? _activeReadLease;
    private bool _initialized;
    private bool _disposed;
    private int _archivePartitions;
    private string? _archiveErrorCode;

    public DuckDbAnalyticsProjection(
        SqliteConnectionFactory sqliteFactory,
        AdminOptions options,
        AnalyticsOperationLog operationLog,
        AnalyticsResourceProbe resources,
        TimeProvider? timeProvider = null,
        SourceRegistry? registry = null)
    {
        _sqliteFactory = sqliteFactory;
        _options = options;
        _operationLog = operationLog;
        _resources = resources;
        _outbox = new SqliteAnalyticsOutboxStore(sqliteFactory);
        _archiveCatalog = new SqliteAnalyticsArchiveCatalog(sqliteFactory, FilePathBrand.From(PlainString.From(options.ArchiveDirectory)));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _registry = registry;
        _tempDirectory = Path.Combine(options.DataRoot, "tmp", "analytics");
        Directory.CreateDirectory(_tempDirectory);
        Directory.CreateDirectory(options.ArchiveDirectory);
    }

    public async Task<Result<AnalyticsReadLease>> AcquireReadLeaseAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await EnsureInitializedLocked().ConfigureAwait(false);
            AnalyticsReadLease? lease = null;
            lease = new AnalyticsReadLease(this, () => ReleaseReadLease(lease!));
            _activeReadLease = lease;
            return Result<AnalyticsReadLease>.Ok(lease);
        }
        catch (OperationCanceledException)
        {
            _gate.Release();
            throw;
        }
        catch (Exception exception)
        {
            _gate.Release();
            return Result<AnalyticsReadLease>.Err(AnalyticsErrors.ProjectionUnavailable(
                NonEmptyString.From(PlainString.From("Analytics read lease")), exception));
        }
    }

    public async Task<Result<ProjectionStatus>> EnsureFreshAsync(
        TimeSpan maximumAge,
        CancellationToken cancellationToken = default,
        AnalyticsReadLease? readLease = null)
    {
        var leaseHeld = ValidateReadLease(readLease);
        if (!leaseHeld)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            ThrowIfDisposed();
            await EnsureInitializedLocked().ConfigureAwait(false);
            var status = await GetStatusLocked(cancellationToken).ConfigureAwait(false);
            var now = UtcTimestamp.From(UtcInstant.From(_timeProvider.GetUtcNow()));
            var hasPendingChanges = await _outbox.HasPendingAsync(cancellationToken).ConfigureAwait(false);
            if (status.IsReady.Value && status.Lag(now) <= maximumAge && !hasPendingChanges.Value)
            {
                return Result<ProjectionStatus>.Ok(status);
            }

            var refreshed = await RefreshLocked(rebuild: false, cancellationToken).ConfigureAwait(false);
            if (refreshed.IsError.Value && status.IsReady.Value)
            {
                var staleStatus = await GetStatusLocked(cancellationToken).ConfigureAwait(false);
                return Result<ProjectionStatus>.Ok(staleStatus);
            }

            return refreshed;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Result<ProjectionStatus>.Err(AnalyticsErrors.ProjectionUnavailable(
                NonEmptyString.From(PlainString.From("Projection freshness check")), exception));
        }
        finally
        {
            if (!leaseHeld)
            {
                _gate.Release();
            }
        }
    }

    public async Task<Result<ProjectionStatus>> RefreshAsync(CancellationToken cancellationToken = default, PlainBool rebuild = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            return await RefreshLocked(rebuild.Value, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Result<ProjectionStatus>.Err(AnalyticsErrors.ProjectionUnavailable(
                NonEmptyString.From(PlainString.From("Projection refresh")), exception));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Result<ProjectionStatus>> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await EnsureInitializedLocked().ConfigureAwait(false);
            return Result<ProjectionStatus>.Ok(await GetStatusLocked(cancellationToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Result<ProjectionStatus>.Err(AnalyticsErrors.ProjectionUnavailable(
                NonEmptyString.From(PlainString.From("Projection status")), exception));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Result<IReadOnlyList<AnalyticsRow>>> QueryRowsAsync(
        NonEmptyString sql,
        IReadOnlyList<AnalyticsParameter> parameters,
        PositiveInt maximumRows,
        CancellationToken cancellationToken = default,
        AnalyticsReadLease? readLease = null)
    {
        if (maximumRows.Value > AnalyticsLimits.MaxDashboardRows)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumRows));
        }

        var rows = new List<AnalyticsRow>(Math.Min(maximumRows.Value, 32));
        var result = await StreamRowsAsync(NES(sql), parameters, async (reader, token) =>
        {
            if (token.IsCancellationRequested || rows.Count >= maximumRows.Value)
            {
                return;
            }

            var values = new Dictionary<NonEmptyString, object?>(reader.FieldCount, EqualityComparer<NonEmptyString>.Default);
            for (var index = 0; index < reader.FieldCount; index++)
            {
                values[K(reader.GetName(index))] = await reader.IsDBNullAsync(index, token).ConfigureAwait(false) ? null : reader.GetValue(index);
            }

            rows.Add(new AnalyticsRow(values));
        }, cancellationToken, readLease).ConfigureAwait(false);

        return result.IsError.Value ? Result<IReadOnlyList<AnalyticsRow>>.Err(result.Error) : Result<IReadOnlyList<AnalyticsRow>>.Ok(rows);
    }

    public async Task<Result<NonNegativeLong>> StreamRowsAsync(
        NonEmptyString sql,
        IReadOnlyList<AnalyticsParameter> parameters,
        Func<DuckDBDataReader, CancellationToken, Task> consume,
        CancellationToken cancellationToken = default,
        AnalyticsReadLease? readLease = null)
    {
        ArgumentNullException.ThrowIfNull(consume);
        var leaseHeld = ValidateReadLease(readLease);
        if (!leaseHeld)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            ThrowIfDisposed();
            await EnsureInitializedLocked().ConfigureAwait(false);
            using var command = _connection!.CreateCommand();
            command.CommandText = sql.Value;
            command.UseStreamingMode = true;
            AddParameters(command, parameters);
            using var reader = (DuckDBDataReader)await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, cancellationToken).ConfigureAwait(false);
            var count = 0L;
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                count++;
                await consume(reader, cancellationToken).ConfigureAwait(false);
            }

            return Result<NonNegativeLong>.Ok(NonNegativeLong.From(PlainLong.From(count)));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Result<NonNegativeLong>.Err(AnalyticsErrors.ProjectionUnavailable(
                NonEmptyString.From(PlainString.From("Analytics query")), exception));
        }
        finally
        {
            if (!leaseHeld)
            {
                _gate.Release();
            }
        }
    }

    public async Task<Result<PlainBool>> CopyParquetAsync(
        NonEmptyString selectSql,
        IReadOnlyList<AnalyticsParameter> parameters,
        FilePathBrand destinationPath,
        CancellationToken cancellationToken = default,
        AnalyticsReadLease? readLease = null)
    {
        var leaseHeld = ValidateReadLease(readLease);
        if (!leaseHeld)
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            ThrowIfDisposed();
            await EnsureInitializedLocked().ConfigureAwait(false);
            using var command = _connection!.CreateCommand();
#pragma warning disable S2077 // SQL interpolation splices only generated placeholders, column lists, or constant identifiers; every value stays a bound parameter.
            command.CommandText = $"COPY ({selectSql.Value}) TO $destination (FORMAT PARQUET, COMPRESSION ZSTD, ROW_GROUP_SIZE 10000)";
#pragma warning restore S2077
            AddParameters(command, parameters);
            command.Parameters.Add(new DuckDBParameter("destination", Path.GetFullPath(destinationPath.Primitive.Value)));
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Result<PlainBool>.Err(AnalyticsErrors.ProjectionUnavailable(
                NonEmptyString.From(PlainString.From("Parquet export")), exception));
        }
        finally
        {
            if (!leaseHeld)
            {
                _gate.Release();
            }
        }
    }

    public async Task<Result<PlainBool>> RebuildAsync(CancellationToken cancellationToken = default)
    {
        var refreshed = await RefreshAsync(cancellationToken, rebuild: PlainBool.True).ConfigureAwait(false);
        return refreshed.Match(_ => Result<PlainBool>.Ok(PlainBool.True), error => Result<PlainBool>.Err(error));
    }

    public async Task<Result<PlainBool>> MaintainAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            var resources = _resources.Snapshot();
            if (resources.CriticalDiskPressure.Value)
            {
                return Result<PlainBool>.Err(AnalyticsErrors.DiskPressure());
            }

            await EnsureInitializedLocked().ConfigureAwait(false);
            using (var sqlite = _sqliteFactory.CreateConnection())
            {
                using var checkpoint = sqlite.CreateCommand();
                checkpoint.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                await checkpoint.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                using var optimize = sqlite.CreateCommand();
                optimize.CommandText = "PRAGMA optimize;";
                await optimize.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                using var integrity = sqlite.CreateCommand();
                integrity.CommandText = "PRAGMA quick_check(1);";
                var integrityResult = await integrity.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
                if (!string.Equals(integrityResult?.ToString(), "ok", StringComparison.OrdinalIgnoreCase))
                {
                    return Result<PlainBool>.Err(new DomainError(
                        NonEmptyString.From(PlainString.From("analytics.sqlite_integrity")),
                        NonEmptyString.From(PlainString.From("SQLite quick_check did not return ok.")),
                        NonEmptyString.From(PlainString.From("Database maintenance detected an integrity problem. No rows were deleted."))));
                }
            }

            await ExecuteNonQueryLocked("CHECKPOINT;").ConfigureAwait(false);
            CleanupTemporaryFiles();
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Result<PlainBool>.Err(AnalyticsErrors.ProjectionUnavailable(
                NonEmptyString.From(PlainString.From("Database maintenance")), exception));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Result<PlainBool>> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            await EnsureInitializedLocked().ConfigureAwait(false);
            var status = await GetStatusLocked(cancellationToken).ConfigureAwait(false);
            var resources = _resources.Snapshot();
            var now = UtcTimestamp.From(UtcInstant.From(_timeProvider.GetUtcNow()));
            var finishedAt = UtcTimestamp.From(UtcInstant.From(_timeProvider.GetUtcNow()));
            var outcome = resources.HardMemoryPressure.Value || resources.CriticalDiskPressure.Value || status.Lag(now) > TimeSpan.FromMinutes(30)
                ? "degraded"
                : "ok";
            var errorCode = resources.HardMemoryPressure.Value
                ? FailureCode.From(PlainString.From("MEMORY_PRESSURE"))
                : resources.CriticalDiskPressure.Value
                    ? FailureCode.From(PlainString.From("DISK_PRESSURE"))
                    : status.LastErrorCode;
            await _operationLog.WriteAsync(new AnalyticsOperationRecord(
                OperationId.From(PlainString.From(Guid.NewGuid().ToString("N"))),
                NonEmptyString.From(PlainString.From("health-check")),
                null,
                null,
                null,
                null,
                null,
                AnalyticsCohort.All,
                NonNegativeLong.Zero,
                NonNegativeLong.Zero,
                NonEmptyString.From(PlainString.From(outcome)),
                errorCode,
                now,
                finishedAt,
                NonNegativeLong.From(PlainLong.From(Math.Max(0L, (long)(finishedAt.Primitive.Value - now.Primitive.Value).TotalMilliseconds)))), cancellationToken).ConfigureAwait(false);
            return Result<PlainBool>.Ok(PlainBool.True);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Result<PlainBool>.Err(AnalyticsErrors.ProjectionUnavailable(
                NonEmptyString.From(PlainString.From("Health and disk check")), exception));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<Result<PlainBool>> RefreshRollupsAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            var refreshed = await RefreshLocked(rebuild: false, cancellationToken).ConfigureAwait(false);
            return refreshed.Match(_ => Result<PlainBool>.Ok(PlainBool.True), error => Result<PlainBool>.Err(error));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            return Result<PlainBool>.Err(AnalyticsErrors.ProjectionUnavailable(
                NonEmptyString.From(PlainString.From("Rollup refresh")), exception));
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _gate.Wait();
        try
        {
            _connection?.Dispose();
            _connection = null;
            _disposed = true;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task EnsureInitializedLocked()
    {
        if (_initialized)
        {
            return;
        }

        if (_connection is null)
        {
            var builder = new DuckDBConnectionStringBuilder
            {
                DataSource = _options.AnalyticsDatabasePath,
                AccessMode = DuckDBAccessMode.ReadWrite,
                Threads = AnalyticsLimits.DuckDbThreads,
                MemoryLimit = AnalyticsLimits.DuckDbMemoryLimit,
                TempDirectory = _tempDirectory,
                MaxTempDirectorySize = AnalyticsLimits.DuckDbTempLimit,
                EnableExternalAccess = true,
                AutoloadKnownExtensions = false,
                AutoinstallKnownExtensions = false,
                AllowUnsignedExtensions = false,
            };
            var connection = new DuckDBConnection(builder.ConnectionString);
            try
            {
                await connection.OpenAsync(CancellationToken.None).ConfigureAwait(false);
                _connection = connection;
            }
            catch
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        var projectionExisted = await DuckDbTableExistsLocked("projection_meta").ConfigureAwait(false);
        var previousSchemaVersion = 0;
        if (projectionExisted)
        {
            using var versionCmd = _connection.CreateCommand();
            versionCmd.CommandText = "SELECT COALESCE(MAX(schema_version), 0) FROM projection_meta WHERE id = 1;";
            previousSchemaVersion = Convert.ToInt32(await versionCmd.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false), CultureInfo.InvariantCulture);
        }

        await CreateSchemaLocked().ConfigureAwait(false);
        if (!projectionExisted || previousSchemaVersion < 5)
        {
            await _outbox.ResetAsync(CancellationToken.None).ConfigureAwait(false);
        }

        ReloadArchiveManifestLocked();
        var archivesVerified = await VerifyArchiveManifestLockedAsync(CancellationToken.None).ConfigureAwait(false);
        if (!archivesVerified)
        {
            await ExecuteNonQueryLocked("""
                DELETE FROM projection_archive_ranges;
                DELETE FROM projection_archived_keys;
                UPDATE projection_meta
                SET last_success_utc = NULL,
                    last_error_code = 'archive_manifest_invalid'
                WHERE id = 1;
                """).ConfigureAwait(false);
        }
        else if (_archiveManifest.Partitions.Count > 0)
        {
            await SyncArchiveStateLocked(CancellationToken.None).ConfigureAwait(false);
        }
        await RebuildObservationViewLocked().ConfigureAwait(false);
        _initialized = true;
    }

    private async Task CreateSchemaLocked()
    {
        await ExecuteNonQueryLocked($"""
            CREATE TABLE IF NOT EXISTS projection_projects (
                source_id VARCHAR NOT NULL,
                site_project_id BIGINT NOT NULL,
                project_key VARCHAR NOT NULL,
                title VARCHAR NOT NULL,
                url VARCHAR NOT NULL,
                owner_key VARCHAR,
                publish_time_number INTEGER,
                publish_time_text VARCHAR,
                proposal_count INTEGER,
                proposal_count_text VARCHAR,
                description_word_count INTEGER,
                has_list_markers BOOLEAN,
                budget_raw VARCHAR,
                budget_min DECIMAL(18,2),
                budget_max DECIMAL(18,2),
                budget_mid DECIMAL(18,2),
                budget_band VARCHAR,
                delivery_days INTEGER,
                project_status VARCHAR,
                enrichment_status VARCHAR,
                is_unread BOOLEAN,
                discovered_at TIMESTAMP,
                enriched_at TIMESTAMP,
                observed_at TIMESTAMP,
                content_hash VARCHAR NOT NULL,
                skill_count BIGINT,
                asset_count BIGINT,
                client_meta VARCHAR,
                project_type VARCHAR,
                renewal_period VARCHAR,
                executor_name VARCHAR,
                enrichment_error VARCHAR,
                enrichment_error_at TIMESTAMP,
                budget_shape VARCHAR,
                budget_currency_iso VARCHAR,
                budget_billing_unit VARCHAR,
                budget_quality_status VARCHAR,
                PRIMARY KEY (source_id, site_project_id)
            );
            ALTER TABLE projection_projects ADD COLUMN IF NOT EXISTS client_meta VARCHAR;
            ALTER TABLE projection_projects ADD COLUMN IF NOT EXISTS project_type VARCHAR;
            ALTER TABLE projection_projects ADD COLUMN IF NOT EXISTS renewal_period VARCHAR;
            ALTER TABLE projection_projects ADD COLUMN IF NOT EXISTS executor_name VARCHAR;
            ALTER TABLE projection_projects ADD COLUMN IF NOT EXISTS enrichment_error VARCHAR;
            ALTER TABLE projection_projects ADD COLUMN IF NOT EXISTS enrichment_error_at TIMESTAMP;
            ALTER TABLE projection_projects ADD COLUMN IF NOT EXISTS budget_shape VARCHAR;
            ALTER TABLE projection_projects ADD COLUMN IF NOT EXISTS budget_currency_iso VARCHAR;
            ALTER TABLE projection_projects ADD COLUMN IF NOT EXISTS budget_billing_unit VARCHAR;
            ALTER TABLE projection_projects ADD COLUMN IF NOT EXISTS budget_quality_status VARCHAR;
            CREATE TABLE IF NOT EXISTS projection_observations (
                event_id VARCHAR,
                source_id VARCHAR NOT NULL,
                site_project_id BIGINT NOT NULL,
                project_key VARCHAR NOT NULL,
                observed_at TIMESTAMP NOT NULL,
                content_hash VARCHAR NOT NULL,
                discovered_at TIMESTAMP,
                enriched_at TIMESTAMP,
                project_status VARCHAR,
                proposal_count INTEGER,
                budget_min DECIMAL(18,2),
                budget_max DECIMAL(18,2),
                budget_mid DECIMAL(18,2),
                budget_band VARCHAR,
                delivery_days INTEGER,
                enrichment_status VARCHAR,
                owner_key VARCHAR,
                skill_count BIGINT,
                asset_count BIGINT,
                description_word_count INTEGER,
                has_list_markers BOOLEAN,
                budget_shape VARCHAR,
                budget_currency_iso VARCHAR,
                budget_billing_unit VARCHAR,
                budget_quality_status VARCHAR,
                PRIMARY KEY (source_id, site_project_id, observed_at, content_hash)
            );
            CREATE TABLE IF NOT EXISTS projection_project_skills (
                source_id VARCHAR NOT NULL,
                project_key VARCHAR NOT NULL,
                skill_name VARCHAR NOT NULL,
                PRIMARY KEY (source_id, project_key, skill_name)
            );
            CREATE TABLE IF NOT EXISTS projection_assets (
                source_id VARCHAR NOT NULL,
                project_key VARCHAR NOT NULL,
                asset_id BIGINT NOT NULL,
                extension VARCHAR,
                size_bytes BIGINT,
                requires_auth BOOLEAN,
                PRIMARY KEY (source_id, asset_id)
            );
            CREATE TABLE IF NOT EXISTS projection_owners (
                source_id VARCHAR NOT NULL,
                owner_key VARCHAR NOT NULL,
                owner_id BIGINT NOT NULL,
                rating DOUBLE,
                completed_projects_count INTEGER,
                hiring_rate_percent DOUBLE,
                registered_at VARCHAR,
                open_projects_count INTEGER,
                in_progress_projects_count INTEGER,
                ongoing_communications_count INTEGER,
                last_seen_at TIMESTAMP,
                PRIMARY KEY (source_id, owner_key)
            );
            CREATE TABLE IF NOT EXISTS projection_backlog (
                source_id VARCHAR NOT NULL,
                project_key VARCHAR NOT NULL,
                discovered_at TIMESTAMP,
                retry_count INTEGER,
                status VARCHAR,
                last_error_code VARCHAR,
                last_error_at TIMESTAMP,
                PRIMARY KEY (source_id, project_key)
            );
            CREATE TABLE IF NOT EXISTS projection_watermarks (
                source_id VARCHAR PRIMARY KEY,
                last_success_utc TIMESTAMP,
                source_watermark_utc TIMESTAMP,
                rows_seen BIGINT,
                last_error_code VARCHAR,
                last_sequence BIGINT DEFAULT 0
            );
            ALTER TABLE projection_watermarks ADD COLUMN IF NOT EXISTS last_sequence BIGINT DEFAULT 0;
            CREATE TABLE IF NOT EXISTS projection_meta (
                id INTEGER PRIMARY KEY,
                schema_version INTEGER NOT NULL,
                last_success_utc TIMESTAMP,
                last_source_watermark_utc TIMESTAMP,
                projected_rows BIGINT,
                observation_rows BIGINT,
                last_error_code VARCHAR
            );
            CREATE TABLE IF NOT EXISTS projection_archive_ranges (
                partition_id VARCHAR PRIMARY KEY,
                from_utc TIMESTAMP NOT NULL,
                to_utc TIMESTAMP NOT NULL,
                created_at_utc TIMESTAMP NOT NULL
            );
            CREATE TABLE IF NOT EXISTS projection_archived_keys (
                source_id VARCHAR NOT NULL,
                site_project_id BIGINT NOT NULL,
                observed_at TIMESTAMP NOT NULL,
                content_hash VARCHAR NOT NULL,
                PRIMARY KEY (source_id, site_project_id, observed_at, content_hash)
            );
            CREATE TABLE IF NOT EXISTS projection_lifecycle_events (
                event_id BIGINT PRIMARY KEY,
                source_id VARCHAR NOT NULL,
                site_project_id BIGINT NOT NULL,
                project_key VARCHAR NOT NULL,
                event_type VARCHAR NOT NULL,
                previous_status VARCHAR,
                new_status VARCHAR,
                observed_at TIMESTAMP NOT NULL
            );
            CREATE TABLE IF NOT EXISTS projection_performers (
                source_id VARCHAR NOT NULL,
                performer_key VARCHAR NOT NULL,
                rating DOUBLE,
                completed_projects_count INTEGER,
                completion_rate DOUBLE,
                last_seen_at TIMESTAMP,
                PRIMARY KEY (source_id, performer_key)
            );
            CREATE TABLE IF NOT EXISTS projection_bids (
                source_id VARCHAR NOT NULL,
                site_project_id BIGINT NOT NULL,
                project_key VARCHAR NOT NULL,
                performer_key VARCHAR NOT NULL,
                bid_amount DOUBLE,
                delivered_days INTEGER,
                state VARCHAR,
                observed_at TIMESTAMP NOT NULL,
                PRIMARY KEY (source_id, site_project_id, performer_key)
            );
            CREATE TABLE IF NOT EXISTS projection_bidders (
                source_id VARCHAR NOT NULL,
                site_project_id BIGINT NOT NULL,
                project_key VARCHAR NOT NULL,
                performer_key VARCHAR NOT NULL,
                bid_amount DOUBLE,
                bid_text VARCHAR,
                delivered_days INTEGER,
                state VARCHAR,
                seen_at TIMESTAMP NOT NULL,
                PRIMARY KEY (source_id, site_project_id, performer_key)
            );
            CREATE TABLE IF NOT EXISTS projection_telemetry (
                id BIGINT PRIMARY KEY,
                source_id VARCHAR NOT NULL,
                event_type VARCHAR NOT NULL,
                occurred_at TIMESTAMP NOT NULL,
                severity VARCHAR NOT NULL,
                http_status INTEGER,
                latency_ms BIGINT,
                title_missing BOOLEAN NOT NULL,
                budget_missing BOOLEAN NOT NULL,
                skills_missing BOOLEAN NOT NULL,
                proposals_missing BOOLEAN NOT NULL
            );
            CREATE TABLE IF NOT EXISTS projection_storage_history (
                recorded_at TIMESTAMP PRIMARY KEY,
                sqlite_mb DOUBLE NOT NULL,
                duckdb_mb DOUBLE NOT NULL,
                archive_mb DOUBLE NOT NULL,
                attachments_mb DOUBLE NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_projection_projects_source_date
                ON projection_projects(source_id, discovered_at);
            CREATE INDEX IF NOT EXISTS idx_projection_observations_project_time
                ON projection_observations(source_id, site_project_id, observed_at);
            CREATE INDEX IF NOT EXISTS idx_projection_skills_name
                ON projection_project_skills(source_id, skill_name);
            ALTER TABLE projection_observations ADD COLUMN IF NOT EXISTS event_id VARCHAR;
            ALTER TABLE projection_observations ADD COLUMN IF NOT EXISTS budget_shape VARCHAR;
            ALTER TABLE projection_observations ADD COLUMN IF NOT EXISTS budget_currency_iso VARCHAR;
            ALTER TABLE projection_observations ADD COLUMN IF NOT EXISTS budget_billing_unit VARCHAR;
            ALTER TABLE projection_observations ADD COLUMN IF NOT EXISTS budget_quality_status VARCHAR;
            UPDATE projection_observations
            SET event_id = 'legacy:' || source_id || ':' || CAST(site_project_id AS VARCHAR) || ':' ||
                           CAST(observed_at AS VARCHAR) || ':' || content_hash
            WHERE event_id IS NULL;
            CREATE UNIQUE INDEX IF NOT EXISTS ux_projection_observations_event
                ON projection_observations(event_id);
            CREATE TABLE IF NOT EXISTS analytics_daily_rollup (
                source_id VARCHAR NOT NULL,
                observed_date DATE NOT NULL,
                observation_count BIGINT NOT NULL,
                project_count BIGINT NOT NULL,
                median_proposals DOUBLE,
                median_budget_mid DOUBLE,
                PRIMARY KEY (source_id, observed_date)
            );
            INSERT INTO projection_meta (id, schema_version, projected_rows, observation_rows)
            VALUES (1, 5, 0, 0) ON CONFLICT(id) DO NOTHING;
            UPDATE projection_meta
            SET schema_version = CASE WHEN schema_version < 5 THEN 5 ELSE schema_version END
            WHERE id = 1;
            """).ConfigureAwait(false);
    }

    private async Task<Result<ProjectionStatus>> RefreshLocked(bool rebuild, CancellationToken cancellationToken)
    {
        if (!rebuild)
        {
            await EnsureInitializedLocked().ConfigureAwait(false);
            return await RefreshIncrementalLocked(cancellationToken).ConfigureAwait(false);
        }

        await ExecuteNonQueryLocked("""
            DROP VIEW IF EXISTS analytics_observations;
            DROP TABLE IF EXISTS projection_projects;
            DROP TABLE IF EXISTS projection_observations;
            DROP TABLE IF EXISTS projection_project_skills;
            DROP TABLE IF EXISTS projection_assets;
            DROP TABLE IF EXISTS projection_owners;
            DROP TABLE IF EXISTS projection_backlog;
            DROP TABLE IF EXISTS projection_watermarks;
            DROP TABLE IF EXISTS projection_meta;
            DROP TABLE IF EXISTS projection_archive_ranges;
            DROP TABLE IF EXISTS projection_archived_keys;
            DROP TABLE IF EXISTS projection_lifecycle_events;
            DROP TABLE IF EXISTS projection_performers;
            DROP TABLE IF EXISTS projection_bids;
            DROP TABLE IF EXISTS projection_bidders;
            DROP TABLE IF EXISTS projection_telemetry;
            DROP TABLE IF EXISTS projection_storage_history;
            """).ConfigureAwait(false);
        _initialized = false;
        return await RebuildLocked(cancellationToken).ConfigureAwait(false);
    }

    private async Task<Result<ProjectionStatus>> RebuildLocked(CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            await EnsureInitializedLocked().ConfigureAwait(false);

            await ExecuteNonQueryLocked("""
                DROP TABLE IF EXISTS incoming_projects;
                DROP TABLE IF EXISTS seen_project_keys;
                CREATE TEMP TABLE incoming_projects AS
                    SELECT *, CAST(NULL AS VARCHAR) AS event_id FROM projection_projects LIMIT 0;
                CREATE TEMP TABLE seen_project_keys (source_id VARCHAR, project_key VARCHAR, PRIMARY KEY(source_id, project_key));
                DELETE FROM incoming_projects;
                DELETE FROM seen_project_keys;
                """).ConfigureAwait(false);

            using var sqlite = _sqliteFactory.CreateConnection();
            var refreshedAt = DateTime.SpecifyKind(_timeProvider.GetUtcNow().UtcDateTime, DateTimeKind.Utc);
            var hasSnapshots = await TableExistsAsync(sqlite, "project_snapshots", cancellationToken).ConfigureAwait(false);
            var invalidTimestamps = 0;

            if (hasSnapshots)
            {
                var lastSnapshotId = long.MinValue;
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    using var command = sqlite.CreateCommand();
#pragma warning disable S2077 // SQL interpolation splices only generated placeholders, column lists, or constant identifiers; every value stays a bound parameter.
                    command.CommandText = $"""
                        SELECT {SnapshotProjectionColumns},
                               NULL, NULL, NULL, NULL,
                               'snapshot:' || CAST(s.snapshot_id AS TEXT), s.observed_at_utc, s.content_hash,
                               s.snapshot_id,
                               s.budget_shape, s.budget_currency_iso, s.budget_billing_unit, s.budget_quality_status
                        FROM project_snapshots s
                        JOIN projects p ON p.project_id = s.project_id
                        {ReadStateJoin}
                        WHERE s.snapshot_id > @last_id
                        ORDER BY s.snapshot_id
                        LIMIT @batch_size;
                        """;
#pragma warning restore S2077
                    command.Parameters.AddWithValue("@last_id", lastSnapshotId);
                    command.Parameters.AddWithValue("@batch_size", AnalyticsLimits.ProjectionBatchSize);
                    var batch = new List<ProjectionFact>(AnalyticsLimits.ProjectionBatchSize);
                    using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
                    {
                        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                        {
                            batch.Add(ProjectionFactMapper.MapSnapshot(reader, _registry));
                        }
                    }

                    if (batch.Count == 0)
                    {
                        break;
                    }

                    await WriteProjectBatchLocked(batch, cancellationToken).ConfigureAwait(false);
                    lastSnapshotId = batch[^1].SourceEventId.Value;
                    if (batch.Count < AnalyticsLimits.ProjectionBatchSize)
                    {
                        break;
                    }
                }
            }

            var lastProjectId = long.MinValue;
            var fallbackFilter = hasSnapshots
                ? "AND NOT EXISTS (SELECT 1 FROM project_snapshots s WHERE s.project_id = p.project_id)"
                : string.Empty;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var command = sqlite.CreateCommand();
#pragma warning disable S2077 // SQL interpolation splices only generated placeholders, column lists, or constant identifiers; every value stays a bound parameter.
                command.CommandText = $"""
                    SELECT {CurrentProjectionColumns},
                           NULL, COALESCE(p.enriched_at, p.discovered_at), NULL,
                           p.project_id
                    FROM projects p
                    {ReadStateJoin}
                    WHERE p.project_id > @last_id {fallbackFilter}
                    ORDER BY p.project_id
                    LIMIT @batch_size;
                    """;
#pragma warning restore S2077
                command.Parameters.AddWithValue("@last_id", lastProjectId);
                command.Parameters.AddWithValue("@batch_size", AnalyticsLimits.ProjectionBatchSize);
                var batch = new List<ProjectionFact>(AnalyticsLimits.ProjectionBatchSize);
                using (var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
                {
                    while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    {
                        var fact = ProjectionFactMapper.MapCurrent(reader, _registry);
                        batch.Add(fact);
                        if (fact.ObservedAtUtc.Value == new DateTimeOffset(DateTime.UnixEpoch))
                        {
                            invalidTimestamps++;
                        }
                    }
                }

                if (batch.Count == 0)
                {
                    break;
                }

                await WriteProjectBatchLocked(batch, cancellationToken).ConfigureAwait(false);
                lastProjectId = batch[^1].SourceEventId.Value;
                if (batch.Count < AnalyticsLimits.ProjectionBatchSize)
                {
                    break;
                }
            }

            await ReconcileRemovedProjectsLocked().ConfigureAwait(false);
            await RewriteProjectRelationsLocked(sqlite, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            await ProjectOwnersAsync(sqlite, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            await ProjectBacklogAsync(sqlite, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            await ProjectSupplementaryTablesAsync(sqlite, refreshedAt, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var sourceWatermark = await WriteDuckDbWatermarksAsync(refreshedAt).ConfigureAwait(false);
            await _outbox.MarkAllProcessedAsync(cancellationToken).ConfigureAwait(false);
            await RefreshRollupsLocked().ConfigureAwait(false);
            await RebuildObservationViewLocked().ConfigureAwait(false);

            var counts = await QueryRowsAsyncLocked("""
                SELECT CAST((SELECT COUNT(*) FROM projection_projects) AS BIGINT) AS projects,
                       CAST((SELECT COUNT(*) FROM analytics_observations) AS BIGINT) AS observations;
                """, [], 1).ConfigureAwait(false);
            await ExecuteNonQueryLocked("""
                UPDATE projection_meta SET
                    last_success_utc = $now,
                    last_source_watermark_utc = $watermark,
                    projected_rows = $projects,
                    observation_rows = $observations,
                    last_error_code = $warning
                WHERE id = 1;
                """,
            [
                new(NonEmptyString.From(PlainString.From("$now")), refreshedAt),
                new(NonEmptyString.From(PlainString.From("$watermark")), sourceWatermark),
                new(NonEmptyString.From(PlainString.From("$projects")), counts[0].Long(K("projects"))),
                new(NonEmptyString.From(PlainString.From("$observations")), counts[0].Long(K("observations"))),
                new(NonEmptyString.From(PlainString.From("$warning")), _archiveErrorCode ?? (invalidTimestamps > 0 ? "source_timestamp_invalid" : null)),
            ]).ConfigureAwait(false);
            return Result<ProjectionStatus>.Ok(await GetStatusLocked(cancellationToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            try
            {
                if (_connection?.State == ConnectionState.Open)
                {
                    await ExecuteNonQueryLocked("UPDATE projection_meta SET last_error_code = 'projection_refresh_failed' WHERE id = 1;").ConfigureAwait(false);
                }
            }
            catch (Exception cleanupException) when (cleanupException is DuckDBException or InvalidOperationException)
            {
                // Preserve the original failure; a broken projection must not hide it behind cleanup.
            }

            return Result<ProjectionStatus>.Err(AnalyticsErrors.ProjectionUnavailable(
                NonEmptyString.From(PlainString.From("Projection refresh")), exception));
        }
    }

    private sealed record ProjectionBatchWriteResult(
        long NewProjects,
        long NewObservations,
        IReadOnlyList<DateTime> ObservedDates);

    private async Task<ProjectionBatchWriteResult> WriteProjectBatchLocked(
        IReadOnlyList<ProjectionFact> batch,
        CancellationToken cancellationToken,
        bool writeObservations = true)
    {
        if (batch.Count == 0)
        {
            return new ProjectionBatchWriteResult(0, 0, []);
        }

        using var transaction = (DuckDBTransaction)(await _connection!.BeginTransactionAsync(cancellationToken).ConfigureAwait(false));
        using (var appender = _connection.CreateAppender("incoming_projects"))
        {
            foreach (var fact in batch)
            {
                appender.AppendRow(fact, static (row, value) =>
                {
                    row.AppendValue(value.SourceId.Value)
                        .AppendValue(value.SiteProjectId.Primitive.Value)
                        .AppendValue(value.ProjectKey.Primitive.Value)
                        .AppendValue(ProjectionFactMapper.Bounded(value.Title, PlainInt.From(1_000))?.Value)
                        .AppendValue(ProjectionFactMapper.Bounded(value.Url, PlainInt.From(2_048))?.Value)
                        .AppendValue(value.OwnerKey?.Primitive.Value)
                        .AppendValue(value.PublishTimeNumber.Value)
                        .AppendValue(value.PublishTimeText.Value)
                        .AppendValue(value.ProposalCount.Value)
                        .AppendValue(value.ProposalCountText.Value)
                        .AppendValue(value.DescriptionWordCount?.Value)
                        .AppendValue(value.HasListMarkers.Value)
                        .AppendValue(value.BudgetRaw?.Value)
                        .AppendValue(value.BudgetMin?.Value)
                        .AppendValue(value.BudgetMax?.Value)
                        .AppendValue(value.BudgetMid?.Value)
                        .AppendValue(value.BudgetBand?.Primitive.Value)
                        .AppendValue(value.DeliveryDays?.Value)
                        .AppendValue(value.ProjectStatus?.Value)
                        .AppendValue(value.EnrichmentStatus.Value)
                        .AppendValue(value.IsUnread.Value)
                        .AppendValue(value.DiscoveredAtUtc?.Value.UtcDateTime)
                        .AppendValue(value.EnrichedAtUtc?.Value.UtcDateTime)
                        .AppendValue(value.ObservedAtUtc.Value.UtcDateTime)
                        .AppendValue(value.ContentHash.Value)
                        .AppendValue(value.SkillCount.Value)
                        .AppendValue(value.AssetCount.Value)
                        .AppendValue(value.ClientMeta?.Value)
                        .AppendValue(value.ProjectType?.Value)
                        .AppendValue(value.RenewalPeriod?.Value)
                        .AppendValue(value.ExecutorName?.Value)
                        .AppendValue(value.EnrichmentError?.Value)
                        .AppendValue(value.EnrichmentErrorAtUtc?.Value.UtcDateTime)
                        .AppendValue(value.BudgetShape.Value)
                        .AppendValue(value.BudgetCurrencyIso?.Value)
                        .AppendValue(value.BudgetBillingUnit.Value)
                        .AppendValue(value.BudgetQualityStatus.Value)
                        .AppendValue(value.EventId.Value);
                });
            }
        }

        long newProjects;
        long newObservations;
        using (var countCommand = _connection.CreateCommand())
        {
            countCommand.Transaction = transaction;
            countCommand.CommandText = """
                SELECT CAST(COUNT(*) AS BIGINT) FROM (
                    SELECT DISTINCT i.source_id, i.site_project_id
                    FROM incoming_projects i
                    WHERE NOT EXISTS (
                        SELECT 1 FROM projection_projects p
                        WHERE p.source_id = i.source_id AND p.site_project_id = i.site_project_id
                    )
                ) new_projects;
                """;
            newProjects = Convert.ToInt64(await countCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
        }

        using (var countCommand = _connection.CreateCommand())
        {
            countCommand.Transaction = transaction;
            countCommand.CommandText = writeObservations
                ? """
                    SELECT CAST(COUNT(*) AS BIGINT)
                    FROM incoming_projects i
                    WHERE NOT EXISTS (
                        SELECT 1 FROM projection_observations o
                        WHERE o.source_id = i.source_id AND o.site_project_id = i.site_project_id
                          AND o.observed_at = i.observed_at AND o.content_hash = i.content_hash
                    )
                    AND NOT EXISTS (
                        SELECT 1 FROM projection_archived_keys k
                        WHERE k.source_id = i.source_id AND k.site_project_id = i.site_project_id
                          AND k.observed_at = i.observed_at AND k.content_hash = i.content_hash
                    )
                    AND (
                        i.event_id LIKE 'snapshot:%'
                        OR NOT EXISTS (
                            SELECT 1 FROM projection_archived_keys archived_project
                            WHERE archived_project.source_id = i.source_id
                              AND archived_project.site_project_id = i.site_project_id
                        )
                    );
                    """
                : "SELECT CAST(0 AS BIGINT);";
            newObservations = Convert.ToInt64(await countCommand.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
        }

        var observationInsertSql = writeObservations
            ? $"""
                INSERT INTO projection_observations ({ObservationColumns})
                SELECT {ObservationColumns} FROM incoming_projects i
                WHERE NOT EXISTS (
                    SELECT 1 FROM projection_archived_keys k
                    WHERE k.source_id = i.source_id AND k.site_project_id = i.site_project_id
                      AND k.observed_at = i.observed_at AND k.content_hash = i.content_hash
                )
                AND (
                    i.event_id LIKE 'snapshot:%'
                    OR NOT EXISTS (
                        SELECT 1 FROM projection_archived_keys archived_project
                        WHERE archived_project.source_id = i.source_id
                          AND archived_project.site_project_id = i.site_project_id
                    )
                )
                ON CONFLICT DO NOTHING;
                """
            : string.Empty;
        await ExecuteNonQueryLocked($"""
            {observationInsertSql}
            INSERT INTO projection_projects ({ProjectColumns})
            SELECT {ProjectColumns} FROM incoming_projects
            ON CONFLICT(source_id, site_project_id) DO UPDATE SET
                title = excluded.title,
                url = excluded.url,
                owner_key = excluded.owner_key,
                publish_time_number = excluded.publish_time_number,
                publish_time_text = excluded.publish_time_text,
                proposal_count = excluded.proposal_count,
                proposal_count_text = excluded.proposal_count_text,
                description_word_count = excluded.description_word_count,
                has_list_markers = excluded.has_list_markers,
                budget_raw = excluded.budget_raw,
                budget_min = excluded.budget_min,
                budget_max = excluded.budget_max,
                budget_mid = excluded.budget_mid,
                budget_band = excluded.budget_band,
                delivery_days = excluded.delivery_days,
                project_status = excluded.project_status,
                enrichment_status = excluded.enrichment_status,
                is_unread = excluded.is_unread,
                discovered_at = excluded.discovered_at,
                enriched_at = excluded.enriched_at,
                observed_at = excluded.observed_at,
                content_hash = excluded.content_hash,
                skill_count = excluded.skill_count,
                asset_count = excluded.asset_count,
                client_meta = excluded.client_meta,
                project_type = excluded.project_type,
                renewal_period = excluded.renewal_period,
                executor_name = excluded.executor_name,
                enrichment_error = excluded.enrichment_error,
                enrichment_error_at = excluded.enrichment_error_at,
                budget_shape = excluded.budget_shape,
                budget_currency_iso = excluded.budget_currency_iso,
                budget_billing_unit = excluded.budget_billing_unit,
                budget_quality_status = excluded.budget_quality_status
            WHERE excluded.observed_at >= projection_projects.observed_at;
            INSERT INTO seen_project_keys SELECT source_id, project_key FROM incoming_projects
            ON CONFLICT DO NOTHING;
            UPDATE projection_meta
            SET projected_rows = projected_rows + $newProjects,
                observation_rows = observation_rows + $newObservations
            WHERE id = 1;
            """,
            [
                new(NonEmptyString.From(PlainString.From("$newProjects")), newProjects),
                new(NonEmptyString.From(PlainString.From("$newObservations")), newObservations),
            ], transaction: transaction).ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteNonQueryLocked("DELETE FROM incoming_projects;").ConfigureAwait(false);
        return new ProjectionBatchWriteResult(
            newProjects,
            newObservations,
            batch.Select(fact => fact.ObservedAtUtc.Value.Date).Distinct().ToArray());
    }

    private async Task RewriteProjectRelationsLocked(SqliteConnection sqlite, CancellationToken cancellationToken)
    {
        using var transaction = (DuckDBTransaction)await _connection!.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteNonQueryLocked("""
            DELETE FROM projection_project_skills;
            DELETE FROM projection_assets;
            """, transaction: transaction).ConfigureAwait(false);

        using (var command = sqlite.CreateCommand())
        {
            command.CommandText = """
                SELECT p.source_id, p.source_id || ':' || CAST(p.site_project_id AS TEXT), s.name
                FROM projects p JOIN project_skills s ON s.project_id = p.project_id
                ORDER BY p.project_id, s.name;
                """;
            using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            using var appender = _connection.CreateAppender("projection_project_skills");
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                appender.AppendRow((reader.GetString(0), reader.GetString(1), reader.GetString(2)), static (row, state) =>
                {
                    var (source, key, skill) = state;
                    row.AppendValue(source).AppendValue(key).AppendValue(ProjectionFactMapper.Bounded(PlainString.From(skill), PlainInt.From(256))?.Value);
                });
            }
        }

        using (var command = sqlite.CreateCommand())
        {
            command.CommandText = """
                SELECT p.source_id, p.source_id || ':' || CAST(p.site_project_id AS TEXT),
                       a.asset_id, a.extension, a.size_bytes, a.requires_auth
                FROM projects p JOIN assets a ON a.project_id = p.project_id;
                """;
            using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            using var appender = _connection.CreateAppender("projection_assets");
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                appender.AppendRow((reader, 0), static (row, state) =>
                {
                    var (sourceReader, _) = state;
                    row.AppendValue(sourceReader.GetString(0))
                        .AppendValue(sourceReader.GetString(1))
                        .AppendValue(sourceReader.GetInt64(2))
                        .AppendValue(ProjectionFactMapper.Bounded(sourceReader.IsDBNull(3) ? (PlainString?)null : PlainString.From(sourceReader.GetString(3)), PlainInt.From(32))?.Value)
                        .AppendValue(sourceReader.IsDBNull(4) ? (long?)null : sourceReader.GetInt64(4))
                        .AppendValue(!sourceReader.IsDBNull(5) && sourceReader.GetInt64(5) != 0);
                });
            }
        }

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task ReconcileRemovedProjectsLocked()
    {
        await ExecuteNonQueryLocked("""
            DELETE FROM projection_projects WHERE NOT EXISTS (
                SELECT 1 FROM seen_project_keys k
                WHERE k.source_id = projection_projects.source_id AND k.project_key = projection_projects.project_key
            );
            DELETE FROM projection_project_skills WHERE NOT EXISTS (
                SELECT 1 FROM seen_project_keys k
                WHERE k.source_id = projection_project_skills.source_id AND k.project_key = projection_project_skills.project_key
            );
            DELETE FROM projection_assets WHERE NOT EXISTS (
                SELECT 1 FROM seen_project_keys k
                WHERE k.source_id = projection_assets.source_id AND k.project_key = projection_assets.project_key
            );
            """).ConfigureAwait(false);
    }

    private async Task ProjectOwnersAsync(SqliteConnection sqlite, CancellationToken cancellationToken)
    {
        await ExecuteNonQueryLocked("""
            DROP TABLE IF EXISTS incoming_owners;
            CREATE TEMP TABLE incoming_owners AS SELECT * FROM projection_owners LIMIT 0;
            """).ConfigureAwait(false);
        using var command = sqlite.CreateCommand();
        command.CommandText = """
            SELECT source_id, owner_id, rating, completed_projects_count, hiring_rate_percent,
                   registered_at, open_projects_count, in_progress_projects_count,
                   ongoing_communications_count, last_seen_at
            FROM owners ORDER BY owner_id;
            """;
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var transaction = (DuckDBTransaction)await _connection!.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteNonQueryLocked("DELETE FROM incoming_owners;", transaction: transaction).ConfigureAwait(false);
            using (var appender = _connection.CreateAppender("incoming_owners"))
            {
                appender.AppendRow(reader, static (row, value) =>
                {
                    var source = value.GetString(0);
                    var ownerId = value.GetInt64(1);
                    row.AppendValue(source)
                        .AppendValue(CanonicalEntityKey.OwnerKey(NonEmptyString.From(PlainString.From(source)), OwnerId.From(PlainLong.From(ownerId))).Primitive.Value)
                        .AppendValue(ownerId)
                        .AppendValue(value.IsDBNull(2) ? (double?)null : value.GetDouble(2))
                        .AppendValue(value.IsDBNull(3) ? (int?)null : value.GetInt32(3))
                        .AppendValue(value.IsDBNull(4) ? (double?)null : value.GetDouble(4))
                        .AppendValue(ProjectionFactMapper.Bounded(value.IsDBNull(5) ? (PlainString?)null : PlainString.From(value.GetString(5)), PlainInt.From(128))?.Value)
                        .AppendValue(value.IsDBNull(6) ? (int?)null : value.GetInt32(6))
                        .AppendValue(value.IsDBNull(7) ? (int?)null : value.GetInt32(7))
                        .AppendValue(value.IsDBNull(8) ? (int?)null : value.GetInt32(8))
                        .AppendValue(ProjectionFactMapper.ParseUtc(value.IsDBNull(9) ? null : PlainString.From(value.GetString(9)))?.Value.UtcDateTime);
                });
            }

            await ExecuteNonQueryLocked("""
                INSERT INTO projection_owners SELECT * FROM incoming_owners
                ON CONFLICT(source_id, owner_key) DO UPDATE SET
                    owner_id = excluded.owner_id,
                    rating = excluded.rating,
                    completed_projects_count = excluded.completed_projects_count,
                    hiring_rate_percent = excluded.hiring_rate_percent,
                    registered_at = excluded.registered_at,
                    open_projects_count = excluded.open_projects_count,
                    in_progress_projects_count = excluded.in_progress_projects_count,
                    ongoing_communications_count = excluded.ongoing_communications_count,
                    last_seen_at = excluded.last_seen_at;
                """, transaction: transaction).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task ProjectBacklogAsync(SqliteConnection sqlite, CancellationToken cancellationToken)
    {
        await ExecuteNonQueryLocked("""
            DROP TABLE IF EXISTS incoming_backlog;
            CREATE TEMP TABLE incoming_backlog AS SELECT * FROM projection_backlog LIMIT 0;
            """).ConfigureAwait(false);
        var hasAdminWorkItems = false;
        using (var probe = sqlite.CreateCommand())
        {
            probe.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = 'admin_work_items';";
            hasAdminWorkItems = await probe.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null;
        }

        const string backlogQuery = """
            SELECT b.source_id,
                   COALESCE(p.source_id || ':' || CAST(p.site_project_id AS TEXT),
                            b.source_id || ':internal:' || CAST(b.project_id AS TEXT)) AS project_key,
                   b.discovered_at, b.retry_count, b.status, b.last_error_code, b.last_error_at
            FROM discovery_backlog b
            LEFT JOIN projects p ON p.source_id = b.source_id AND p.project_id = b.project_id
            """;
        const string adminWorkQuery = """
            UNION ALL
            SELECT w.source_id,
                   w.source_id || ':' || CAST(w.site_project_id AS TEXT) || ':' || w.kind AS project_key,
                   p.discovered_at, w.attempt_count, w.status, w.last_error_code, w.last_error_at_utc
            FROM admin_work_items w
            LEFT JOIN projects p ON p.source_id = w.source_id AND p.site_project_id = w.site_project_id
            """;
        using var command = sqlite.CreateCommand();
#pragma warning disable S2077 // backlogQuery/adminWorkQuery are generated SQL fragments built from fixed column lists; every value stays a bound parameter.
        command.CommandText = backlogQuery + (hasAdminWorkItems ? " " + adminWorkQuery : string.Empty)
            + " ORDER BY 1, 2;";
#pragma warning restore S2077
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = (DuckDBTransaction)await _connection!.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteNonQueryLocked("DELETE FROM projection_backlog;", transaction: transaction).ConfigureAwait(false);
        using (var appender = _connection.CreateAppender("incoming_backlog"))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                appender.AppendRow(reader, static (row, value) =>
                {
                    row.AppendValue(value.GetString(0))
                        .AppendValue(value.GetString(1))
                        .AppendValue(ProjectionFactMapper.ParseUtc(value.IsDBNull(2) ? (PlainString?)null : PlainString.From(value.GetString(2)))?.Value.UtcDateTime)
                        .AppendValue(value.IsDBNull(3) ? (int?)null : value.GetInt32(3))
                        .AppendValue(ProjectionFactMapper.Bounded(value.IsDBNull(4) ? (PlainString?)null : PlainString.From(value.GetString(4)), PlainInt.From(64))?.Value)
                        .AppendValue(ProjectionFactMapper.Bounded(value.IsDBNull(5) ? (PlainString?)null : PlainString.From(value.GetString(5)), PlainInt.From(128))?.Value)
                        .AppendValue(ProjectionFactMapper.ParseUtc(value.IsDBNull(6) ? (PlainString?)null : PlainString.From(value.GetString(6)))?.Value.UtcDateTime);
                });
            }
        }

        await ExecuteNonQueryLocked("INSERT INTO projection_backlog SELECT * FROM incoming_backlog;", transaction: transaction).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task ProjectSupplementaryTablesAsync(
        SqliteConnection sqlite,
        DateTime refreshedAtUtc,
        CancellationToken cancellationToken)
    {
        await ProjectLifecycleEventsAsync(sqlite, cancellationToken).ConfigureAwait(false);
        await ProjectPerformersAsync(sqlite, cancellationToken).ConfigureAwait(false);
        await ProjectBidsAsync(sqlite, cancellationToken).ConfigureAwait(false);
        await ProjectBiddersAsync(sqlite, cancellationToken).ConfigureAwait(false);
        await ProjectTelemetryAsync(sqlite, cancellationToken).ConfigureAwait(false);
        await RecordStorageHistoryAsync(refreshedAtUtc).ConfigureAwait(false);
    }

    private async Task ProjectLifecycleEventsAsync(SqliteConnection sqlite, CancellationToken cancellationToken)
    {
        if (!await TableExistsAsync(sqlite, "lifecycle_events", cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        await ExecuteNonQueryLocked("""
            DROP TABLE IF EXISTS incoming_lifecycle_events;
            CREATE TEMP TABLE incoming_lifecycle_events AS SELECT * FROM projection_lifecycle_events LIMIT 0;
            """).ConfigureAwait(false);

        using var command = sqlite.CreateCommand();
        command.CommandText = """
            SELECT event_id, source_id, site_project_id, event_type, previous_status, new_status, observed_at_utc
            FROM lifecycle_events
            ORDER BY event_id;
            """;
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = (DuckDBTransaction)await _connection!.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteNonQueryLocked("DELETE FROM projection_lifecycle_events;", transaction: transaction).ConfigureAwait(false);
        using (var appender = _connection.CreateAppender("incoming_lifecycle_events"))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                appender.AppendRow(reader, static (row, value) =>
                {
                    var source = value.GetString(1);
                    var siteId = value.GetInt64(2);
                    row.AppendValue(value.GetInt64(0))
                        .AppendValue(source)
                        .AppendValue(siteId)
                        .AppendValue(CanonicalEntityKey.ProjectKey(NonEmptyString.From(PlainString.From(source)), SiteProjectId.From(PlainLong.From(siteId))).Primitive.Value)
                        .AppendValue(ProjectionFactMapper.Bounded(PlainString.From(value.GetString(3)), PlainInt.From(64))?.Value)
                        .AppendValue(ProjectionFactMapper.Bounded(value.IsDBNull(4) ? (PlainString?)null : PlainString.From(value.GetString(4)), PlainInt.From(64))?.Value)
                        .AppendValue(ProjectionFactMapper.Bounded(value.IsDBNull(5) ? (PlainString?)null : PlainString.From(value.GetString(5)), PlainInt.From(64))?.Value)
                        .AppendValue(ProjectionFactMapper.ParseUtc(PlainString.From(value.GetString(6)))?.Value.UtcDateTime ?? DateTime.UnixEpoch);
                });
            }
        }

        await ExecuteNonQueryLocked("INSERT INTO projection_lifecycle_events SELECT * FROM incoming_lifecycle_events;", transaction: transaction).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task ProjectPerformersAsync(SqliteConnection sqlite, CancellationToken cancellationToken)
    {
        if (!await TableExistsAsync(sqlite, "performers", cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        await ExecuteNonQueryLocked("""
            DROP TABLE IF EXISTS incoming_performers;
            CREATE TEMP TABLE incoming_performers AS SELECT * FROM projection_performers LIMIT 0;
            """).ConfigureAwait(false);

        using var command = sqlite.CreateCommand();
        command.CommandText = """
            SELECT source_id, performer_key, rating, completed_projects_count, completion_rate, last_seen_at
            FROM performers
            ORDER BY source_id, performer_key;
            """;
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = (DuckDBTransaction)await _connection!.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteNonQueryLocked("DELETE FROM projection_performers;", transaction: transaction).ConfigureAwait(false);
        using (var appender = _connection.CreateAppender("incoming_performers"))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                appender.AppendRow(reader, static (row, value) =>
                {
                    row.AppendValue(value.GetString(0))
                        .AppendValue(ProjectionFactMapper.Bounded(PlainString.From(value.GetString(1)), PlainInt.From(128))?.Value)
                        .AppendValue(value.IsDBNull(2) ? (double?)null : value.GetDouble(2))
                        .AppendValue(value.IsDBNull(3) ? (int?)null : value.GetInt32(3))
                        .AppendValue(value.IsDBNull(4) ? (double?)null : value.GetDouble(4))
                        .AppendValue(ProjectionFactMapper.ParseUtc(value.IsDBNull(5) ? (PlainString?)null : PlainString.From(value.GetString(5)))?.Value.UtcDateTime);
                });
            }
        }

        await ExecuteNonQueryLocked("INSERT INTO projection_performers SELECT * FROM incoming_performers;", transaction: transaction).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task ProjectBidsAsync(SqliteConnection sqlite, CancellationToken cancellationToken)
    {
        if (!await TableExistsAsync(sqlite, "project_bidders", cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        await ExecuteNonQueryLocked("""
            DROP TABLE IF EXISTS incoming_bids;
            CREATE TEMP TABLE incoming_bids AS SELECT * FROM projection_bids LIMIT 0;
            """).ConfigureAwait(false);

        using var command = sqlite.CreateCommand();
        command.CommandText = """
            SELECT source_id, site_project_id, performer_key, bid_amount, delivered_days, state, seen_at
            FROM project_bidders
            ORDER BY source_id, site_project_id, performer_key;
            """;
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = (DuckDBTransaction)await _connection!.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteNonQueryLocked("DELETE FROM projection_bids;", transaction: transaction).ConfigureAwait(false);
        using (var appender = _connection.CreateAppender("incoming_bids"))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                appender.AppendRow(reader, static (row, value) =>
                {
                    var source = value.GetString(0);
                    var siteId = value.GetInt64(1);
                    row.AppendValue(source)
                        .AppendValue(siteId)
                        .AppendValue(CanonicalEntityKey.ProjectKey(NonEmptyString.From(PlainString.From(source)), SiteProjectId.From(PlainLong.From(siteId))).Primitive.Value)
                        .AppendValue(ProjectionFactMapper.Bounded(PlainString.From(value.GetString(2)), PlainInt.From(128))?.Value)
                        .AppendValue(value.IsDBNull(3) ? (double?)null : value.GetDouble(3))
                        .AppendValue(value.IsDBNull(4) ? (int?)null : value.GetInt32(4))
                        .AppendValue(ProjectionFactMapper.Bounded(value.IsDBNull(5) ? (PlainString?)null : PlainString.From(value.GetString(5)), PlainInt.From(64))?.Value)
                        .AppendValue(ProjectionFactMapper.ParseUtc(value.IsDBNull(6) ? (PlainString?)null : PlainString.From(value.GetString(6)))?.Value.UtcDateTime ?? DateTime.UnixEpoch);
                });
            }
        }

        await ExecuteNonQueryLocked("INSERT INTO projection_bids SELECT * FROM incoming_bids;", transaction: transaction).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task ProjectBiddersAsync(SqliteConnection sqlite, CancellationToken cancellationToken)
    {
        if (!await TableExistsAsync(sqlite, "project_bidders", cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        await ExecuteNonQueryLocked("""
            DROP TABLE IF EXISTS incoming_bidders;
            CREATE TEMP TABLE incoming_bidders AS SELECT * FROM projection_bidders LIMIT 0;
            """).ConfigureAwait(false);

        using var command = sqlite.CreateCommand();
        command.CommandText = """
            SELECT source_id, site_project_id, performer_key, bid_amount, bid_text, delivered_days, state, seen_at
            FROM project_bidders
            ORDER BY source_id, site_project_id, performer_key;
            """;
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = (DuckDBTransaction)await _connection!.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteNonQueryLocked("DELETE FROM projection_bidders;", transaction: transaction).ConfigureAwait(false);
        using (var appender = _connection.CreateAppender("incoming_bidders"))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                appender.AppendRow(reader, static (row, value) =>
                {
                    var source = value.GetString(0);
                    var siteId = value.GetInt64(1);
                    row.AppendValue(source)
                        .AppendValue(siteId)
                        .AppendValue(CanonicalEntityKey.ProjectKey(NonEmptyString.From(PlainString.From(source)), SiteProjectId.From(PlainLong.From(siteId))).Primitive.Value)
                        .AppendValue(ProjectionFactMapper.Bounded(PlainString.From(value.GetString(2)), PlainInt.From(128))?.Value)
                        .AppendValue(value.IsDBNull(3) ? (double?)null : value.GetDouble(3))
                        .AppendValue(ProjectionFactMapper.Bounded(value.IsDBNull(4) ? (PlainString?)null : PlainString.From(value.GetString(4)), PlainInt.From(256))?.Value)
                        .AppendValue(value.IsDBNull(5) ? (int?)null : value.GetInt32(5))
                        .AppendValue(ProjectionFactMapper.Bounded(value.IsDBNull(6) ? (PlainString?)null : PlainString.From(value.GetString(6)), PlainInt.From(64))?.Value)
                        .AppendValue(ProjectionFactMapper.ParseUtc(value.IsDBNull(7) ? (PlainString?)null : PlainString.From(value.GetString(7)))?.Value.UtcDateTime ?? DateTime.UnixEpoch);
                });
            }
        }

        await ExecuteNonQueryLocked("INSERT INTO projection_bidders SELECT * FROM incoming_bidders;", transaction: transaction).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task ProjectTelemetryAsync(SqliteConnection sqlite, CancellationToken cancellationToken)
    {
        if (!await TableExistsAsync(sqlite, "telemetry_events", cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        await ExecuteNonQueryLocked("""
            DROP TABLE IF EXISTS incoming_telemetry;
            CREATE TEMP TABLE incoming_telemetry AS SELECT * FROM projection_telemetry LIMIT 0;
            """).ConfigureAwait(false);

        using var command = sqlite.CreateCommand();
        command.CommandText = """
            SELECT id, source_id, event_type, occurred_at, severity, payload_json
            FROM telemetry_events
            ORDER BY id DESC
            LIMIT 5000;
            """;
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        using var transaction = (DuckDBTransaction)await _connection!.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await ExecuteNonQueryLocked("DELETE FROM projection_telemetry;", transaction: transaction).ConfigureAwait(false);
        using (var appender = _connection.CreateAppender("incoming_telemetry"))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var payload = await reader.IsDBNullAsync(5, cancellationToken).ConfigureAwait(false) ? null : reader.GetString(5);
                var (httpStatus, latencyMs, titleMissing, budgetMissing, skillsMissing, proposalsMissing) = ParseTelemetryPayload(payload);
                appender.AppendRow((reader, httpStatus, latencyMs, titleMissing, budgetMissing, skillsMissing, proposalsMissing), static (row, state) =>
                {
                    var (r, status, latency, tm, bm, sm, pm) = state;
                    row.AppendValue(r.GetInt64(0))
                        .AppendValue(r.GetString(1))
                        .AppendValue(ProjectionFactMapper.Bounded(PlainString.From(r.GetString(2)), PlainInt.From(64))?.Value)
                        .AppendValue(ProjectionFactMapper.ParseUtc(PlainString.From(r.GetString(3)))?.Value.UtcDateTime ?? DateTime.UnixEpoch)
                        .AppendValue(ProjectionFactMapper.Bounded(PlainString.From(r.GetString(4)), PlainInt.From(32))?.Value)
                        .AppendValue(status)
                        .AppendValue(latency)
                        .AppendValue(tm)
                        .AppendValue(bm)
                        .AppendValue(sm)
                        .AppendValue(pm);
                });
            }
        }

        await ExecuteNonQueryLocked("INSERT INTO projection_telemetry SELECT * FROM incoming_telemetry;", transaction: transaction).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task RecordStorageHistoryAsync(DateTime refreshedAtUtc)
    {
        var recordedAt = NormalizeToMicroseconds(refreshedAtUtc) ?? refreshedAtUtc;
        var sqliteMb = FileLengthMb(_options.LiveDatabasePath) + FileLengthMb(_options.LiveDatabasePath + "-wal");
        var duckdbMb = FileLengthMb(_options.AnalyticsDatabasePath) + FileLengthMb(_options.AnalyticsDatabasePath + ".wal");
        var archiveMb = DirectorySizeMb(_options.ArchiveDirectory);
        var attachmentsMb = DirectorySizeMb(_options.AttachmentsDirectory);

        await ExecuteNonQueryLocked("""
            INSERT INTO projection_storage_history (recorded_at, sqlite_mb, duckdb_mb, archive_mb, attachments_mb)
            VALUES ($recordedAt, $sqliteMb, $duckdbMb, $archiveMb, $attachmentsMb)
            ON CONFLICT(recorded_at) DO UPDATE SET
                sqlite_mb = excluded.sqlite_mb,
                duckdb_mb = excluded.duckdb_mb,
                archive_mb = excluded.archive_mb,
                attachments_mb = excluded.attachments_mb;
            """,
        [
            new(NonEmptyString.From(PlainString.From("$recordedAt")), recordedAt),
            new(NonEmptyString.From(PlainString.From("$sqliteMb")), sqliteMb),
            new(NonEmptyString.From(PlainString.From("$duckdbMb")), duckdbMb),
            new(NonEmptyString.From(PlainString.From("$archiveMb")), archiveMb),
            new(NonEmptyString.From(PlainString.From("$attachmentsMb")), attachmentsMb),
        ]).ConfigureAwait(false);
    }

    private static (int? HttpStatus, long? LatencyMs, bool TitleMissing, bool BudgetMissing, bool SkillsMissing, bool ProposalsMissing) ParseTelemetryPayload(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return (null, null, false, false, false, false);
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(payloadJson);
            var root = doc.RootElement;
            int? status = root.TryGetProperty("status", out var sProp) && sProp.TryGetInt32(out var s) ? s : null;
            long? latency = root.TryGetProperty("latency_ms", out var lProp) && lProp.TryGetInt64(out var l) ? l : null;
            bool ReadBool(string name) => root.TryGetProperty(name, out var prop) && prop.ValueKind == System.Text.Json.JsonValueKind.True;
            return (status, latency, ReadBool("title_missing"), ReadBool("budget_missing"), ReadBool("skills_missing"), ReadBool("proposals_missing"));
        }
        catch (System.Text.Json.JsonException)
        {
            return (null, null, false, false, false, false);
        }
    }

    private static double FileLengthMb(string path) =>
        File.Exists(path) ? Math.Round(new FileInfo(path).Length / (1024d * 1024d), 3) : 0d;

    private static double DirectorySizeMb(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return 0d;
        }

        long bytes = 0;
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            try
            {
                bytes += new FileInfo(file).Length;
            }
            catch (IOException) { }
        }

        return Math.Round(bytes / (1024d * 1024d), 3);
    }

    private async Task<DateTime?> WriteDuckDbWatermarksAsync(DateTime refreshedAtUtc)
    {
        var checkpoints = await _outbox.ReadCheckpointsAsync(CancellationToken.None).ConfigureAwait(false);
        using var transaction = (DuckDBTransaction)await _connection!.BeginTransactionAsync(CancellationToken.None).ConfigureAwait(false);
        await ExecuteNonQueryLocked("DELETE FROM projection_watermarks;", transaction: transaction).ConfigureAwait(false);
        DateTime? latest = null;
        foreach (var checkpoint in checkpoints)
        {
            var watermark = NormalizeToMicroseconds(checkpoint.SourceWatermarkUtc?.Primitive.Value.UtcDateTime);
            if (watermark is { } value && (latest is null || value > latest))
            {
                latest = watermark;
            }

            await ExecuteNonQueryLocked("""
                INSERT INTO projection_watermarks
                    (source_id, last_success_utc, source_watermark_utc, rows_seen, last_error_code, last_sequence)
                VALUES ($source, $now, $watermark, $sequence, NULL, $sequence);
                """,
            [
                new(NonEmptyString.From(PlainString.From("$source")), checkpoint.SourceId.ToString()),
                new(NonEmptyString.From(PlainString.From("$now")), refreshedAtUtc),
                new(NonEmptyString.From(PlainString.From("$watermark")), watermark),
                new(NonEmptyString.From(PlainString.From("$sequence")), checkpoint.SourceSequence.Value),
            ], transaction).ConfigureAwait(false);
        }

        await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        return latest;
    }

    private static DateTime? NormalizeToMicroseconds(DateTime? value) =>
        value is null ? null : new((value.Value.Ticks / TimeSpan.TicksPerMicrosecond) * TimeSpan.TicksPerMicrosecond, DateTimeKind.Utc);

    private async Task<bool> DuckDbTableExistsLocked(string tableName)
    {
        using var command = _connection!.CreateCommand();
        command.CommandText = "SELECT 1 FROM information_schema.tables WHERE table_name = $name;";
        command.Parameters.Add(new DuckDBParameter("name", tableName));
        return await command.ExecuteScalarAsync(CancellationToken.None).ConfigureAwait(false) is not null;
    }

    private static async Task<bool> TableExistsAsync(SqliteConnection sqlite, string tableName, CancellationToken cancellationToken)
    {
        using var command = sqlite.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = $name;";
        command.Parameters.AddWithValue("$name", tableName);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is not null;
    }

    private async Task<ProjectionStatus> GetStatusLocked(CancellationToken cancellationToken)
    {
        using var command = _connection!.CreateCommand();
        command.CommandText = """
            SELECT schema_version, last_success_utc, last_source_watermark_utc,
                   projected_rows, observation_rows, last_error_code
            FROM projection_meta WHERE id = 1;
            """;
        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            return new ProjectionStatus(
                PlainBool.False,
                NonNegativeInt.Zero,
                null,
                null,
                NonNegativeLong.Zero,
                NonNegativeLong.Zero,
                NonNegativeInt.From(PlainInt.From(Math.Max(0, _archivePartitions))),
                FailureCode.From(PlainString.From("projection_not_initialized")));
        }

        var isNull1 = await reader.IsDBNullAsync(1, cancellationToken).ConfigureAwait(false);
        var isNull2 = await reader.IsDBNullAsync(2, cancellationToken).ConfigureAwait(false);
        var isNull3 = await reader.IsDBNullAsync(3, cancellationToken).ConfigureAwait(false);
        var isNull4 = await reader.IsDBNullAsync(4, cancellationToken).ConfigureAwait(false);
        var rawErrorCode = await reader.IsDBNullAsync(5, cancellationToken).ConfigureAwait(false) ? _archiveErrorCode : reader.GetString(5);
        return new ProjectionStatus(
            PlainBool.From(!isNull1),
            NonNegativeInt.From(PlainInt.From(Math.Max(0, reader.GetInt32(0)))),
            isNull1 ? null : UtcTimestamp.From(UtcInstant.From(new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc), TimeSpan.Zero))),
            isNull2 ? null : UtcTimestamp.From(UtcInstant.From(new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(2), DateTimeKind.Utc), TimeSpan.Zero))),
            NonNegativeLong.From(PlainLong.From(isNull3 ? 0L : Math.Max(0L, reader.GetInt64(3)))),
            NonNegativeLong.From(PlainLong.From(isNull4 ? 0L : Math.Max(0L, reader.GetInt64(4)))),
            NonNegativeInt.From(PlainInt.From(Math.Max(0, _archivePartitions))),
            string.IsNullOrWhiteSpace(rawErrorCode) ? null : FailureCode.From(PlainString.From(rawErrorCode)));
    }

    private async Task RefreshRollupsLocked()
    {
        await ExecuteNonQueryLocked("""
            CREATE OR REPLACE TABLE analytics_daily_rollup AS
            SELECT source_id,
                   CAST(observed_at AS DATE) AS observed_date,
                   CAST(COUNT(*) AS BIGINT) AS observation_count,
                   CAST(COUNT(DISTINCT project_key) AS BIGINT) AS project_count,
                   CAST(MEDIAN(proposal_count) AS DOUBLE) AS median_proposals,
                   CAST(MEDIAN(budget_mid) FILTER (WHERE budget_shape IN ('exact', 'range')) AS DOUBLE) AS median_budget_mid
            FROM analytics_observations
            GROUP BY source_id, CAST(observed_at AS DATE);
            """).ConfigureAwait(false);
    }

    private async Task ExecuteNonQueryLocked(string sql, IReadOnlyList<AnalyticsParameter>? parameters = null, DuckDBTransaction? transaction = null)
    {
        using var command = _connection!.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        AddParameters(command, parameters ?? []);
        await command.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static void AddParameters(DuckDBCommand command, IReadOnlyList<AnalyticsParameter> parameters)
    {
        foreach (var parameter in parameters)
        {
            command.Parameters.Add(parameter.ToDuckDbParameter());
        }
    }

    private void CleanupTemporaryFiles()
    {
        var cutoff = _timeProvider.GetUtcNow().AddHours(-2).UtcDateTime;
        foreach (var directory in new[] { _tempDirectory, Path.Combine(_options.DataRoot, "tmp", "exports"), _options.ArchiveDirectory })
        {
            if (!Directory.Exists(directory))
            {
                continue;
            }

            var examined = 0;
            foreach (var file in Directory.EnumerateFiles(directory).Take(1_000).OrderByDescending(File.GetLastWriteTimeUtc))
            {
                if (++examined > 200)
                {
                    break;
                }

                if (!file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
                    || File.GetLastWriteTimeUtc(file) >= cutoff
                    || AnalyticsTemporaryFiles.IsActive(FP(file)).Value)
                {
                    continue;
                }

                try
                {
                    File.Delete(file);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private bool ValidateReadLease(AnalyticsReadLease? readLease)
    {
        if (readLease is null)
        {
            return false;
        }

        if (!ReferenceEquals(readLease.Owner, this) || !readLease.IsActive.Value || !ReferenceEquals(_activeReadLease, readLease))
        {
            throw new InvalidOperationException("The analytics read lease is not active for this projection.");
        }

        return true;
    }

    private void ReleaseReadLease(AnalyticsReadLease lease)
    {
        if (!ReferenceEquals(_activeReadLease, lease))
        {
            throw new InvalidOperationException("The analytics read lease has already been released.");
        }

        _activeReadLease = null;
        _gate.Release();
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, nameof(DuckDbAnalyticsProjection));
    }
}

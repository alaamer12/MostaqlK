using DuckDB.NET.Data;
using MostaqlK.Core;

namespace MostaqlK.Admin.Analytics;

public sealed record AnalyticsParameter(string Name, object? Value)
{
    public DuckDBParameter ToDuckDbParameter() => new(Name.TrimStart('$'), Value);
}

public sealed record AnalyticsRow(IReadOnlyDictionary<string, object?> Values)
{
    public object? this[string key] => Values.TryGetValue(key, out var value) ? value : null;

    public string Text(string key) => this[key] switch
    {
        null => string.Empty,
        DateTime dateTime => dateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        DateTimeOffset dateTimeOffset => dateTimeOffset.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture),
        var value => value.ToString() ?? string.Empty,
    };

    public string? NullableText(string key) => this[key]?.ToString();

    public long Long(string key)
    {
        var value = this[key];
        return value switch
        {
            null => 0,
            long number => number,
            int number => number,
            Int128 number => (long)number,
            _ => Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    public int Int(string key) => checked((int)Long(key));

    public decimal Decimal(string key)
    {
        var value = this[key];
        return value switch
        {
            null => 0,
            decimal number => number,
            double number => (decimal)number,
            float number => (decimal)number,
            Int128 number => (decimal)number,
            _ => Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture),
        };
    }

    public decimal? NullableDecimal(string key) => this[key] is null ? null : Decimal(key);

    public double? NullableDouble(string key) => this[key] is null ? null : Convert.ToDouble(this[key], System.Globalization.CultureInfo.InvariantCulture);

    public bool Bool(string key) => this[key] is true;

    public DateTime? NullableUtcDateTime(string key)
    {
        var value = this[key];
        return value switch
        {
            null => null,
            DateTime dateTime => DateTime.SpecifyKind(dateTime, DateTimeKind.Utc),
            DateTimeOffset dateTimeOffset => dateTimeOffset.UtcDateTime,
            _ => DateTime.TryParse(value.ToString(), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                out var parsed) ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc) : null,
        };
    }
}

public sealed record ProjectionStatus(
    bool IsReady,
    int SchemaVersion,
    DateTimeOffset? LastSuccessUtc,
    DateTimeOffset? SourceWatermarkUtc,
    long ProjectedProjects,
    long ProjectedObservations,
    int ArchivePartitions,
    string? LastErrorCode)
{
    public TimeSpan Lag(DateTimeOffset nowUtc) =>
        LastSuccessUtc is { } lastSuccess ? nowUtc - lastSuccess : TimeSpan.MaxValue;
}

public sealed class AnalyticsReadLease : IDisposable
{
    private readonly Action _release;
    private int _disposed;

    internal AnalyticsReadLease(DuckDbAnalyticsProjection owner, Action release)
    {
        Owner = owner;
        _release = release;
    }

    internal DuckDbAnalyticsProjection Owner { get; }

    internal bool IsActive => Volatile.Read(ref _disposed) == 0;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _release();
        }
    }
}

public interface IAnalyticsProjection
{
    public Task<Result<AnalyticsReadLease>> AcquireReadLeaseAsync(CancellationToken cancellationToken = default);

    public Task<Result<ProjectionStatus>> EnsureFreshAsync(
        TimeSpan maximumAge,
        CancellationToken cancellationToken = default,
        AnalyticsReadLease? readLease = null);

    public Task<Result<ProjectionStatus>> RefreshAsync(CancellationToken cancellationToken = default, bool rebuild = false);

    public Task<Result<ProjectionStatus>> GetStatusAsync(CancellationToken cancellationToken = default);

    public Task<Result<IReadOnlyList<AnalyticsRow>>> QueryRowsAsync(
        string sql,
        IReadOnlyList<AnalyticsParameter> parameters,
        int maximumRows,
        CancellationToken cancellationToken = default,
        AnalyticsReadLease? readLease = null);

    public Task<Result<long>> StreamRowsAsync(
        string sql,
        IReadOnlyList<AnalyticsParameter> parameters,
        Func<DuckDBDataReader, CancellationToken, Task> consume,
        CancellationToken cancellationToken = default,
        AnalyticsReadLease? readLease = null);

    public Task<Result<bool>> CopyParquetAsync(
        string selectSql,
        IReadOnlyList<AnalyticsParameter> parameters,
        string destinationPath,
        CancellationToken cancellationToken = default,
        AnalyticsReadLease? readLease = null);

    public Task<Result<bool>> RebuildAsync(CancellationToken cancellationToken = default);

    public Task<Result<bool>> ArchiveAsync(CancellationToken cancellationToken = default);

    public Task<Result<bool>> MaintainAsync(CancellationToken cancellationToken = default);

    public Task<Result<bool>> RefreshRollupsAsync(CancellationToken cancellationToken = default);

    public Task<Result<bool>> CheckHealthAsync(CancellationToken cancellationToken = default);
}

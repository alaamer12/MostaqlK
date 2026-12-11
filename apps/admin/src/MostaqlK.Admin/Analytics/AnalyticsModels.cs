using DuckDB.NET.Data;
using MostaqlK.Core;
using MostaqlK.Core.Primitives;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Analytics;

public sealed record AnalyticsParameter(NonEmptyString Name, object? Value)
{
    public DuckDBParameter ToDuckDbParameter() => new(Name.Value.TrimStart('$'), Value);
}

public sealed record AnalyticsRow(IReadOnlyDictionary<NonEmptyString, object?> Values)
{
    public object? this[NonEmptyString key] => Values.TryGetValue(key, out var value) ? value : null;

    public PlainString Text(NonEmptyString key) => this[key] switch
    {
        null => PlainString.Empty,
        DateTime dateTime => PlainString.From(dateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)),
        DateTimeOffset dateTimeOffset => PlainString.From(CanonicalTimestamp.FormatUtc(UtcInstant.From(dateTimeOffset))),
        var value => PlainString.From(value.ToString()),
    };

    public PlainString? NullableText(NonEmptyString key) => this[key] is { } value ? PlainString.From(value.ToString()) : null;

    public PlainLong Long(NonEmptyString key)
    {
        var value = this[key];
        return PlainLong.From(value switch
        {
            null => 0L,
            long number => number,
            int number => number,
            Int128 number => (long)number,
            _ => Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture),
        });
    }

    public PlainInt Int(NonEmptyString key) => PlainInt.From(checked((int)Long(key).Value));

    public PlainDecimal Decimal(NonEmptyString key)
    {
        var value = this[key];
        return PlainDecimal.From(value switch
        {
            null => 0m,
            decimal number => number,
            double number => (decimal)number,
            float number => (decimal)number,
            Int128 number => (decimal)number,
            _ => Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture),
        });
    }

    public PlainDecimal? NullableDecimal(NonEmptyString key) => this[key] is null ? null : Decimal(key);

    public PlainDouble? NullableDouble(NonEmptyString key) => this[key] is null ? null : PlainDouble.From(Convert.ToDouble(this[key], System.Globalization.CultureInfo.InvariantCulture));

    public PlainBool Bool(NonEmptyString key) => PlainBool.From(this[key] is true);

    public UtcTimestamp? NullableUtcDateTime(NonEmptyString key)
    {
        var value = this[key];
        return value switch
        {
            null => null,
            DateTime dateTime => UtcTimestamp.From(UtcInstant.From(new DateTimeOffset(DateTime.SpecifyKind(dateTime, DateTimeKind.Utc)))),
            DateTimeOffset dateTimeOffset => UtcTimestamp.From(UtcInstant.From(dateTimeOffset)),
            _ => CanonicalTimestamp.TryParseUtc(value.ToString(), out DateTimeOffset parsed)
                ? UtcTimestamp.From(UtcInstant.From(parsed))
                : null,
        };
    }
}

public sealed record ProjectionStatus(
    PlainBool IsReady,
    NonNegativeInt SchemaVersion,
    UtcTimestamp? LastSuccessUtc,
    UtcTimestamp? SourceWatermarkUtc,
    NonNegativeLong ProjectedProjects,
    NonNegativeLong ProjectedObservations,
    NonNegativeInt ArchivePartitions,
    FailureCode? LastErrorCode)
{
    public TimeSpan Lag(UtcTimestamp nowUtc) =>
        LastSuccessUtc is { } lastSuccess ? nowUtc.Primitive.Value - lastSuccess.Primitive.Value : TimeSpan.MaxValue;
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

    internal PlainBool IsActive => PlainBool.From(Volatile.Read(ref _disposed) == 0);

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

    public Task<Result<ProjectionStatus>> RefreshAsync(CancellationToken cancellationToken = default, PlainBool rebuild = default);

    public Task<Result<ProjectionStatus>> GetStatusAsync(CancellationToken cancellationToken = default);

    public Task<Result<IReadOnlyList<AnalyticsRow>>> QueryRowsAsync(
        NonEmptyString sql,
        IReadOnlyList<AnalyticsParameter> parameters,
        PositiveInt maximumRows,
        CancellationToken cancellationToken = default,
        AnalyticsReadLease? readLease = null);

    public Task<Result<NonNegativeLong>> StreamRowsAsync(
        NonEmptyString sql,
        IReadOnlyList<AnalyticsParameter> parameters,
        Func<DuckDBDataReader, CancellationToken, Task> consume,
        CancellationToken cancellationToken = default,
        AnalyticsReadLease? readLease = null);

    public Task<Result<PlainBool>> CopyParquetAsync(
        NonEmptyString selectSql,
        IReadOnlyList<AnalyticsParameter> parameters,
        FilePathBrand destinationPath,
        CancellationToken cancellationToken = default,
        AnalyticsReadLease? readLease = null);

    public Task<Result<PlainBool>> RebuildAsync(CancellationToken cancellationToken = default);

    public Task<Result<PlainBool>> ArchiveAsync(CancellationToken cancellationToken = default);

    public Task<Result<PlainBool>> MaintainAsync(CancellationToken cancellationToken = default);

    public Task<Result<PlainBool>> RefreshRollupsAsync(CancellationToken cancellationToken = default);

    public Task<Result<PlainBool>> CheckHealthAsync(CancellationToken cancellationToken = default);
}

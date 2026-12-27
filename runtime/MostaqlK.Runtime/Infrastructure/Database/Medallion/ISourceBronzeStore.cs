using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Models;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Infrastructure.Database.Medallion;

/// <summary>
/// Source-owned Bronze persistence contract (ADR-0023). Each source module
/// implements this inside <c>sources/MostaqlK.Sources.&lt;Site&gt;/Persistence/</c>
/// against its own native 3NF tables; Core never names those tables.
/// Writes participate in the caller's <see cref="DbWriteContext"/> transaction
/// so Bronze upsert, Silver projection, drift overflow, and FTS/outbox commit
/// atomically.
/// </summary>
public interface ISourceBronzeStore
{
    /// <summary>The source this store persists.</summary>
    public SourceId Source { get; }

    /// <summary>Upserts the discovery-time summary row into Bronze.</summary>
    public Task<Result<PlainBool>> UpsertSummaryAsync(
        ProjectSummary summary,
        DbWriteContext context,
        CancellationToken cancellationToken = default);

    /// <summary>Upserts the enriched detail row into Bronze.</summary>
    public Task<Result<PlainBool>> UpsertDetailsAsync(
        ProjectDetails details,
        DbWriteContext context,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Streams every Bronze project snapshot for offline re-projection.
    /// <paramref name="connection"/> is caller-owned; implementations must not
    /// dispose it or open transactions.
    /// </summary>
    public IAsyncEnumerable<BronzeProjectSnapshot> StreamAllAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken = default);
}

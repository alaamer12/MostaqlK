using Microsoft.Data.Sqlite;

namespace MostaqlK.Infrastructure.Database;

/// <summary>
/// Ambient database connection and optional active transaction passed into repository write
/// operations so multi-step persistence runs inside a single caller-managed transaction without
/// disposing the caller's connection or committing its transaction.
/// </summary>
public readonly record struct DbWriteContext(SqliteConnection Connection, SqliteTransaction? Transaction = null);

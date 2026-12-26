using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace MostaqlK.E2E;

internal static class DuckDbParquetReader
{
    private static readonly Lock Sync = new();
    private static bool _resolverInstalled;

    // boundary: DuckDB/Parquet file-path boundary
    internal static long CountRows(string parquetPath)
    {
        var assemblyDirectory = FindAdminAssemblyDirectory();
        AssemblyLoadContext.Default.Resolving += ResolveFromAdminOutput;
        try
        {
            var bindings = Load(Path.Combine(assemblyDirectory, "DuckDB.NET.Bindings.dll"));
            lock (Sync)
            {
                if (!_resolverInstalled)
                {
                    var runtime = OperatingSystem.IsWindows() ? "win-x64" : "linux-x64";
                    var nativeName = OperatingSystem.IsWindows() ? "duckdb.dll" : "libduckdb.so";
                    var nativePath = Path.Combine(assemblyDirectory, "runtimes", runtime, "native", nativeName);
                    if (!File.Exists(nativePath))
                    {
                        throw new FileNotFoundException("DuckDB native library is required for Parquet E2E readback.", nativePath);
                    }

                    NativeLibrary.SetDllImportResolver(bindings, (libraryName, _, _) =>
                        libraryName.Contains("duckdb", StringComparison.OrdinalIgnoreCase)
                            ? NativeLibrary.Load(nativePath)
                            : IntPtr.Zero);
                    _resolverInstalled = true;
                }
            }

            var data = Load(Path.Combine(assemblyDirectory, "DuckDB.NET.Data.dll"));
            var connectionType = data.GetType("DuckDB.NET.Data.DuckDBConnection", throwOnError: true)!;
            var commandType = data.GetType("DuckDB.NET.Data.DuckDBCommand", throwOnError: true)!;
            var escapedPath = parquetPath.Replace("'", "''", StringComparison.Ordinal);
            using var connection = (IDisposable)Activator.CreateInstance(connectionType, "Data Source=:memory:")!;
            connectionType.GetMethod("Open")!.Invoke(connection, null);
            using var command = (IDisposable)connectionType.GetMethod("CreateCommand")!.Invoke(connection, null)!;
            commandType.GetProperty("CommandText")!.SetValue(command,
                $"SELECT CAST(COUNT(*) AS BIGINT) AS count FROM read_parquet('{escapedPath}');");
            var scalar = commandType.GetMethod("ExecuteScalar")!.Invoke(command, null);
            return scalar switch
            {
                null => throw new InvalidDataException("Parquet readback returned no row count."),
                Int128 integer => checked((long)integer),
                var value => Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture),
            };
        }
        finally
        {
            AssemblyLoadContext.Default.Resolving -= ResolveFromAdminOutput;
        }

        Assembly? ResolveFromAdminOutput(AssemblyLoadContext context, AssemblyName name)
        {
            var fileName = name.Name + ".dll";
            var candidate = Path.Combine(assemblyDirectory, fileName);
            return File.Exists(candidate) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(candidate) : null;
        }
    }

    private static Assembly Load(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException("Admin test runtime assembly is required for Parquet E2E readback.", path);
        }

        return AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
    }

    private static string FindAdminAssemblyDirectory()
    {
        var configured = Environment.GetEnvironmentVariable("ADMIN_E2E_ASSEMBLY_DIR");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(Path.Combine(configured, "DuckDB.NET.Data.dll")))
        {
            return configured;
        }

        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            foreach (var configuration in new[] { "Release", "Debug" })
            {
                var candidate = Path.Combine(current.FullName, "src", "MostaqlK.Admin", "bin", configuration, "net11.0");
                if (File.Exists(Path.Combine(candidate, "DuckDB.NET.Data.dll")))
                {
                    return candidate;
                }
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException(
            "Could not locate Admin build output containing DuckDB.NET.Data.dll. Set ADMIN_E2E_ASSEMBLY_DIR when using a custom publish directory.");
    }
}

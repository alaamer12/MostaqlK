using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Configuration;

/// <summary>
/// Loads local <c>.env</c> settings for non-container development and resolves <see cref="AdminOptions.DataRoot"/>
/// across <c>Admin__DataRoot</c>, <c>ADMIN_DATA_ROOT</c>, and Railway's <c>RAILWAY_VOLUME_MOUNT_PATH</c>.
/// </summary>
public static class DotEnvLoader
{
    public static void LoadIfPresent(PlainString startDirectory)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var adminRoot = FindAdminRoot(startDirectory);
        var envFile = Path.Combine(adminRoot.Primitive.Value, ".env");
        if (!File.Exists(envFile))
        {
            return;
        }

        // DotNetEnv NoClobber: process environment always wins; file values only
        // fill variables that are unset (an empty-string variable counts as set).
        // Unlike the previous hand-rolled parser this also supports `export`
        // prefixes, escaped chars and ${VAR} interpolation, and it is strict —
        // a malformed line fails fast with the file path instead of being skipped.
        try
        {
            DotNetEnv.Env.NoClobber().Load(envFile);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Failed to parse .env file '{envFile}'. Every non-empty line must be a KEY=VALUE assignment, a comment, or blank.",
                ex);
        }
    }

    public static FilePathBrand ResolveDataRoot(IConfiguration configuration, IHostEnvironment environment)
    {
        var configured = FirstNonEmpty(
            configuration[$"{AdminOptions.SectionName}:DataRoot"],
            configuration["ADMIN_DATA_ROOT"],
            configuration["RAILWAY_VOLUME_MOUNT_PATH"]);

        var adminRoot = FindAdminRoot(PlainString.From(environment.ContentRootPath));

        if (!string.IsNullOrWhiteSpace(configured))
        {
            return FilePathBrand.From(PlainString.From(
                Path.IsPathFullyQualified(configured)
                    ? Path.GetFullPath(configured)
                    : Path.GetFullPath(Path.Combine(adminRoot.Primitive.Value, configured))));
        }

        var inContainer = string.Equals(
            Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"),
            "true",
            StringComparison.OrdinalIgnoreCase);

        return FilePathBrand.From(PlainString.From(
            inContainer || !environment.IsDevelopment()
                ? "/data"
                : Path.GetFullPath(Path.Combine(adminRoot.Primitive.Value, ".data"))));
    }

    public static FilePathBrand FindAdminRoot(PlainString startDirectory)
    {
        var dir = new DirectoryInfo(Path.GetFullPath(startDirectory.Value));
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MostaqlK.Web.slnx")))
            {
                return FilePathBrand.From(PlainString.From(dir.FullName));
            }

            if (Directory.Exists(Path.Combine(dir.FullName, "src", "MostaqlK.Admin")))
            {
                return FilePathBrand.From(PlainString.From(dir.FullName));
            }

            dir = dir.Parent;
        }

        return FilePathBrand.From(PlainString.From(Path.GetFullPath(startDirectory.Value)));
    }

    private static string? FirstNonEmpty(params string?[] candidates)
    {
        var match = candidates.FirstOrDefault(candidate => !string.IsNullOrWhiteSpace(candidate));
        if (match is not null)
        {
            return match.Trim();
        }

        return null;
    }
}

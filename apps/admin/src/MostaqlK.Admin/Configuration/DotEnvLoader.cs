namespace MostaqlK.Admin.Configuration;

/// <summary>
/// Loads local <c>.env</c> settings for non-container development and resolves <see cref="AdminOptions.DataRoot"/>
/// across <c>Admin__DataRoot</c>, <c>ADMIN_DATA_ROOT</c>, and Railway's <c>RAILWAY_VOLUME_MOUNT_PATH</c>.
/// </summary>
public static class DotEnvLoader
{
    public static void LoadIfPresent(string startDirectory)
    {
        if (string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var adminRoot = FindAdminRoot(startDirectory);
        var envFile = Path.Combine(adminRoot, ".env");
        if (!File.Exists(envFile))
        {
            return;
        }

        foreach (var rawLine in File.ReadAllLines(envFile))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var separator = line.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var key = line[..separator].Trim();
            var value = line[(separator + 1)..].Trim();
            if (value.Length >= 2 && ((value.StartsWith('"') && value.EndsWith('"')) || (value.StartsWith('\'') && value.EndsWith('\''))))
            {
                value = value[1..^1];
            }

            if (key.Length > 0 && string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
            {
                Environment.SetEnvironmentVariable(key, value);
            }
        }
    }

    public static string ResolveDataRoot(IConfiguration configuration, IHostEnvironment environment)
    {
        var configured = FirstNonEmpty(
            configuration[$"{AdminOptions.SectionName}:DataRoot"],
            configuration["ADMIN_DATA_ROOT"],
            configuration["RAILWAY_VOLUME_MOUNT_PATH"]);

        var adminRoot = FindAdminRoot(environment.ContentRootPath);

        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.IsPathFullyQualified(configured)
                ? Path.GetFullPath(configured)
                : Path.GetFullPath(Path.Combine(adminRoot, configured));
        }

        var inContainer = string.Equals(
            Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"),
            "true",
            StringComparison.OrdinalIgnoreCase);

        return inContainer || !environment.IsDevelopment()
            ? "/data"
            : Path.GetFullPath(Path.Combine(adminRoot, ".data"));
    }

    public static string FindAdminRoot(string startDirectory)
    {
        var dir = new DirectoryInfo(Path.GetFullPath(startDirectory));
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MostaqlK.Web.slnx")))
            {
                return dir.FullName;
            }

            if (Directory.Exists(Path.Combine(dir.FullName, "src", "MostaqlK.Admin")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return Path.GetFullPath(startDirectory);
    }

    private static string? FirstNonEmpty(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate))
            {
                return candidate.Trim();
            }
        }

        return null;
    }
}


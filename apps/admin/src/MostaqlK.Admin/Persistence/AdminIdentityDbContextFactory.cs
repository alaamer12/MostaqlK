using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MostaqlK.Admin.Persistence;

public sealed class AdminIdentityDbContextFactory : IDesignTimeDbContextFactory<AdminIdentityDbContext>
{
    public AdminIdentityDbContext CreateDbContext(string[] args)
    {
        Configuration.DotEnvLoader.LoadIfPresent(Directory.GetCurrentDirectory());
        var dataRoot = Environment.GetEnvironmentVariable("Admin__DataRoot")
            ?? Environment.GetEnvironmentVariable("ADMIN_DATA_ROOT")
            ?? Environment.GetEnvironmentVariable("RAILWAY_VOLUME_MOUNT_PATH")
            ?? Path.Combine(Path.GetTempPath(), "MostaqlK.Admin.Design");
        if (!Path.IsPathFullyQualified(dataRoot))
        {
            dataRoot = Path.GetFullPath(Path.Combine(Configuration.DotEnvLoader.FindAdminRoot(Directory.GetCurrentDirectory()), dataRoot));
        }
        var options = new DbContextOptionsBuilder<AdminIdentityDbContext>()
            .UseSqlite($"Data Source={Path.Combine(dataRoot, "identity.db")}")
            .Options;
        return new AdminIdentityDbContext(options);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Persistence;

public sealed class AdminIdentityDbContextFactory : IDesignTimeDbContextFactory<AdminIdentityDbContext>
{
    // boundary: IDesignTimeDbContextFactory.CreateDbContext signature is fixed by EF tooling.
    public AdminIdentityDbContext CreateDbContext(string[] args)
    {
        Configuration.DotEnvLoader.LoadIfPresent(PlainString.From(Directory.GetCurrentDirectory()));
        var dataRoot = Environment.GetEnvironmentVariable("Admin__DataRoot")
            ?? Environment.GetEnvironmentVariable("ADMIN_DATA_ROOT")
            ?? Environment.GetEnvironmentVariable("RAILWAY_VOLUME_MOUNT_PATH")
            ?? Path.Combine(Path.GetTempPath(), "MostaqlK.Admin.Design");
        if (!Path.IsPathFullyQualified(dataRoot))
        {
            dataRoot = Path.GetFullPath(Path.Combine(Configuration.DotEnvLoader.FindAdminRoot(PlainString.From(Directory.GetCurrentDirectory())).Primitive.Value, dataRoot));
        }
        var options = new DbContextOptionsBuilder<AdminIdentityDbContext>()
            .UseSqlite($"Data Source={Path.Combine(dataRoot, "identity.db")}")
            .Options;
        return new AdminIdentityDbContext(options);
    }
}

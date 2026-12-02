using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MostaqlK.Admin.Persistence;

public sealed class AdminIdentityDbContextFactory : IDesignTimeDbContextFactory<AdminIdentityDbContext>
{
    public AdminIdentityDbContext CreateDbContext(string[] args)
    {
        var dataRoot = Environment.GetEnvironmentVariable("Admin__DataRoot")
            ?? Path.Combine(Path.GetTempPath(), "MostaqlK.Admin.Design");
        var options = new DbContextOptionsBuilder<AdminIdentityDbContext>()
            .UseSqlite($"Data Source={Path.Combine(dataRoot, "identity.db")}")
            .Options;
        return new AdminIdentityDbContext(options);
    }
}

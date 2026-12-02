using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using MostaqlK.Admin.Analytics;
using Xunit;

namespace MostaqlK.Admin.Tests;

public sealed class AdminHostSmokeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "mostaqlk-admin-host-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Production_host_resolves_analytics_dependencies_and_reports_live()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(Path.Combine(_root, "settings.json"),
            """{"global:settings_is_polling_active":false,"global:settings_disabled_platforms":"mostaql,nafezly"}""");
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("Admin:DataRoot", _root);
            builder.UseSetting("ADMIN_EMAIL", string.Empty);
            builder.UseSetting("ADMIN_PASSWORD", string.Empty);
        });
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(factory.Services.GetService<AnalyticsResourceProbe>());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using MostaqlK.Admin.Components;
using Xunit;

namespace MostaqlK.Admin.Tests;

/// <summary>
/// The Admin has no endpoint-level fallback policy: Blazor Web App maps one Razor component endpoint,
/// so a page-level attribute is the only thing between an anonymous request and dashboard data. That
/// makes "every new page declares the administrator policy" a property of the assembly, and this test
/// is where it is enforced.
/// </summary>
public sealed class PageRouteAuthorizationTests
{
    private static readonly string[] AnonymousRoutes = ["/", "/admin/account/login"];

    [Fact]
    public void Every_component_route_is_administrator_only_except_the_sign_in_set()
    {
        var routes = typeof(AdminShell).Assembly.GetTypes()
            .Select(type => new
            {
                Type = type,
                Template = type.GetCustomAttribute<RouteAttribute>()?.Template,
                Authorize = type.GetCustomAttribute<AuthorizeAttribute>(),
                AllowAnonymous = type.GetCustomAttribute<AllowAnonymousAttribute>(),
            })
            .Where(entry => entry.Template is not null)
            .ToList();

        Assert.True(routes.Count >= 12, $"Expected the 11 dashboard pages plus sign-in; found {routes.Count} routed components.");

        foreach (var route in routes)
        {
            var template = "/" + route.Template!.TrimStart('/');
            if (Array.IndexOf(AnonymousRoutes, template) >= 0)
            {
                Assert.NotNull(route.AllowAnonymous);
                continue;
            }

            Assert.NotNull(route.Authorize);
            Assert.Equal("Administrator", route.Authorize!.Policy);
        }
    }

    [Fact]
    public void Sign_in_page_is_the_only_reachable_anonymous_data_surface()
    {
        var login = typeof(AdminShell).Assembly.GetTypes()
            .Single(type => type.GetCustomAttribute<RouteAttribute>()?.Template?.Contains("account/login", StringComparison.Ordinal) == true);

        Assert.NotNull(login.GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.Contains("/admin/account/login",
            "/" + login.GetCustomAttribute<RouteAttribute>()!.Template!.TrimStart('/'),
            StringComparison.Ordinal);
    }
}

using Hangfire.Dashboard;
using MostaqlK.Admin.Security;

namespace MostaqlK.Admin.Security;

public sealed class AdministratorDashboardAuthorizationFilter : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        var user = context.GetHttpContext()?.User;
        return user?.Identity?.IsAuthenticated == true && user.IsInRole(AdministratorBootstrap.AdministratorRole);
    }
}

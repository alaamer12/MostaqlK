using Microsoft.AspNetCore.Routing;

namespace MostaqlK.Admin.Api.Platform;

/// <summary>
/// OCP endpoint registration for a Platform API v1 resource area (mirrors
/// <c>IAdminPageModule</c>). Each module maps its routes onto the shared
/// <see cref="V1ApiRoutes.Prefix"/> group — auth, scope, rate limit, problem mapping, and
/// feature-flag gating are applied once by <see cref="PlatformApiEndpoints"/>.
/// Adding a resource area = one DI registration, zero edits to route blocks.
/// </summary>
public interface IPlatformApiModule
{
    /// <summary>Maps this module's endpoints onto the authenticated v1 group.</summary>
    public void MapEndpoints(RouteGroupBuilder group);
}

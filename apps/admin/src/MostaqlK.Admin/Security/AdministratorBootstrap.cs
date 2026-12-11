using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Persistence;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Security;

public static class AdministratorBootstrap
{
    public const string AdministratorRole = "Administrator";

    public static async Task<PlainBool> InitializeAsync(IServiceProvider services, AdminOptions options, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.AdminEmail) || string.IsNullOrWhiteSpace(options.AdminPassword))
        {
            return PlainBool.False;
        }

        if (options.AdminPassword.Length < 12)
        {
            throw new InvalidOperationException("ADMIN_PASSWORD must contain at least 12 characters.");
        }

        using var scope = services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AdminIdentityDbContext>();
        await context.Database.MigrateAsync(cancellationToken);
        var users = await context.Users.ToListAsync(cancellationToken);
        if (users.Count > 1)
        {
            throw new InvalidOperationException("The Admin supports exactly one administrator account.");
        }

        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<IdentityUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roleManager.RoleExistsAsync(AdministratorRole))
        {
            await roleManager.CreateAsync(new IdentityRole(AdministratorRole));
        }

        if (users.Count == 1)
        {
            if (!string.Equals(users[0].Email, options.AdminEmail, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The existing administrator does not match the configured bootstrap email.");
            }

            if (!await userManager.IsInRoleAsync(users[0], AdministratorRole))
            {
                await userManager.AddToRoleAsync(users[0], AdministratorRole);
            }
            return PlainBool.True;
        }

        var user = new IdentityUser
        {
            UserName = options.AdminEmail,
            Email = options.AdminEmail,
            EmailConfirmed = true,
        };
        var created = await userManager.CreateAsync(user, options.AdminPassword);
        if (!created.Succeeded)
        {
            throw new InvalidOperationException("Administrator creation failed: " + string.Join("; ", created.Errors.Select(error => error.Description)));
        }

        var assigned = await userManager.AddToRoleAsync(user, AdministratorRole);
        if (!assigned.Succeeded)
        {
            throw new InvalidOperationException("Administrator role assignment failed: " + string.Join("; ", assigned.Errors.Select(error => error.Description)));
        }

        return PlainBool.True;
    }
}

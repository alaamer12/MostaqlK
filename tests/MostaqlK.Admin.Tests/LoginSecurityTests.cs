using System.Net;
using System.Security.Claims;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using MostaqlK.Admin.Pages.Account;
using MostaqlK.Admin.Security;
using MudBlazor;
using MudBlazor.Services;

namespace MostaqlK.Admin.Tests;

public sealed class LoginSecurityTests
{
    [Fact]
    public void Throttle_allows_only_the_configured_attempts_until_the_fixed_window_expires()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero));
        var throttle = new LoginThrottle(clock, permitLimit: 2, window: TimeSpan.FromMinutes(1), capacity: 10);

        Assert.True(throttle.TryAcquire("203.0.113.10", "admin@example.com", out _));
        clock.Advance(TimeSpan.FromSeconds(50));
        Assert.True(throttle.TryAcquire("203.0.113.10", "admin@example.com", out _));

        Assert.False(throttle.TryAcquire("203.0.113.10", "admin@example.com", out var retryAfter));
        Assert.Equal(TimeSpan.FromSeconds(10), retryAfter);

        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.True(throttle.TryAcquire("203.0.113.10", "admin@example.com", out retryAfter));
        Assert.Equal(TimeSpan.Zero, retryAfter);
    }

    [Fact]
    public void Throttle_normalizes_accounts_and_scopes_counters_by_remote_ip()
    {
        var throttle = new LoginThrottle(TimeProvider.System, permitLimit: 2, window: TimeSpan.FromMinutes(5), capacity: 10);

        Assert.True(throttle.TryAcquire("203.0.113.10", " Admin@Example.com ", out _));
        Assert.True(throttle.TryAcquire("203.0.113.10", "admin@example.com", out _));
        Assert.False(throttle.TryAcquire("203.0.113.10", "ADMIN@EXAMPLE.COM", out _));
        Assert.True(throttle.TryAcquire("203.0.113.11", "admin@example.com", out _));
    }

    [Fact]
    public void Throttle_is_thread_safe_under_concurrent_attempts()
    {
        var throttle = new LoginThrottle(TimeProvider.System, permitLimit: 5, window: TimeSpan.FromMinutes(5), capacity: 10);
        var allowed = 0;

        Parallel.For(0, 50, index =>
        {
            if (throttle.TryAcquire("203.0.113.10", "admin@example.com", out _))
            {
                Interlocked.Increment(ref allowed);
            }
        });

        Assert.Equal(5, allowed);
    }

    [Fact]
    public void Throttle_fails_closed_for_new_keys_at_capacity_and_recovers_after_expiry()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero));
        var throttle = new LoginThrottle(clock, permitLimit: 5, window: TimeSpan.FromMinutes(1), capacity: 1);

        Assert.True(throttle.TryAcquire("203.0.113.10", "first@example.com", out _));
        Assert.False(throttle.TryAcquire("203.0.113.11", "second@example.com", out var retryAfter));
        Assert.Equal(TimeSpan.FromMinutes(1), retryAfter);

        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(throttle.TryAcquire("203.0.113.11", "second@example.com", out _));
    }

    [Fact]
    public void Throttle_reset_allows_a_fresh_window_after_success()
    {
        var throttle = new LoginThrottle(TimeProvider.System, permitLimit: 1, window: TimeSpan.FromMinutes(5), capacity: 10);

        Assert.True(throttle.TryAcquire("203.0.113.10", "admin@example.com", out _));
        Assert.False(throttle.TryAcquire("203.0.113.10", "admin@example.com", out _));

        throttle.Reset("203.0.113.10", " Admin@Example.com ");

        Assert.True(throttle.TryAcquire("203.0.113.10", "admin@example.com", out _));
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/admin/overview")]
    [InlineData("/admin/settings?tab=storage#cookies")]
    public void Local_return_url_accepts_single_slash_paths_on_the_base_origin(string returnUrl)
    {
        Assert.True(Login.IsLocalReturnUrl(returnUrl, new Uri("https://admin.example/base/")));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("admin/overview")]
    [InlineData("https://evil.example/admin")]
    [InlineData("//evil.example")]
    [InlineData("///evil.example")]
    [InlineData("/\\attacker.example")]
    [InlineData("/admin\\evil.example")]
    [InlineData("/admin\r\nLocation: https://evil.example")]
    [InlineData("/admin\u0000")]
    public void Local_return_url_rejects_external_and_normalization_bypasses(string? returnUrl)
    {
        Assert.False(Login.IsLocalReturnUrl(returnUrl, new Uri("https://admin.example/")));
    }

    [Fact]
    public async Task Login_passes_lockout_on_failure_to_identity()
    {
        var signInManager = new RecordingSignInManager();
        var httpContext = new DefaultHttpContext();
        await using var context = CreateContext(signInManager, httpContext);
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(navigation.GetUriWithQueryParameter("ReturnUrl", "/admin/overview"));
        var cut = context.Render<Login>();

        cut.Find("form").Submit();

        await cut.WaitForAssertionAsync(() => Assert.Equal(1, signInManager.PasswordSignInCalls));
        Assert.True(signInManager.LockoutOnFailure);
    }

    [Fact]
    public async Task Login_returns_429_before_password_verification_when_throttled()
    {
        var signInManager = new RecordingSignInManager();
        var httpContext = new DefaultHttpContext();
        var remoteIp = IPAddress.Parse("203.0.113.10");
        httpContext.Connection.RemoteIpAddress = remoteIp;
        var throttle = new LoginThrottle(TimeProvider.System, permitLimit: 1, window: TimeSpan.FromSeconds(30), capacity: 10);
        Assert.True(throttle.TryAcquire(remoteIp.ToString(), "admin@example.com", out _));
        await using var context = CreateContext(signInManager, httpContext, throttle);
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(navigation.GetUriWithQueryParameter("ReturnUrl", "/admin/overview"));
        var cut = context.Render<Login>();
        cut.Find("#admin-email").Input("admin@example.com");

        cut.Find("form").Submit();

        await cut.WaitForAssertionAsync(() => Assert.Equal(StatusCodes.Status429TooManyRequests, httpContext.Response.StatusCode));
        Assert.Equal(0, signInManager.PasswordSignInCalls);
        Assert.True(httpContext.Response.Headers.ContainsKey("Retry-After"));
        Assert.Contains("Too many sign-in attempts", cut.Markup);
    }

    private static BunitContext CreateContext(
        RecordingSignInManager signInManager,
        DefaultHttpContext httpContext,
        LoginThrottle? throttle = null)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.Services.AddLogging();
        context.Services.AddMudServices();
        context.Services.AddSingleton<SignInManager<IdentityUser>>(signInManager);
        context.Services.AddSingleton<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = httpContext });
        context.Services.AddSingleton(throttle ?? new LoginThrottle(TimeProvider.System));
        context.Render<MudThemeProvider>();
        return context;
    }

    private sealed class MutableTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;

        public void Advance(TimeSpan amount) => UtcNow += amount;

        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    private sealed class RecordingSignInManager : SignInManager<IdentityUser>
    {
        public RecordingSignInManager()
            : base(
                new UserManager<IdentityUser>(
                    new NoopUserStore(),
                    Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
                    new PasswordHasher<IdentityUser>(),
                    Array.Empty<IUserValidator<IdentityUser>>(),
                    Array.Empty<IPasswordValidator<IdentityUser>>(),
                    new UpperInvariantLookupNormalizer(),
                    new IdentityErrorDescriber(),
                    services: null!,
                    NullLogger<UserManager<IdentityUser>>.Instance),
                new HttpContextAccessor(),
                new NoopClaimsFactory(),
                Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
                NullLogger<SignInManager<IdentityUser>>.Instance,
                schemes: null!,
                confirmation: null!)
        {
        }

        public int PasswordSignInCalls { get; private set; }
        public bool? LockoutOnFailure { get; private set; }

        public override Task<SignInResult> PasswordSignInAsync(string userName, string password, bool isPersistent, bool lockoutOnFailure)
        {
            PasswordSignInCalls++;
            LockoutOnFailure = lockoutOnFailure;
            return Task.FromResult(SignInResult.Failed);
        }
    }

    private sealed class NoopClaimsFactory : IUserClaimsPrincipalFactory<IdentityUser>
    {
        public Task<ClaimsPrincipal> CreateAsync(IdentityUser user) =>
            Task.FromResult(new ClaimsPrincipal());
    }

    private sealed class NoopUserStore : IUserStore<IdentityUser>
    {
        public Task<string> GetUserIdAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> GetUserNameAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SetUserNameAsync(IdentityUser user, string? userName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> GetNormalizedUserNameAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SetNormalizedUserNameAsync(IdentityUser user, string? normalizedName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> CreateAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> UpdateAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> DeleteAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityUser?> FindByIdAsync(string userId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public void Dispose()
        {
        }
    }
}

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
using MostaqlK.Types.Primitives;
using MudBlazor;
using MudBlazor.Services;

namespace MostaqlK.Admin.Tests;

public sealed class LoginSecurityTests
{
    [Fact]
    public void Throttle_allows_only_the_configured_attempts_until_the_fixed_window_expires()
    {
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero));
        var throttle = new LoginThrottle(clock, permitLimit: PositiveInt.From(PlainInt.From(2)), window: TimeSpan.FromMinutes(1), capacity: PositiveInt.From(PlainInt.From(10)));

        Assert.True(throttle.TryAcquire(PlainString.From("203.0.113.10"), PlainString.From("admin@example.com"), out _).Value);
        clock.Advance(TimeSpan.FromSeconds(50));
        Assert.True(throttle.TryAcquire(PlainString.From("203.0.113.10"), PlainString.From("admin@example.com"), out _).Value);

        Assert.False(throttle.TryAcquire(PlainString.From("203.0.113.10"), PlainString.From("admin@example.com"), out var retryAfter).Value);
        Assert.Equal(TimeSpan.FromSeconds(10), retryAfter);

        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.True(throttle.TryAcquire(PlainString.From("203.0.113.10"), PlainString.From("admin@example.com"), out retryAfter).Value);
        Assert.Equal(TimeSpan.Zero, retryAfter);
    }

    [Fact]
    public void Throttle_normalizes_accounts_and_scopes_counters_by_remote_ip()
    {
        var throttle = new LoginThrottle(TimeProvider.System, permitLimit: PositiveInt.From(PlainInt.From(2)), window: TimeSpan.FromMinutes(5), capacity: PositiveInt.From(PlainInt.From(10)));

        Assert.True(throttle.TryAcquire(PlainString.From("203.0.113.10"), PlainString.From(" Admin@Example.com "), out _).Value);
        Assert.True(throttle.TryAcquire(PlainString.From("203.0.113.10"), PlainString.From("admin@example.com"), out _).Value);
        Assert.False(throttle.TryAcquire(PlainString.From("203.0.113.10"), PlainString.From("ADMIN@EXAMPLE.COM"), out _).Value);
        Assert.True(throttle.TryAcquire(PlainString.From("203.0.113.11"), PlainString.From("admin@example.com"), out _).Value);
    }

    [Fact]
    public void Throttle_is_thread_safe_under_concurrent_attempts()
    {
        var throttle = new LoginThrottle(TimeProvider.System, permitLimit: PositiveInt.From(PlainInt.From(5)), window: TimeSpan.FromMinutes(5), capacity: PositiveInt.From(PlainInt.From(10)));
        var allowed = 0;

        Parallel.For(0, 50, index =>
        {
            if (throttle.TryAcquire(PlainString.From("203.0.113.10"), PlainString.From("admin@example.com"), out _).Value)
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
        var throttle = new LoginThrottle(clock, permitLimit: PositiveInt.From(PlainInt.From(5)), window: TimeSpan.FromMinutes(1), capacity: PositiveInt.From(PlainInt.From(1)));

        Assert.True(throttle.TryAcquire(PlainString.From("203.0.113.10"), PlainString.From("first@example.com"), out _).Value);
        Assert.False(throttle.TryAcquire(PlainString.From("203.0.113.11"), PlainString.From("second@example.com"), out var retryAfter).Value);
        Assert.Equal(TimeSpan.FromMinutes(1), retryAfter);

        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(throttle.TryAcquire(PlainString.From("203.0.113.11"), PlainString.From("second@example.com"), out _).Value);
    }

    [Fact]
    public void Throttle_reset_allows_a_fresh_window_after_success()
    {
        var throttle = new LoginThrottle(TimeProvider.System, permitLimit: PositiveInt.From(PlainInt.From(1)), window: TimeSpan.FromMinutes(5), capacity: PositiveInt.From(PlainInt.From(10)));

        Assert.True(throttle.TryAcquire(PlainString.From("203.0.113.10"), PlainString.From("admin@example.com"), out _).Value);
        Assert.False(throttle.TryAcquire(PlainString.From("203.0.113.10"), PlainString.From("admin@example.com"), out _).Value);

        throttle.Reset(PlainString.From("203.0.113.10"), PlainString.From(" Admin@Example.com "));

        Assert.True(throttle.TryAcquire(PlainString.From("203.0.113.10"), PlainString.From("admin@example.com"), out _).Value);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/admin/overview")]
    [InlineData("/admin/settings?tab=storage#cookies")]
    public void Local_return_url_accepts_single_slash_paths_on_the_base_origin(string returnUrl) // boundary: xUnit MemberData supplies raw literals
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
    public void Local_return_url_rejects_external_and_normalization_bypasses(string? returnUrl) // boundary: xUnit MemberData supplies raw literals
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

        await cut.WaitForAssertionAsync(() => Assert.Equal(1, signInManager.PasswordSignInCalls.Value));
        Assert.True(signInManager.LockoutOnFailure!.Value.Value);
    }

    [Fact]
    public async Task Login_returns_429_before_password_verification_when_throttled()
    {
        var signInManager = new RecordingSignInManager();
        var httpContext = new DefaultHttpContext();
        var remoteIp = IPAddress.Parse("203.0.113.10");
        httpContext.Connection.RemoteIpAddress = remoteIp;
        var throttle = new LoginThrottle(TimeProvider.System, permitLimit: PositiveInt.From(PlainInt.From(1)), window: TimeSpan.FromSeconds(30), capacity: PositiveInt.From(PlainInt.From(10)));
        Assert.True(throttle.TryAcquire(PlainString.From(remoteIp.ToString()), PlainString.From("admin@example.com"), out _).Value);
        await using var context = CreateContext(signInManager, httpContext, throttle);
        var navigation = context.Services.GetRequiredService<NavigationManager>();
        navigation.NavigateTo(navigation.GetUriWithQueryParameter("ReturnUrl", "/admin/overview"));
        var cut = context.Render<Login>();
        cut.Find("#admin-email").Input("admin@example.com");

        cut.Find("form").Submit();

        await cut.WaitForAssertionAsync(() => Assert.Equal(StatusCodes.Status429TooManyRequests, httpContext.Response.StatusCode));
        Assert.Equal(0, signInManager.PasswordSignInCalls.Value);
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
        public UtcInstant UtcNow { get; set; } = UtcInstant.From(utcNow);

        public void Advance(TimeSpan amount) => UtcNow = UtcInstant.From(UtcNow.Value.Add(amount));

        public override DateTimeOffset GetUtcNow() => UtcNow.Value; // boundary: TimeProvider.GetUtcNow BCL signature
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

        private int _passwordSignInCalls;
        public NonNegativeInt PasswordSignInCalls => NonNegativeInt.From(PlainInt.From(_passwordSignInCalls));
        public PlainBool? LockoutOnFailure { get; private set; }

        // boundary: ASP.NET Core Identity SignInManager override signature
        public override Task<SignInResult> PasswordSignInAsync(string userName, string password, bool isPersistent, bool lockoutOnFailure)
        {
            _passwordSignInCalls++;
            LockoutOnFailure = PlainBool.From(lockoutOnFailure);
            return Task.FromResult(SignInResult.Failed);
        }
    }

    private sealed class NoopClaimsFactory : IUserClaimsPrincipalFactory<IdentityUser>
    {
        public Task<ClaimsPrincipal> CreateAsync(IdentityUser user) =>
            Task.FromResult(new ClaimsPrincipal());
    }

    // boundary: ASP.NET Core Identity IUserStore/SignInManager overrides use raw-string signatures
    private sealed class NoopUserStore : IUserStore<IdentityUser>
    {
        public Task<string> GetUserIdAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException(); // boundary: ASP.NET Core Identity IUserStore override signature
        public Task<string?> GetUserNameAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException(); // boundary: ASP.NET Core Identity IUserStore override signature
        public Task SetUserNameAsync(IdentityUser user, string? userName, CancellationToken cancellationToken) => throw new NotSupportedException(); // boundary: ASP.NET Core Identity IUserStore override signature
        public Task<string?> GetNormalizedUserNameAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException(); // boundary: ASP.NET Core Identity IUserStore override signature
        public Task SetNormalizedUserNameAsync(IdentityUser user, string? normalizedName, CancellationToken cancellationToken) => throw new NotSupportedException(); // boundary: ASP.NET Core Identity IUserStore override signature
        public Task<IdentityResult> CreateAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> UpdateAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> DeleteAsync(IdentityUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityUser?> FindByIdAsync(string userId, CancellationToken cancellationToken) => throw new NotSupportedException(); // boundary: ASP.NET Core Identity IUserStore override signature
        public Task<IdentityUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) => throw new NotSupportedException(); // boundary: ASP.NET Core Identity IUserStore override signature
        public void Dispose()
        {
        }
    }
}

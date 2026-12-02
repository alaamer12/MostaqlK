using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MostaqlK.Admin.Configuration;
using Xunit;
using IPNetwork = System.Net.IPNetwork;

namespace MostaqlK.Admin.Tests;

public sealed class HostSecurityTests
{
    [Fact]
    public async Task Forwarded_headers_are_honored_only_from_configured_trusted_proxies()
    {
        var adminOptions = new AdminOptions { DataRoot = Path.Combine(Path.GetTempPath(), "mostaqlk-host-security-options") };
        adminOptions.Validate();
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost,
            ForwardLimit = 1,
        };
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        foreach (var cidr in adminOptions.TrustedProxyCidrs)
        {
            options.KnownIPNetworks.Add(IPNetwork.Parse(cidr));
        }

        var untrusted = await ApplyForwardedHeadersAsync(options, "8.8.8.8");
        Assert.Equal(IPAddress.Parse("8.8.8.8"), untrusted.Connection.RemoteIpAddress);
        Assert.Equal("http", untrusted.Request.Scheme);
        Assert.Equal("internal:8080", untrusted.Request.Host.Value);

        var trusted = await ApplyForwardedHeadersAsync(options, "10.0.0.1");
        Assert.Equal(IPAddress.Parse("203.0.113.10"), trusted.Connection.RemoteIpAddress);
        Assert.Equal("https", trusted.Request.Scheme);
        Assert.Equal("admin.example.test", trusted.Request.Host.Value);
    }

    private static async Task<DefaultHttpContext> ApplyForwardedHeadersAsync(
        ForwardedHeadersOptions options,
        string remoteAddress)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(remoteAddress);
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("internal:8080");
        context.Request.Headers["X-Forwarded-For"] = "203.0.113.10";
        context.Request.Headers["X-Forwarded-Proto"] = "https";
        context.Request.Headers["X-Forwarded-Host"] = "admin.example.test";
        var invoked = false;
        var middleware = new ForwardedHeadersMiddleware(
            _ =>
            {
                invoked = true;
                return Task.CompletedTask;
            },
            NullLoggerFactory.Instance,
            Options.Create(options));

        await middleware.Invoke(context);

        Assert.True(invoked);
        return context;
    }
}

using System.Net;
using System.Text;
using MostaqlK.Core;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Infrastructure.Http.Transport;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using static MostaqlK.Engine.Tests.TransportTestStubs;

namespace MostaqlK.Engine.Tests;

/// <summary>
/// Ring 2 — plugin-level contracts against the REAL <see cref="RequestsTransportPlugin"/>
/// (loopback <see cref="HttpListener"/>) and <see cref="CffiTransportPlugin"/>: bounded body
/// (<c>TR-008</c>), browser-hint headers on GET, timeout mapping, and engine-unavailable
/// degradation (<c>TR-006</c>).
/// </summary>
public sealed class TransportPluginContractTests
{
    [Fact]
    public async Task Requests_plugin_returns_bounded_ok_response()
    {
        await using var server = await LoopbackServer.StartAsync("hello");
        var plugin = new RequestsTransportPlugin(Descriptor(), PlainBool.False);

        var result = await plugin.SendAsync(
            Descriptor(), Get(new Uri(server.Url)), CancellationToken.None);

        var response = Assert.IsType<Result<TransportSendResponse>>(result).Value;
        Assert.Equal(200, response.Status.Primitive.Value);
        Assert.Equal("hello", Encoding.UTF8.GetString(response.Body));
    }

    [Fact]
    public async Task Requests_plugin_rejects_body_over_max_bytes_with_TR008()
    {
        await using var server = await LoopbackServer.StartAsync(new string('x', 4096));
        var plugin = new RequestsTransportPlugin(Descriptor(), PlainBool.False);
        var request = Get(new Uri(server.Url)) with
        {
            MaxBodyBytes = PositiveLong.From(PlainLong.From(1024)),
        };

        var result = await plugin.SendAsync(Descriptor(), request, CancellationToken.None);

        Assert.True(result.IsError.Value);
        Assert.Equal("TR-008", result.Error.Code.Value);
    }

    [Fact]
    public async Task Requests_plugin_sends_browser_navigation_headers_on_get()
    {
        string? secFetch = null;
        await using var server = await LoopbackServer.StartAsync("ok", onRequest: request =>
            secFetch = request.Headers["Sec-Fetch-Dest"]);
        var plugin = new RequestsTransportPlugin(Descriptor(), PlainBool.False);

        var result = await plugin.SendAsync(Descriptor(), Get(new Uri(server.Url)), CancellationToken.None);

        Assert.True(result.IsOk.Value);
        Assert.Equal("document", secFetch);
    }

    [Fact]
    public async Task Requests_plugin_does_not_follow_redirects()
    {
        await using var server = await LoopbackServer.StartAsync(
            "redirecting", statusCode: 302, extraHeaders: "Location: /target\r\n");
        var plugin = new RequestsTransportPlugin(Descriptor(), PlainBool.False);

        var result = await plugin.SendAsync(
            Descriptor(), Get(new Uri(server.Url)), CancellationToken.None);

        var response = result.Value;
        Assert.Equal(302, response.Status.Primitive.Value);
        Assert.NotNull(response.Header("Location"));
    }

    [Fact]
    public async Task Cffi_plugin_reports_unavailable_engine_as_TR006_error_value()
    {
        var plugin = new CffiTransportPlugin(UnavailableCffiHttpEngine.Instance);

        Assert.False(plugin.IsAvailable.Value);
        var result = await plugin.SendAsync(
            Descriptor(), Get(new Uri(InertUrlGenerator.Root)), CancellationToken.None);

        Assert.True(result.IsError.Value);
        Assert.Equal("TR-006", result.Error.Code.Value);
    }

    /// <summary>Minimal loopback HTTP/1.1 server — one request per start, then disposes.</summary>
    private sealed class LoopbackServer : IAsyncDisposable
    {
        private readonly HttpListener _listener;
        private readonly CancellationTokenSource _cts = new();

        private LoopbackServer(HttpListener listener, string url) =>
            (_listener, Url) = (listener, url);

        public string Url { get; }

        public static async Task<LoopbackServer> StartAsync(
            string body,
            int statusCode = 200,
            string? extraHeaders = null,
            Action<HttpListenerRequest>? onRequest = null)
        {
            // Reserve a free port, then hand it to HttpListener.
            var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            var server = new LoopbackServer(listener, $"http://127.0.0.1:{port}/");
            _ = Task.Run(() => server.ServeOnceAsync(body, statusCode, extraHeaders, onRequest));
            return server;
        }

        private async Task ServeOnceAsync(
            string body, int statusCode, string? extraHeaders, Action<HttpListenerRequest>? onRequest)
        {
            try
            {
                var context = await _listener.GetContextAsync().WaitAsync(_cts.Token);
                onRequest?.Invoke(context.Request);
                var payload = Encoding.UTF8.GetBytes(body);
                context.Response.StatusCode = statusCode;
                if (extraHeaders is not null)
                {
                    foreach (var line in extraHeaders.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
                    {
                        var idx = line.IndexOf(':');
                        context.Response.Headers[line[..idx].Trim()] = line[(idx + 1)..].Trim();
                    }
                }

                context.Response.ContentLength64 = payload.Length;
                await context.Response.OutputStream.WriteAsync(payload, _cts.Token);
                context.Response.Close();
            }
            catch (Exception) when (_cts.IsCancellationRequested)
            {
                // Dispose raced the accept — expected.
            }
            catch (HttpListenerException)
            {
                // Listener closed mid-accept.
            }
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            _listener.Stop();
            _listener.Close();
            await _cts.CancelAsync();
            _cts.Dispose();
        }
    }
}

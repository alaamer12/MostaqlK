using System.Net;
using System.Text;
using Microsoft.Data.Sqlite;
using MostaqlK.Core;
using MostaqlK.Core.Parsing;
using MostaqlK.Core.Platform;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Models;
using MostaqlK.Services.Pipeline;
using MostaqlK.Sources.Mostaql;
using MostaqlK.TestSupport.Fakes;
using MostaqlK.TestSupport.Generators;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Engine.Tests;

public sealed class HardeningTests
{
    [Fact]
    public void Headless_identity_is_explicit()
    {
        Assert.Equal(AppPlatform.Headless, CurrentPlatform.Current);
        Assert.True(CurrentPlatform.IsHeadless.Value);
        Assert.False(CurrentPlatform.IsWindows.Value);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.1")]
    [InlineData("172.16.0.1")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.1.1")]
    [InlineData("100.64.0.1")]
    [InlineData("::1")]
    [InlineData("fc00::1")]
    [InlineData("fe80::1")]
    [InlineData("2001:db8::1")]
    public void Non_public_addresses_are_rejected(string value) // boundary: xUnit MemberData supplies raw literals
    {
        Assert.False(PublicNetworkPolicy.IsPublicAddress(IPAddress.Parse(value)).Value);
    }

    [Fact]
    public async Task Unapproved_attachment_host_sends_no_request_and_loads_no_cookie()
    {
        var descriptor = MostaqlSource.Instance;
        var jars = new CookieJarProvider([descriptor]);
        var cookieLoads = 0;
        jars.For(descriptor.Id).SecureProvider = () => { cookieLoads++; return SecretCookie.From(PlainString.From("session=secret")); };
        var handler = new StubHandler((_, _) => throw new InvalidOperationException("Network must not be called."));
        var factory = new StubHttpClientFactory(handler);
        var service = new AssetDownloadService(factory, new SourceRegistry([descriptor]), jars, ReadyReadiness());
        var asset = new Asset { FileName = PlainString.From("brief.pdf"), RawUrl = NonEmptyString.From(PlainString.From(UrlFixtureGenerator.MostaqlAttackerSubdomainUrl)), RequiresAuth = PlainBool.True };

        var result = await service.ResolveAsync(descriptor.Id, asset);

        Assert.Equal(AttachmentStatus.ManualDownloadRequired, result.Status);
        Assert.Equal(0, factory.CreateCount.Value);
        Assert.Equal(0, handler.RequestCount.Value);
        Assert.Equal(0, cookieLoads);
    }

    [Fact]
    public async Task Approved_attachment_streams_to_isolated_directory_with_source_cookie()
    {
        var descriptor = MostaqlSource.Instance;
        var jars = new CookieJarProvider([descriptor]);
        jars.For(descriptor.Id).SecureProvider = () => SecretCookie.From(PlainString.From("session=secret"));
        string? cookie = null;
        var handler = new StubHandler((request, _) =>
        {
            cookie = request.Headers.TryGetValues("Cookie", out var values) ? string.Join(";", values) : null;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("hello")),
            });
        });
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-engine-attachment-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var service = new AssetDownloadService(
                new StubHttpClientFactory(handler),
                new SourceRegistry([descriptor]),
                jars,
                ReadyReadiness(),
                new AssetDownloadOptions { AttachmentDirectory = FilePathBrand.From(PlainString.From(directory)) });
            var asset = new Asset { FileName = PlainString.From("../../brief.pdf"), RawUrl = NonEmptyString.From(PlainString.From(UrlFixtureGenerator.MostaqlFileUrl)), RequiresAuth = PlainBool.True };

            var result = await service.ResolveAsync(descriptor.Id, asset);

            Assert.Equal(AttachmentStatus.Downloaded, result.Status);
            Assert.Equal(directory, Path.GetDirectoryName(result.LocalPath?.Primitive.Value));
            Assert.Equal("hello", await File.ReadAllTextAsync(result.LocalPath!.Value.Primitive.Value));
            Assert.Equal("session=secret", cookie);
            Assert.Empty(Directory.GetFiles(directory, "*.part"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Oversized_attachment_stream_is_rejected_for_chunked_and_false_length_responses(bool chunked) // boundary: xUnit InlineData supplies raw literals
    {
        var descriptor = MostaqlSource.Instance;
        var jars = new CookieJarProvider([descriptor]);
        jars.For(descriptor.Id).SecureProvider = () => SecretCookie.From(PlainString.From("session=secret"));
        string? cookie = null;
        var content = new StreamContent(new ChunkedTestStream("123456"u8.ToArray(), chunkSize: 2));
        if (chunked)
        {
            content.Headers.ContentLength = null;
        }
        else
        {
            content.Headers.ContentLength = 1;
        }

        var handler = new StubHandler((request, _) =>
        {
            cookie = request.Headers.TryGetValues("Cookie", out var values) ? string.Join(";", values) : null;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        });
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-engine-attachment-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var service = new AssetDownloadService(
                new StubHttpClientFactory(handler),
                new SourceRegistry([descriptor]),
                jars,
                ReadyReadiness(),
                new AssetDownloadOptions { MaxBytes = PositiveLong.From(PlainLong.From(4)), AttachmentDirectory = FilePathBrand.From(PlainString.From(directory)) });
            var asset = new Asset { FileName = PlainString.From("brief.pdf"), RawUrl = NonEmptyString.From(PlainString.From(UrlFixtureGenerator.MostaqlFileUrl)), RequiresAuth = PlainBool.True };

            var result = await service.ResolveAsync(descriptor.Id, asset);

            Assert.Equal(AttachmentStatus.ManualDownloadRequired, result.Status);
            Assert.Contains("download limit", result.Message?.Primitive.Value, StringComparison.OrdinalIgnoreCase);
            Assert.Null(result.LocalPath);
            Assert.Equal("session=secret", cookie);
            Assert.Equal(1, handler.RequestCount.Value);
            Assert.Empty(Directory.GetFiles(directory, "*", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Cancellation_mid_attachment_stream_removes_the_partial_file()
    {
        var descriptor = MostaqlSource.Instance;
        var jars = new CookieJarProvider([descriptor]);
        var stream = new GatedTestStream("hello"u8.ToArray(), chunkSize: 2);
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(stream),
        }));
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-engine-attachment-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        using var cancellation = new CancellationTokenSource();
        try
        {
            var service = new AssetDownloadService(
                new StubHttpClientFactory(handler),
                new SourceRegistry([descriptor]),
                jars,
                ReadyReadiness(),
                new AssetDownloadOptions { AttachmentDirectory = FilePathBrand.From(PlainString.From(directory)) });
            var asset = new Asset { FileName = PlainString.From("brief.pdf"), RawUrl = NonEmptyString.From(PlainString.From(UrlFixtureGenerator.MostaqlFileUrl)) };

            var download = service.ResolveAsync(descriptor.Id, asset, cancellation.Token);
            await stream.FirstRead.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download);
            Assert.Equal(1, handler.RequestCount.Value);
            Assert.Empty(Directory.GetFiles(directory, "*", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Attachment_stream_io_failure_removes_the_partial_file()
    {
        var descriptor = MostaqlSource.Instance;
        var jars = new CookieJarProvider([descriptor]);
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new FailingTestStream("hello"u8.ToArray(), chunkSize: 2)),
        }));
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-engine-attachment-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var service = new AssetDownloadService(
                new StubHttpClientFactory(handler),
                new SourceRegistry([descriptor]),
                jars,
                ReadyReadiness(),
                new AssetDownloadOptions { AttachmentDirectory = FilePathBrand.From(PlainString.From(directory)) });
            var asset = new Asset { FileName = PlainString.From("brief.pdf"), RawUrl = NonEmptyString.From(PlainString.From(UrlFixtureGenerator.MostaqlFileUrl)) };

            var result = await service.ResolveAsync(descriptor.Id, asset);

            Assert.Equal(AttachmentStatus.ManualDownloadRequired, result.Status);
            Assert.Contains("download failed", result.Message?.Primitive.Value, StringComparison.OrdinalIgnoreCase);
            Assert.Null(result.LocalPath);
            Assert.Empty(Directory.GetFiles(directory, "*", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Attachment_atomic_rename_failure_leaves_no_partial_file()
    {
        var descriptor = MostaqlSource.Instance;
        var jars = new CookieJarProvider([descriptor]);
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent("hello"u8.ToArray()),
        }));
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-engine-attachment-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        Directory.CreateDirectory(Path.Combine(directory, "brief.pdf"));
        try
        {
            var service = new AssetDownloadService(
                new StubHttpClientFactory(handler),
                new SourceRegistry([descriptor]),
                jars,
                ReadyReadiness(),
                new AssetDownloadOptions { AttachmentDirectory = FilePathBrand.From(PlainString.From(directory)) });
            var asset = new Asset { FileName = PlainString.From("brief.pdf"), RawUrl = NonEmptyString.From(PlainString.From(UrlFixtureGenerator.MostaqlFileUrl)) };

            var result = await service.ResolveAsync(descriptor.Id, asset);

            Assert.Equal(AttachmentStatus.ManualDownloadRequired, result.Status);
            Assert.Contains("download failed", result.Message?.Primitive.Value, StringComparison.OrdinalIgnoreCase);
            Assert.Null(result.LocalPath);
            Assert.Empty(Directory.GetFiles(directory, "*", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Approved_hostname_resolving_to_a_private_address_is_rejected_before_a_file_is_written()
    {
        var descriptor = new LocalDnsDescriptor();
        var jars = new CookieJarProvider([descriptor]);
        jars.For(descriptor.Id).SecureProvider = () => SecretCookie.From(PlainString.From("session=secret"));
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-engine-attachment-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var service = new AssetDownloadService(
                new HttpClientPolicyFactory(),
                new SourceRegistry([descriptor]),
                jars,
                ReadyReadiness(),
                new AssetDownloadOptions { AttachmentDirectory = FilePathBrand.From(PlainString.From(directory)) });
            var asset = new Asset { FileName = PlainString.From("brief.pdf"), RawUrl = NonEmptyString.From(PlainString.From(UrlFixtureGenerator.LocalhostFileUrl)), RequiresAuth = PlainBool.True };
            Assert.True(descriptor.IsSameSiteUrl(HttpUrl.From(PlainString.From(asset.RawUrl.Value.Value))).Value);

            var result = await service.ResolveAsync(descriptor.Id, asset);

            Assert.True(result.Status is AttachmentStatus.ManualDownloadRequired or AttachmentStatus.AuthFailed,
                $"Expected a safe rejection, got {result.Status}: {result.Message?.Primitive.Value}");
            Assert.True(result.Message?.Primitive.Value.Contains("non-public", StringComparison.OrdinalIgnoreCase) == true
                || result.Message?.Primitive.Value.Contains("private", StringComparison.OrdinalIgnoreCase) == true, result.Message?.Primitive.Value);
            Assert.Null(result.LocalPath);
            Assert.Empty(Directory.GetFiles(directory, "*", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Html_auth_fallback_is_not_saved_and_does_not_retry()
    {
        var descriptor = MostaqlSource.Instance;
        var jars = new CookieJarProvider([descriptor]);
        jars.For(descriptor.Id).SecureProvider = () => SecretCookie.From(PlainString.From("session=secret"));
        string? cookie = null;
        var handler = new StubHandler((request, _) =>
        {
            cookie = request.Headers.TryGetValues("Cookie", out var values) ? string.Join(";", values) : null;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("<!DOCTYPE HTML><html><body>Sign in</body></html>", Encoding.UTF8, "text/html"),
            });
        });
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-engine-attachment-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var service = new AssetDownloadService(
                new StubHttpClientFactory(handler),
                new SourceRegistry([descriptor]),
                jars,
                ReadyReadiness(),
                new AssetDownloadOptions { AttachmentDirectory = FilePathBrand.From(PlainString.From(directory)) });
            var asset = new Asset { FileName = PlainString.From("brief.pdf"), RawUrl = NonEmptyString.From(PlainString.From(UrlFixtureGenerator.MostaqlFileUrl)), RequiresAuth = PlainBool.True };

            var result = await service.ResolveAsync(descriptor.Id, asset);

            Assert.Equal(AttachmentStatus.AuthFailed, result.Status);
            Assert.Contains("HTML", result.Message?.Primitive.Value, StringComparison.OrdinalIgnoreCase);
            Assert.Null(result.LocalPath);
            Assert.Equal("session=secret", cookie);
            Assert.Equal(1, handler.RequestCount.Value);
            Assert.Empty(Directory.GetFiles(directory, "*", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Authenticated_attachment_without_cookie_sends_no_request_and_writes_no_file()
    {
        var descriptor = MostaqlSource.Instance;
        var jars = new CookieJarProvider([descriptor]);
        jars.For(descriptor.Id).SecureProvider = () => null;
        var handler = new StubHandler((_, _) => throw new InvalidOperationException("Network must not be called."));
        var factory = new StubHttpClientFactory(handler);
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-engine-attachment-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var service = new AssetDownloadService(
                factory,
                new SourceRegistry([descriptor]),
                jars,
                ReadyReadiness(),
                new AssetDownloadOptions { AttachmentDirectory = FilePathBrand.From(PlainString.From(directory)) });
            var asset = new Asset { FileName = PlainString.From("brief.pdf"), RawUrl = NonEmptyString.From(PlainString.From(UrlFixtureGenerator.MostaqlFileUrl)), RequiresAuth = PlainBool.True };

            var result = await service.ResolveAsync(descriptor.Id, asset);

            Assert.Equal(AttachmentStatus.ManualDownloadRequired, result.Status);
            Assert.Contains("No session cookie", result.Message?.Primitive.Value, StringComparison.OrdinalIgnoreCase);
            Assert.Null(result.LocalPath);
            Assert.Equal(0, factory.CreateCount.Value);
            Assert.Equal(0, handler.RequestCount.Value);
            Assert.Empty(Directory.GetFiles(directory, "*", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Attachment_network_waits_for_explicit_readiness_gate()
    {
        var descriptor = MostaqlSource.Instance;
        var jars = new CookieJarProvider([descriptor]);
        var cookieLoads = 0;
        jars.For(descriptor.Id).SecureProvider = () => { cookieLoads++; return SecretCookie.From(PlainString.From("session=secret")); };
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent("hello"u8.ToArray()),
        }));
        var readinessEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseReadiness = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var readiness = new SourceReadiness();
        readiness.Initialize(() =>
        {
            readinessEntered.SetResult();
            return releaseReadiness.Task;
        });
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-engine-attachment-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var service = new AssetDownloadService(
                new StubHttpClientFactory(handler),
                new SourceRegistry([descriptor]),
                jars,
                readiness,
                new AssetDownloadOptions { AttachmentDirectory = FilePathBrand.From(PlainString.From(directory)) });
            var asset = new Asset { FileName = PlainString.From("brief.pdf"), RawUrl = NonEmptyString.From(PlainString.From(UrlFixtureGenerator.MostaqlFileUrl)), RequiresAuth = PlainBool.True };

            var download = service.ResolveAsync(descriptor.Id, asset);
            await readinessEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.False(download.IsCompleted);
            Assert.Equal(0, cookieLoads);
            Assert.Equal(0, handler.RequestCount.Value);
            releaseReadiness.SetResult();

            var result = await download.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(AttachmentStatus.Downloaded, result.Status);
            Assert.Equal(1, cookieLoads);
            Assert.Equal(1, handler.RequestCount.Value);
        }
        finally
        {
            releaseReadiness.TrySetResult();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Public_http_attachment_downloads_without_loading_or_sending_cookie()
    {
        var descriptor = MostaqlSource.Instance;
        var jars = new CookieJarProvider([descriptor]);
        var cookieLoads = 0;
        jars.For(descriptor.Id).SecureProvider = () => { cookieLoads++; return SecretCookie.From(PlainString.From("session=secret")); };
        string? cookie = null;
        var handler = new StubHandler((request, _) =>
        {
            cookie = request.Headers.TryGetValues("Cookie", out var values) ? string.Join(";", values) : null;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("hello")),
            });
        });
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-engine-attachment-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var service = new AssetDownloadService(
                new StubHttpClientFactory(handler),
                new SourceRegistry([descriptor]),
                jars,
                ReadyReadiness(),
                new AssetDownloadOptions { AttachmentDirectory = FilePathBrand.From(PlainString.From(directory)) });
            var asset = new Asset { FileName = PlainString.From("brief.pdf"), RawUrl = NonEmptyString.From(PlainString.From(UrlFixtureGenerator.HttpMostaqlFileUrl)) };

            var result = await service.ResolveAsync(descriptor.Id, asset);

            Assert.Equal(AttachmentStatus.Downloaded, result.Status);
            Assert.Null(cookie);
            Assert.Equal(0, cookieLoads);
            Assert.Equal("hello", await File.ReadAllTextAsync(result.LocalPath!.Value.Primitive.Value));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Authenticated_http_attachment_is_rejected_without_request_or_cookie_load()
    {
        var descriptor = MostaqlSource.Instance;
        var jars = new CookieJarProvider([descriptor]);
        var cookieLoads = 0;
        jars.For(descriptor.Id).SecureProvider = () => { cookieLoads++; return SecretCookie.From(PlainString.From("session=secret")); };
        var handler = new StubHandler((_, _) => throw new InvalidOperationException("Network must not be called."));
        var factory = new StubHttpClientFactory(handler);
        var service = new AssetDownloadService(factory, new SourceRegistry([descriptor]), jars, ReadyReadiness());
        var asset = new Asset { FileName = PlainString.From("brief.pdf"), RawUrl = NonEmptyString.From(PlainString.From(UrlFixtureGenerator.HttpMostaqlFileUrl)), RequiresAuth = PlainBool.True };

        var result = await service.ResolveAsync(descriptor.Id, asset);

        Assert.Equal(AttachmentStatus.ManualDownloadRequired, result.Status);
        Assert.Contains("require HTTPS", result.Message?.Primitive.Value, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, factory.CreateCount.Value);
        Assert.Equal(0, handler.RequestCount.Value);
        Assert.Equal(0, cookieLoads);
    }

    [Fact]
    public async Task Https_to_http_attachment_redirect_is_rejected_without_second_request()
    {
        var descriptor = MostaqlSource.Instance;
        var jars = new CookieJarProvider([descriptor]);
        jars.For(descriptor.Id).SecureProvider = () => SecretCookie.From(PlainString.From("session=secret"));
        var handler = new StubHandler((request, _) =>
        {
            if (string.Equals(request.RequestUri?.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found)
                {
                    Headers = { Location = new Uri(UrlFixtureGenerator.HttpMostaqlFileRedirectUrl) },
                });
            }

            throw new InvalidOperationException("The downgraded request must not be sent.");
        });
        var service = new AssetDownloadService(
            new StubHttpClientFactory(handler),
            new SourceRegistry([descriptor]),
            jars,
            ReadyReadiness());
        var limiter = new TokenBucketRateLimiter(requestsPerMinute: RateLimitRpm.From(PlainInt.From(2)), safeRequests: PlainBool.False)
        {
            RefillPerSecond = PositiveDouble.From(PlainDouble.From(1e-9)),
        };
        var asset = new Asset { FileName = PlainString.From("brief.pdf"), RawUrl = NonEmptyString.From(PlainString.From(UrlFixtureGenerator.MostaqlFileUrl)), RequiresAuth = PlainBool.True };

        var result = await service.ResolveAsync(descriptor.Id, asset, limiter);

        Assert.Equal(AttachmentStatus.ManualDownloadRequired, result.Status);
        Assert.Contains("downgraded", result.Message?.Primitive.Value, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, handler.RequestCount.Value);
        Assert.InRange(limiter.AvailableTokens.Value, 1, 1.0001);
    }

    [Fact]
    public async Task Enrichment_consumes_rate_tokens_for_detail_and_every_redirected_attachment_request()
    {
        var descriptor = MostaqlSource.Instance;
        var jars = new CookieJarProvider([descriptor]);
        var handler = new StubHandler((request, _) =>
        {
            if (string.Equals(request.RequestUri?.AbsolutePath, "/file/1", StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Found)
                {
                    Headers = { Location = new Uri(UrlFixtureGenerator.MostaqlFileRedirectUrl) },
                });
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("hello")),
            });
        });
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-engine-attachment-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var limiter = new TokenBucketRateLimiter(requestsPerMinute: RateLimitRpm.From(PlainInt.From(3)), safeRequests: PlainBool.False)
            {
                RefillPerSecond = PositiveDouble.From(PlainDouble.From(1e-9)),
            };
            var assetService = new AssetDownloadService(
                new StubHttpClientFactory(handler),
                new SourceRegistry([descriptor]),
                jars,
                ReadyReadiness(),
                new AssetDownloadOptions { AttachmentDirectory = FilePathBrand.From(PlainString.From(directory)) });
            var details = new ProjectDetails
            {
                Source = descriptor.Id,
                Attachments = [new Asset { FileName = PlainString.From("brief.pdf"), RawUrl = NonEmptyString.From(PlainString.From(UrlFixtureGenerator.MostaqlFileUrl)) }],
            };
            var service = new EnrichmentService(
                new FakeSourceEnrichment(details.Source)
                {
                    Handler = (_, _) => Task.FromResult(Result<ProjectDetails>.Ok(details)),
                },
                limiter,
                assetService)
            {
                DownloadAssets = PlainBool.True,
            };

            var result = await service.EnrichAsync(new SourceProjectId(descriptor.Id, SiteProjectId.From(PlainLong.From(1001))));

            Assert.True(result.IsOk.Value);
            Assert.Equal(2, handler.RequestCount.Value);
            Assert.InRange(limiter.AvailableTokens.Value, 0, 0.0001);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Html_reader_enforces_streaming_byte_limit()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent("12345"u8.ToArray()),
        };
        response.Content.Headers.ContentLength = null;
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            HttpContentReader.ReadLimitedBytesAsync(response, PositiveLong.From(PlainLong.From(4))));
    }

    [Fact]
    public async Task Html_reader_decodes_bounded_content()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent("hello"u8.ToArray()),
        };
        Assert.Equal("hello", (await HttpContentReader.ReadLimitedHtmlAsync(response)).Value);
    }

    [Fact]
    public async Task Backlog_outcomes_are_durable_source_scoped_and_paged()
    {
        var directory = Path.Combine(Path.GetTempPath(), "mostaqlk-engine-db-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var databasePath = Path.Combine(directory, "test.db");
            var factory = new SqliteConnectionFactory(FilePathBrand.From(PlainString.From(databasePath)));
            using (factory.CreateConnection()) { }
            var registry = new SourceRegistry([MostaqlSource.Instance, Sources.Nafezly.NafezlySource.Instance]);
            var repository = new ProjectRepository(factory, registry);
            var first = new SourceProjectId(SourceId.Mostaql, SiteProjectId.From(PlainLong.From(1001)));
            var second = new SourceProjectId(SourceId.Mostaql, SiteProjectId.From(PlainLong.From(1002)));
            var otherSource = new SourceProjectId(SourceId.From(PlainString.From("nafezly")), SiteProjectId.From(PlainLong.From(1001)));
            Assert.True((await repository.AddToBacklogAsync(first)).IsOk.Value);
            Assert.True((await repository.AddToBacklogAsync(second)).IsOk.Value);
            Assert.True((await repository.AddToBacklogAsync(otherSource)).IsOk.Value);

            var firstPage = await repository.GetBacklogPageAsync(SourceId.Mostaql, null, PositiveInt.From(PlainInt.From(1)));
            Assert.True(firstPage.IsOk.Value);
            Assert.Single(firstPage.Value.Items);
            Assert.NotNull(firstPage.Value.NextCursor);
            var secondPage = await repository.GetBacklogPageAsync(SourceId.Mostaql, firstPage.Value.NextCursor, PositiveInt.From(PlainInt.From(1)));
            Assert.True(secondPage.IsOk.Value);
            Assert.Single(secondPage.Value.Items);
            Assert.NotEqual(firstPage.Value.Items[0], secondPage.Value.Items[0]);
            Assert.DoesNotContain(otherSource, firstPage.Value.Items);
            Assert.DoesNotContain(otherSource, secondPage.Value.Items);

            var error = new DomainError(
                NonEmptyString.From(PlainString.From("TEST-001")),
                NonEmptyString.From(PlainString.From("synthetic")),
                NonEmptyString.From(PlainString.From("synthetic")));
            Assert.True((await repository.MarkBacklogFailedAsync(first, error, FailureDisposition.Terminal)).IsOk.Value);
            var remaining = await repository.GetBacklogPageAsync(SourceId.Mostaql, null, PositiveInt.From(PlainInt.From(10)));
            Assert.True(remaining.IsOk.Value);
            Assert.DoesNotContain(first, remaining.Value.Items);
            Assert.Contains(second, remaining.Value.Items);

            using var connection = factory.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT status, last_error_code FROM discovery_backlog WHERE source_id = 'mostaql' AND project_id = 1001;";
            using var reader = command.ExecuteReader();
            Assert.True(reader.Read());
            Assert.Equal("failed", reader.GetString(0));
            Assert.Equal("TEST-001", reader.GetString(1));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Deferred_write_failure_is_surfaced_by_flush()
    {
        await DeferredPreferences.FlushAsync();
        DeferredPreferences.Enqueue(
            NonEmptyString.From(PlainString.From("xunit-synthetic")),
            () => Task.FromException(new IOException("synthetic")));
        await Assert.ThrowsAsync<IOException>(() => DeferredPreferences.FlushAsync());
        Assert.IsType<IOException>(DeferredPreferences.LastFailure);
        await DeferredPreferences.FlushAsync();
    }

    private static SourceReadiness ReadyReadiness()
    {
        var readiness = new SourceReadiness();
        readiness.Initialize(() => Task.CompletedTask);
        return readiness;
    }

    private sealed class LocalDnsDescriptor : ISourceDescriptor
    {
        private static MostaqlSource Source => MostaqlSource.Instance;
        public SourceId Id => Source.Id;
        public NonEmptyString DisplayNameAr => Source.DisplayNameAr;
        public NonEmptyString DisplayNameLatin => Source.DisplayNameLatin;
        public DomainName Domain => DomainName.From(PlainString.From("localhost"));
        public NonEmptyString RailGlyph => Source.RailGlyph;
        public NonEmptyString RailIconImageName => Source.RailIconImageName;
        public NonEmptyString ToastBannerImageName => Source.ToastBannerImageName;
        public BrandTokenSet Brands => Source.Brands;
        public RateLimitRpm DefaultRequestsPerMinute => Source.DefaultRequestsPerMinute;
        public NonEmptyString CurrencySuffix => Source.CurrencySuffix;
        public NonEmptyString? OwnerFallbackMeta => Source.OwnerFallbackMeta;
        public SourceCapabilities Capabilities => Source.Capabilities;
        public ParseProfile Profile => Source.Profile;
        public SelectorMap Selectors => Source.Selectors;
        public IReadOnlyList<FieldSpec> SchemaMap => Source.SchemaMap;
        public SecretKey CookieSecretKey => Source.CookieSecretKey;
        public CookieName? SessionCookieName => Source.SessionCookieName;
        public SecretKey? LegacyCookieSecretKey => Source.LegacyCookieSecretKey;
        public NonEmptyString LegacyCookieEnvInlineVar => Source.LegacyCookieEnvInlineVar;
        public NonEmptyString LegacyCookieEnvFileVar => Source.LegacyCookieEnvFileVar;
        public NonEmptyString SettingsContainerId => Source.SettingsContainerId;
        public NonEmptyString UserAgent => Source.UserAgent;
        public NonEmptyString AcceptHeader => Source.AcceptHeader;
        public NonEmptyString AcceptLanguageHeader => Source.AcceptLanguageHeader;
        public NonNegativeLong InternalIdBand => Source.InternalIdBand;
        public IReadOnlyList<FilterFacetSpec> FilterFacets => Source.FilterFacets;
        public QueryString BuildQueryFromFacets(IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> selections) => Source.BuildQueryFromFacets(selections);
        public IReadOnlyDictionary<FilterFacetKey, IReadOnlyList<FilterFacetValue>> ParseFacetSelection(QueryString? queryParams) => Source.ParseFacetSelection(queryParams);
        public HttpUrl BuildListingUrl(QueryString? queryParams) => Source.BuildListingUrl(queryParams);
        public ProjectUrl BuildProjectUrl(SiteProjectId siteProjectId) => Source.BuildProjectUrl(siteProjectId);
        public CanonicalProjectUrl BuildCanonicalProjectUrl(SiteProjectId siteProjectId, ProjectTitle title) => Source.BuildCanonicalProjectUrl(siteProjectId, title);
        public HttpUrl BuildAbsoluteUrl(PlainString pathOrUrl) => Source.BuildAbsoluteUrl(pathOrUrl);
        public PlainBool IsSameSiteUrl(HttpUrl url) => PlainBool.From(
            Uri.TryCreate(url.Primitive.Value, UriKind.Absolute, out var uri)
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.Ordinal) || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal))
            && uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase));
    }

    // boundary: System.IO.Stream overrides keep BCL raw signatures
    private sealed class ChunkedTestStream(byte[] bytes, int chunkSize) : Stream
    {
        private int _position;
        public override bool CanRead => true; // boundary: System.IO.Stream override signature
        public override bool CanSeek => false; // boundary: System.IO.Stream override signature
        public override bool CanWrite => false; // boundary: System.IO.Stream override signature
        public override long Length => throw new NotSupportedException(); // boundary: System.IO.Stream override signature
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); } // boundary: System.IO.Stream override signature
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => ReadChunk(buffer.AsSpan(offset, count)); // boundary: System.IO.Stream override signature
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => // boundary: System.IO.Stream override signature
            Task.FromResult(ReadChunk(buffer.AsSpan(offset, count)));
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) // boundary: System.IO.Stream override signature
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(ReadChunk(buffer.Span));
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException(); // boundary: System.IO.Stream override signature
        public override void SetLength(long value) => throw new NotSupportedException(); // boundary: System.IO.Stream override signature
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException(); // boundary: System.IO.Stream override signature
        private int ReadChunk(Span<byte> destination)
        {
            var count = Math.Min(destination.Length, Math.Min(chunkSize, bytes.Length - _position));
            bytes.AsSpan(_position, count).CopyTo(destination);
            _position += count;
            return count;
        }
    }

    // boundary: System.IO.Stream overrides keep BCL raw signatures
    private sealed class GatedTestStream(byte[] bytes, int chunkSize) : Stream
    {
        private bool _firstRead = true;
        public TaskCompletionSource FirstRead { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override bool CanRead => true; // boundary: System.IO.Stream override signature
        public override bool CanSeek => false; // boundary: System.IO.Stream override signature
        public override bool CanWrite => false; // boundary: System.IO.Stream override signature
        public override long Length => throw new NotSupportedException(); // boundary: System.IO.Stream override signature
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); } // boundary: System.IO.Stream override signature
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException(); // boundary: System.IO.Stream override signature
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) // boundary: System.IO.Stream override signature
        {
            if (_firstRead)
            {
                _firstRead = false;
                var count = Math.Min(buffer.Length, chunkSize);
                bytes.AsSpan(0, count).CopyTo(buffer.Span);
                FirstRead.SetResult();
                return ValueTask.FromResult(count);
            }

            return WaitForEndAsync(cancellationToken);
        }
        private static async ValueTask<int> WaitForEndAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException(); // boundary: System.IO.Stream override signature
        public override void SetLength(long value) => throw new NotSupportedException(); // boundary: System.IO.Stream override signature
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException(); // boundary: System.IO.Stream override signature
    }

    // boundary: System.IO.Stream overrides keep BCL raw signatures
    private sealed class FailingTestStream(byte[] bytes, int chunkSize) : Stream
    {
        private bool _firstRead = true;
        public override bool CanRead => true; // boundary: System.IO.Stream override signature
        public override bool CanSeek => false; // boundary: System.IO.Stream override signature
        public override bool CanWrite => false; // boundary: System.IO.Stream override signature
        public override long Length => throw new NotSupportedException(); // boundary: System.IO.Stream override signature
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); } // boundary: System.IO.Stream override signature
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException(); // boundary: System.IO.Stream override signature
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) // boundary: System.IO.Stream override signature
        {
            if (_firstRead)
            {
                _firstRead = false;
                var count = Math.Min(buffer.Length, chunkSize);
                bytes.AsSpan(0, count).CopyTo(buffer.Span);
                return ValueTask.FromResult(count);
            }

            return ValueTask.FromException<int>(new IOException("Synthetic attachment disk failure."));
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException(); // boundary: System.IO.Stream override signature
        public override void SetLength(long value) => throw new NotSupportedException(); // boundary: System.IO.Stream override signature
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException(); // boundary: System.IO.Stream override signature
    }

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        private int _requestCount;
        public NonNegativeInt RequestCount => NonNegativeInt.From(PlainInt.From(_requestCount));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            _requestCount++;
            return send(request, cancellationToken);
        }
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientPolicyFactory
    {
        private int _createCount;
        public NonNegativeInt CreateCount => NonNegativeInt.From(PlainInt.From(_createCount));

        public HttpClient Create(ISourceDescriptor descriptor) => throw new InvalidOperationException("Use the policy overload.");

        public HttpClient Create(ISourceDescriptor descriptor, SourceHttpClientOptions options)
        {
            _createCount++;
            return new HttpClient(handler);
        }
    }
}

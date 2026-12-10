using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MostaqlK.Admin.Components;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Security;
using MostaqlK.Admin.Services;
using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Infrastructure.Http;
using MostaqlK.Services;
using MostaqlK.Sources.Mostaql;
using MostaqlK.Types.Brands;
using MudBlazor;
using MudBlazor.Services;

namespace MostaqlK.Admin.Tests;

public sealed class CookieClearTests
{
    private const string CookieHeader = "mostaql_session=secret";

    [Fact]
    public async Task CookieVault_WhenClearFails_ShowsRetryableErrorAndKeepsSession()
    {
        var repository = new StubSecretRepository
        {
            DeleteError = new DomainError(
                "DB-002",
                "internal delete failure",
                "The stored session could not be deleted from the repository.")
        };
        var store = await CreateStoreAsync(repository);
        await using var context = CreateContext(store);
        var shell = new AdminShellState { Source = MostaqlSource.Instance.Id.ToString() };
        var provider = context.Render<MudDialogProvider>();
        var cut = RenderVault(context, shell);

        await ConfirmClearAsync(cut, provider);

        await cut.WaitForAssertionAsync(() =>
            Assert.Contains("The stored session could not be deleted from the repository.", cut.Markup));
        Assert.Contains("Retry clear", cut.Markup);
        Assert.DoesNotContain("Session cleared", cut.Markup);
        Assert.True(store.HasCookie);
        Assert.Equal(CookieHeader, repository.Values[MostaqlSource.Instance.CookieSecretKey]);

        repository.DeleteError = null;
        cut.FindAll("button").Single(button => button.TextContent.Trim() == "Retry clear").Click();

        await cut.WaitForAssertionAsync(() => Assert.Contains("Session cleared", cut.Markup));
        Assert.False(store.HasCookie);
        Assert.False(repository.Values.ContainsKey(MostaqlSource.Instance.CookieSecretKey));
    }

    [Fact]
    public async Task CookieVault_WhenClearSucceeds_ShowsSuccessAndRemovesSession()
    {
        var repository = new StubSecretRepository();
        var store = await CreateStoreAsync(repository);
        await using var context = CreateContext(store);
        var shell = new AdminShellState { Source = MostaqlSource.Instance.Id.ToString() };
        var provider = context.Render<MudDialogProvider>();
        var cut = RenderVault(context, shell);

        await ConfirmClearAsync(cut, provider);

        await cut.WaitForAssertionAsync(() => Assert.Contains("Session cleared", cut.Markup));
        Assert.DoesNotContain("Retry clear", cut.Markup);
        Assert.False(store.HasCookie);
        Assert.False(repository.Values.ContainsKey(MostaqlSource.Instance.CookieSecretKey));
    }

    private static async Task<CookieStore> CreateStoreAsync(ISecretRepository repository)
    {
        var descriptor = MostaqlSource.Instance;
        var store = new CookieStore(repository, descriptor, new CookieJarProvider([descriptor]));
        Assert.Equal(1, await store.SaveFromFileContentAsync(CookieHeader));
        return store;
    }

    private static BunitContext CreateContext(CookieStore store)
    {
        var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        var services = new ServiceCollection();
        services.AddMudServices();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton<ICookieStoreProvider>(new StubCookieStoreProvider(store));
        services.AddSingleton(new SourceRegistry([MostaqlSource.Instance]));
        services.AddSingleton<IPipelineCoordinator>(new StubPipelineCoordinator());
        services.AddSingleton<IAdminAuditService, StubAuditService>();
        foreach (var descriptor in services)
        {
            context.Services.Add(descriptor);
        }

        context.Render<MudThemeProvider>();
        return context;
    }

    private static IRenderedComponent<IComponent> RenderVault(BunitContext context, AdminShellState shell)
    {
        RenderFragment content = builder =>
        {
            builder.OpenComponent<CascadingValue<AdminShellState>>(0);
            builder.AddAttribute(1, "Value", shell);
            builder.AddAttribute(2, "ChildContent", (RenderFragment)(child =>
            {
                child.OpenComponent<CookieVault>(0);
                child.CloseComponent();
            }));
            builder.CloseComponent();
        };
        return context.Render(content);
    }

    private static async Task ConfirmClearAsync(
        IRenderedComponent<IComponent> cut,
        IRenderedComponent<MudDialogProvider> provider)
    {
        var vault = cut.FindComponent<CookieVault>();
        vault.Find(".form-actions button.danger").Click();
        await provider.WaitForAssertionAsync(() => Assert.NotNull(provider.Find("button.danger")));
        provider.Find("button.danger").Click();
    }

    private sealed class StubCookieStoreProvider(CookieStore store) : ICookieStoreProvider
    {
        public IReadOnlyCollection<CookieStore> Stores { get; } = [store];

        public CookieStore For(SourceId source) =>
            source == MostaqlSource.Instance.Id
                ? store
                : throw new KeyNotFoundException($"No cookie store registered for source '{source}'.");

        public Task InitializeAllAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class StubPipelineCoordinator : IPipelineCoordinator
    {
        public Task<Result<PipelineStatus>> GetStatusAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<PipelineStatus>.Ok(new PipelineStatus(true, 0, 0, 0, 0, null, null, [])));

        public Task<Result<OperationReference>> RunNowAsync(string source, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<OperationReference>.Ok(new OperationReference("test", "queued", DateTimeOffset.UtcNow)));

        public Task<Result<bool>> SetRunningAsync(bool isRunning, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<bool>.Ok(true));

        public Task<Result<bool>> SetSourceEnabledAsync(string source, bool enabled, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<bool>.Ok(true));
    }

    private sealed class StubAuditService : IAdminAuditService
    {
        public Task RecordAsync(string action, string target, string outcome, string? errorCode = null, object? payload = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task RecordSystemAsync(string action, string target, string outcome, string? errorCode = null, object? payload = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class StubSecretRepository : ISecretRepository
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);
        public DomainError? DeleteError { get; set; }

        public Task<Result<string?>> GetAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<string?>.Ok(Values.TryGetValue(key, out var value) ? value : null));

        public Task<Result<bool>> SetAsync(string key, string value, CancellationToken cancellationToken = default)
        {
            Values[key] = value;
            return Task.FromResult(Result<bool>.Ok(true));
        }

        public Task<Result<bool>> DeleteAsync(string key, CancellationToken cancellationToken = default)
        {
            if (DeleteError is not null)
            {
                return Task.FromResult(Result<bool>.Err(DeleteError));
            }

            Values.Remove(key);
            return Task.FromResult(Result<bool>.Ok(true));
        }

        public Task<Result<DateTime?>> GetUpdatedAtAsync(string key, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<DateTime?>.Ok(Values.ContainsKey(key) ? DateTime.UtcNow : null));
    }
}

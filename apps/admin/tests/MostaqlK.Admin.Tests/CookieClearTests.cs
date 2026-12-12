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
using MostaqlK.Types.Primitives;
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
                NonEmptyString.From(PlainString.From("DB-002")),
                NonEmptyString.From(PlainString.From("internal delete failure")),
                NonEmptyString.From(PlainString.From("The stored session could not be deleted from the repository.")))
        };
        var store = await CreateStoreAsync(repository);
        await using var context = CreateContext(store);
        var shell = new AdminShellState { Source = MostaqlSource.Instance.Id };
        var provider = context.Render<MudDialogProvider>();
        var cut = RenderVault(context, shell);

        await ConfirmClearAsync(cut, provider);

        await cut.WaitForAssertionAsync(() =>
            Assert.Contains("The stored session could not be deleted from the repository.", cut.Markup));
        Assert.Contains("Retry clear", cut.Markup);
        Assert.DoesNotContain("Session cleared", cut.Markup);
        Assert.True(store.HasCookie.Value);
        Assert.Equal(CookieHeader, repository.Values[PlainString.From(MostaqlSource.Instance.CookieSecretKey.ToString())].Value);

        repository.DeleteError = null;
        cut.FindAll("button").Single(button => string.Equals(button.TextContent.Trim(), "Retry clear", StringComparison.Ordinal)).Click();

        await cut.WaitForAssertionAsync(() => Assert.Contains("Session cleared", cut.Markup));
        Assert.False(store.HasCookie.Value);
        Assert.False(repository.Values.ContainsKey(PlainString.From(MostaqlSource.Instance.CookieSecretKey.ToString())));
    }

    [Fact]
    public async Task CookieVault_WhenClearSucceeds_ShowsSuccessAndRemovesSession()
    {
        var repository = new StubSecretRepository();
        var store = await CreateStoreAsync(repository);
        await using var context = CreateContext(store);
        var shell = new AdminShellState { Source = MostaqlSource.Instance.Id };
        var provider = context.Render<MudDialogProvider>();
        var cut = RenderVault(context, shell);

        await ConfirmClearAsync(cut, provider);

        await cut.WaitForAssertionAsync(() => Assert.Contains("Session cleared", cut.Markup));
        Assert.DoesNotContain("Retry clear", cut.Markup);
        Assert.False(store.HasCookie.Value);
        Assert.False(repository.Values.ContainsKey(PlainString.From(MostaqlSource.Instance.CookieSecretKey.ToString())));
    }

    private static async Task<CookieStore> CreateStoreAsync(ISecretRepository repository)
    {
        var descriptor = MostaqlSource.Instance;
        var store = new CookieStore(repository, descriptor, new CookieJarProvider([descriptor]));
        var saveResult = await store.SaveFromFileContentAsync(PlainString.From(CookieHeader));
        Assert.True(saveResult.IsOk.Value);
        Assert.Equal(1, saveResult.Value.Value);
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
            Task.FromResult(Result<PipelineStatus>.Ok(new PipelineStatus(PlainBool.True, PositiveInt.From(PlainInt.From(1)), NonNegativeInt.Zero, NonNegativeInt.Zero, NonNegativeDouble.Zero, null, null, [])));

        public Task<Result<OperationReference>> RunNowAsync(SourceId? source, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<OperationReference>.Ok(new OperationReference(OperationId.From(PlainString.From("test")), JobRunStatus.Queued, UtcTimestamp.Now())));

        public Task<Result<PlainBool>> SetRunningAsync(PlainBool isRunning, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));

        public Task<Result<PlainBool>> SetSourceEnabledAsync(SourceId source, PlainBool enabled, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
    }

    private sealed class StubAuditService : IAdminAuditService
    {
        // boundary: IAdminAuditService contract is raw-string (src-owned interface)
        public Task RecordAsync(string action, string target, string outcome, string? errorCode = null, object? payload = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        // boundary: IAdminAuditService contract is raw-string (src-owned interface)
        public Task RecordSystemAsync(string action, string target, string outcome, string? errorCode = null, object? payload = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class StubSecretRepository : ISecretRepository
    {
        public Dictionary<PlainString, PlainString> Values { get; } = new();
        public DomainError? DeleteError { get; set; }

        public Task<Result<PlainString?>> GetAsync(SecretKey key, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<PlainString?>.Ok(Values.TryGetValue(PlainString.From(key.ToString()), out var value) ? value : null));

        public Task<Result<PlainBool>> SetAsync(SecretKey key, NonEmptyString value, CancellationToken cancellationToken = default)
        {
            Values[PlainString.From(key.ToString())] = value.AsPlain();
            return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
        }

        public Task<Result<PlainBool>> DeleteAsync(SecretKey key, CancellationToken cancellationToken = default)
        {
            if (DeleteError is not null)
            {
                return Task.FromResult(Result<PlainBool>.Err(DeleteError));
            }

            Values.Remove(PlainString.From(key.ToString()));
            return Task.FromResult(Result<PlainBool>.Ok(PlainBool.True));
        }

        public Task<Result<UtcTimestamp?>> GetUpdatedAtAsync(SecretKey key, CancellationToken cancellationToken = default) =>
            Task.FromResult(Result<UtcTimestamp?>.Ok(Values.ContainsKey(PlainString.From(key.ToString())) ? UtcTimestamp.Now() : null));
    }
}

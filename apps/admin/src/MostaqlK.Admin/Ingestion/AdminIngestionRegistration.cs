using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MostaqlK.Admin.Configuration;
using MostaqlK.Admin.Contracts;
using MostaqlK.Admin.Ingestion.Adapters;
using MostaqlK.Admin.Jobs;
using MostaqlK.Admin.Services;
using MostaqlK.Core.Sources;

namespace MostaqlK.Admin.Ingestion;

public static class AdminIngestionRegistration
{
    public static IServiceCollection AddAdminIngestion(
        this IServiceCollection services,
        AdminOptions options)
    {
        options.Validate();
        services.AddSingleton(options);
        services.AddSingleton<PlatformEnablement>();
        services.AddSingleton<AdminIngestionStore>();
        services.AddSingleton<IngestionWorkSignal>();
        services.AddSingleton<SourceRuntimeCollection>();
        services.AddSingleton<SourceAccessPolicy>();
        services.AddSingleton<IngestionProcessor>();
        services.AddSingleton<AdminFrontierSourceAdapter>();
        services.AddSingleton<AdminScrapingStageExecutor>();
        services.AddSingleton<AdminCommitSinkAdapter>();
        services.AddSingleton<PipelineCoordinator>();
        services.AddSingleton<IPipelineCoordinator>(provider =>
            provider.GetRequiredService<PipelineCoordinator>());
        services.AddSingleton<IIngestionJobDispatcher>(provider =>
            provider.GetRequiredService<PipelineCoordinator>());
        services.AddSingleton<PipelineJobs>();
        services.AddHostedService<IngestionBackgroundService>();
        return services;
    }
}

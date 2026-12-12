using MostaqlK.Core.Sources;
using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Features.Projects.Views.Layouts;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;
using MostaqlK.UI.PlatformComponents;

namespace MostaqlK.Features.Projects.Views;

[QueryProperty(nameof(ProjectId), "projectId")]
[QueryProperty(nameof(SourceIdParam), "sourceId")]
public partial class ProjectDetailsPage : ContentPage
{
    private readonly ProjectDetailsViewModel _viewModel;
    private readonly IProjectRepository _projectRepository;
    private readonly View? _activeLayout;

    public string? ProjectId { get; set; }

    /// <summary>Source the project belongs to; absent (deep links from older builds) means the default source.</summary>
    public string? SourceIdParam { get; set; }

    public ProjectDetailsPage(ProjectDetailsViewModel viewModel, IProjectRepository projectRepository)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _projectRepository = projectRepository;
        BindingContext = _viewModel;

        var layoutFactory = PlatformSelect.For<Func<View>>(
            windows: () => new ProjectDetailsWindowsLayout(_viewModel),
            android: () => new ProjectDetailsMobileLayout(_viewModel),
            ios: () => new ProjectDetailsMobileLayout(_viewModel),
            macCatalyst: () => new ProjectDetailsWindowsLayout(_viewModel)
        );
        _activeLayout = layoutFactory?.Invoke();
        Content = _activeLayout;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        MostaqlK.Services.Diagnostics.FeedTrace.Log(PlainString.From("Details"), PlainString.From("appear"), new
        {
            source = SourceIdParam ?? "default",
            projectId = ProjectId ?? "(none)",
            navStack = Shell.Current?.Navigation.NavigationStack.Count ?? -1,
        });
        var source = SourceId.TryFrom(PlainString.From(SourceIdParam), out var parsedSource)
            ? parsedSource
            : SourceId.LegacyDefaultSource;
        if (string.IsNullOrWhiteSpace(ProjectId))
        {
            var newest = await _projectRepository.GetNewestProjectIdAsync(source);
            if (!newest.IsOk.Value)
            {
                _viewModel.SetError(PlainString.From(newest.Error.ExternalMessage.Value));
            }
            else if (newest.Value is SourceProjectId newestId)
            {
                await _viewModel.LoadAsync(newestId);
            }
            else
            {
                _viewModel.SetError(PlainString.From("لا توجد مشاريع محفوظة لعرضها."));
            }
        }
        else if (long.TryParse(ProjectId, System.Globalization.CultureInfo.InvariantCulture, out var projectId) && projectId > 0)
        {
            await _viewModel.LoadAsync(new SourceProjectId(source, SiteProjectId.From(PlainLong.From(projectId))));
        }
        else
        {
            _viewModel.SetError(PlainString.From("معرّف المشروع غير صالح."));
        }
    }
}

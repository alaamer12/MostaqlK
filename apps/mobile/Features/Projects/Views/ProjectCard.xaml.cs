using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Features.Projects.Views.Layouts;

namespace MostaqlK.Features.Projects.Views;

/// <summary>
/// Mobile project card wrapper hosting <see cref="ProjectCardMobileLayout"/> directly.
/// </summary>
public partial class ProjectCard : ContentView
{
    public ProjectCard()
    {
        InitializeComponent();
        Content = new ProjectCardMobileLayout();
    }

    public ProjectCard(ProjectCardViewModel viewModel) : this()
    {
        BindingContext = viewModel;
    }
}

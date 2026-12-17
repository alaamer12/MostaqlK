using MostaqlK.Features.Projects.ViewModels;
using MostaqlK.Features.Projects.Views.Layouts;

namespace MostaqlK.Features.Projects.Views;

public partial class ProjectCard : ContentView
{
    public ProjectCard()
    {
        InitializeComponent();
        Content = new ProjectCardWindowsLayout();
    }

    public ProjectCard(ProjectCardViewModel viewModel) : this()
    {
        BindingContext = viewModel;
    }
}

using MostaqlK.Core.Navigation;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Services.Onboarding;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Features.Projects.Views;

/// <summary>
/// Mobile-only welcome screen introduced in the split mobile head app. Completes lightweight
/// onboarding defaults and navigates into the Shell tab bar (<c>//MainWindowPage</c>).
/// </summary>
public partial class WelcomePage : ContentPage
{
    public const string RouteName = "WelcomePage";

    private readonly OnboardingStateService _onboardingStateService;

    public WelcomePage(OnboardingStateService onboardingStateService)
    {
        ArgumentNullException.ThrowIfNull(onboardingStateService);
        _onboardingStateService = onboardingStateService;
        InitializeComponent();
    }

#pragma warning disable S3168, VSTHRD100 // MAUI Clicked event handler requires async void.
    private async void OnGetStartedClicked(object? sender, EventArgs e)
#pragma warning restore S3168, VSTHRD100
    {
        await CompleteAndNavigateAsync(AppRoutes.Projects);
    }

#pragma warning disable S3168, VSTHRD100 // MAUI Clicked event handler requires async void.
    private async void OnOpenSettingsClicked(object? sender, EventArgs e)
#pragma warning restore S3168, VSTHRD100
    {
        await CompleteAndNavigateAsync(AppRoutes.Settings);
    }

    private async Task CompleteAndNavigateAsync(MostaqlK.Types.Brands.AppRoutePath targetRoute)
    {
        try
        {
            if (!_onboardingStateService.IsCompleted.Value)
            {
                await _onboardingStateService.CompleteAsync([]);
            }
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("WelcomePage.CompleteOnboarding"), ex);
        }

        if (Shell.Current is not null)
        {
            await AppRoutes.NavigateAsync(targetRoute);
        }
    }
}

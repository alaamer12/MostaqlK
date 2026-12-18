using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using MostaqlK.Core;
using MostaqlK.Core.Navigation;
using MostaqlK.Features.Settings.ViewModels;
using MostaqlK.Services.Background;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Features.Settings.Views.Layouts;

public partial class SettingsPanelMobileLayout : ContentView
{
    public SettingsPanelMobileLayout()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public SettingsPanelMobileLayout(SettingsViewModel viewModel) : this()
    {
        BindingContext = viewModel;
    }

    private void OnLoaded(object? sender, EventArgs e) => RefreshBackgroundCard();

    private IMobileBackgroundPollController? ResolveController() =>
        IPlatformApplication.Current?.Services?.GetService<IMobileBackgroundPollController>();

    private void RefreshBackgroundCard()
    {
        var controller = ResolveController();
        if (controller is null)
        {
            BackgroundCard.IsVisible = false;
            return;
        }

        BackgroundCard.IsVisible = true;
        var caps = controller.Capabilities;
        var isStopped = controller.IsUserStopped.Value;
        var modeText = controller.ActiveMode == MobileBackgroundMode.SideloadPersistent
            ? "الوضع النشط: مراقبة مستمرة (Sideload)"
            : "الوضع النشط: متوافق مع المتجر (تحديث دوري كل 15 دقيقة)";
        BackgroundModeStatusLabel.Text = isStopped ? $"{modeText} — متوقف يدوياً" : modeText;

        BackgroundModeButtons.IsVisible = caps.SupportsModeSwitching.Value;
        BackgroundUnsupportedNote.IsVisible = caps.UnsupportedReasonAr is not null;
        BackgroundUnsupportedNote.Text = caps.UnsupportedReasonAr?.Value ?? string.Empty;

        BatteryExemptionButton.IsVisible = caps.SupportsBatteryExemption.Value
            && !controller.IsBatteryOptimizationIgnored.Value;

        TogglePollingButton.Text = isStopped ? "استئناف المراقبة في الخلفية" : "إيقاف المراقبة في الخلفية";
    }

    private void ShowError(DomainError error)
    {
        BackgroundErrorLabel.Text = error.FixMessage is not null
            ? $"{error.ExternalMessage.Value} — {error.FixMessage.Value}"
            : error.ExternalMessage.Value;
        BackgroundErrorLabel.IsVisible = true;
    }

    private void ClearError()
    {
        BackgroundErrorLabel.Text = string.Empty;
        BackgroundErrorLabel.IsVisible = false;
    }

    private void ApplyResult(Result<PlainBool> result)
    {
        if (result.IsError.Value)
        {
            ShowError(result.Error);
        }
        else
        {
            ClearError();
        }

        RefreshBackgroundCard();
    }

    private void OnSideloadModeClicked(object? sender, EventArgs e)
    {
        if (ResolveController() is { } controller)
        {
            ApplyResult(controller.SetMode(MobileBackgroundMode.SideloadPersistent));
        }
    }

    private void OnStoreModeClicked(object? sender, EventArgs e)
    {
        if (ResolveController() is { } controller)
        {
            ApplyResult(controller.SetMode(MobileBackgroundMode.StoreCompliant));
        }
    }

    private async void OnBatteryExemptionClicked(object? sender, EventArgs e)
    {
        if (ResolveController() is { } controller)
        {
            ApplyResult(await controller.RequestBatteryOptimizationExemptionAsync().ConfigureAwait(true));
        }
    }

    private void OnTogglePollingClicked(object? sender, EventArgs e)
    {
        if (ResolveController() is not { } controller)
        {
            return;
        }

        ApplyResult(controller.IsUserStopped.Value
            ? controller.SetMode(controller.ActiveMode)
            : controller.Stop());
    }

    private async void OnBackClicked(object? sender, EventArgs e)
    {
        await AppRoutes.NavigateAsync(AppRoutes.Projects);
    }
}

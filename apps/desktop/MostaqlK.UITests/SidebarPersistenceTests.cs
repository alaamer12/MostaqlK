using NUnit.Framework;
using OpenQA.Selenium;
using OpenQA.Selenium.Appium.Windows;
using MostaqlK.UITests.Utils;

namespace MostaqlK.UITests;

[TestFixture]
public class SidebarPersistenceTests
{
    private static WindowsDriver<WindowsElement> Driver => AppiumSetup.Driver!;

    [Test]
    public async Task SidebarStat_PersistsAcrossNavigation()
    {
        // 1. Wait for MainWindowPage to load.
        var statLabel = await UiDebugger.WaitAndFind(Driver, "Sidebar_StatValueLabel");
        
        // Wait for data to load (it might be "0" initially, then update to "12" due to DesignDataSeeder).
        var wait = new OpenQA.Selenium.Support.UI.WebDriverWait(Driver, TimeSpan.FromSeconds(10));
        wait.Until(d => !string.Equals(statLabel.Text, "0", StringComparison.Ordinal));
        
        var initialValue = statLabel.Text;
        Assert.That(initialValue, Is.Not.EqualTo("0"), "Stat value should be loaded (non-zero).");

        // 2. Navigate to Settings.
        await UiDebugger.WaitAndClick(Driver, "Sidebar_SettingsButton");
        var settingsStatLabel = await UiDebugger.WaitAndFind(Driver, "Sidebar_StatValueLabel");
        Assert.That(settingsStatLabel.Text, Is.EqualTo(initialValue), "Stat value should persist on Settings page.");

        // 3. Navigate to About.
        await UiDebugger.WaitAndClick(Driver, "Sidebar_AboutButton");
        var aboutStatLabel = await UiDebugger.WaitAndFind(Driver, "Sidebar_StatValueLabel");
        Assert.That(aboutStatLabel.Text, Is.EqualTo(initialValue), "Stat value should persist on About page.");

        // 4. Navigate back to Projects.
        await UiDebugger.WaitAndClick(Driver, "Sidebar_ProjectsButton");
        var projectsStatLabel = await UiDebugger.WaitAndFind(Driver, "Sidebar_StatValueLabel");
        Assert.That(projectsStatLabel.Text, Is.EqualTo(initialValue), "Stat value should persist when returning to Projects page.");
    }
}

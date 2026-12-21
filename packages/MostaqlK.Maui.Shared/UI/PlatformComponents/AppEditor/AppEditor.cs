using Microsoft.Maui.Controls;

namespace MostaqlK.UI.PlatformComponents;

/// <summary>
/// Shared, platform-neutral multiline text editor. Same shape everywhere; only native handler
/// mapping differs per OS (see <c>AppEditor.Android.cs</c> and <c>AppEditor.iOS.cs</c>).
/// </summary>
public partial class AppEditor : Editor
{
    public AppEditor()
    {
        SetDynamicResource(TextColorProperty, "TextPrimary");
        SetDynamicResource(PlaceholderColorProperty, "TextMuted");
    }
}

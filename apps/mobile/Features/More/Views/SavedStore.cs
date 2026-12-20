using System.Text.Json;
using Microsoft.Maui.Storage;

namespace MostaqlK.Features.More.Views;

/// <summary>
/// Local bookmark store mirroring the mockup's <c>v4-saved.js</c> contract: a JSON list of
/// "source:projectId" keys under the <c>mostaqlk-saved</c> preference. UI-parity scope only —
/// the backend has no saved-projects table yet, so this is the honest local equivalent.
/// </summary>
public static class SavedStore
{
    private const string Key = "mostaqlk-saved";

    public static IReadOnlyList<string> Ids()
    {
        var raw = Preferences.Default.Get(Key, string.Empty);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }
        try
        {
            return JsonSerializer.Deserialize<List<string>>(raw) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static int Count() => Ids().Count;

    public static bool Has(string source, string projectId) =>
        Ids().Contains($"{source}:{projectId}", StringComparer.Ordinal);

    /// <summary>Toggles membership; returns the new saved state.</summary>
    public static bool Toggle(string source, string projectId)
    {
        var key = $"{source}:{projectId}";
        var list = Ids().ToList();
        var nowSaved = !list.Remove(key);
        if (nowSaved)
        {
            list.Add(key);
        }
        Preferences.Default.Set(Key, JsonSerializer.Serialize(list));
        return nowSaved;
    }

    public static void Remove(string source, string projectId)
    {
        var key = $"{source}:{projectId}";
        var list = Ids().Where(k => k != key).ToList();
        Preferences.Default.Set(Key, JsonSerializer.Serialize(list));
    }

    public static void Clear() => Preferences.Default.Remove(Key);
}

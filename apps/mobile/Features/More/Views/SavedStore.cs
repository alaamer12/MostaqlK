using System.Text.Json;
using Microsoft.Maui.Storage;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Features.More.Views;

/// <summary>
/// Local bookmark store persisting <c>source:projectId</c> composite keys under the
/// <c>mostaqlk-saved</c> preference until a dedicated saved-projects table exists.
/// Zero hardcoded platform names, inline colors, or demo seed fixtures.
/// </summary>
public static class SavedStore
{
    private const string Key = "mostaqlk-saved";

    /// <summary>Raised after any mutating operation (<see cref="Add(string, string)"/>, <see cref="Remove(string, string)"/>, <see cref="Toggle(string, string)"/>, or <see cref="Clear"/>).</summary>
    public static event Action? Changed;

    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SavedStore_Ids")]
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
        catch (JsonException ex)
        {
            InteractionLogger.Fault(PlainString.From("SavedStore.Ids.InvalidJson"), ex);
            return [];
        }
    }

    public static int Count() => Ids().Count;

    public static bool Has(string source, string projectId)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(projectId))
        {
            return false;
        }

        return Ids().Contains(FormatKey(source, projectId), StringComparer.Ordinal);
    }

    public static bool Has(SourceId source, SiteProjectId projectId) =>
        Has(source.ToString(), projectId.Primitive.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Adds a bookmark key if it is not already stored.</summary>
    public static void Add(string source, string projectId)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(projectId))
        {
            return;
        }

        var key = FormatKey(source, projectId);
        var list = Ids().ToList();
        if (list.Contains(key, StringComparer.Ordinal))
        {
            return;
        }

        list.Add(key);
        Save(list);
    }

    public static void Add(SourceId source, SiteProjectId projectId) =>
        Add(source.ToString(), projectId.Primitive.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>Toggles membership; returns the new saved state.</summary>
    public static bool Toggle(string source, string projectId)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(projectId))
        {
            return false;
        }

        var key = FormatKey(source, projectId);
        var list = Ids().ToList();
        var nowSaved = !list.Remove(key);
        if (nowSaved)
        {
            list.Add(key);
        }

        Save(list);
        return nowSaved;
    }

    public static bool Toggle(SourceId source, SiteProjectId projectId) =>
        Toggle(source.ToString(), projectId.Primitive.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public static void Remove(string source, string projectId)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(projectId))
        {
            return;
        }

        var key = FormatKey(source, projectId);
        var list = Ids().ToList();
        if (list.RemoveAll(k => string.Equals(k, key, StringComparison.Ordinal)) > 0)
        {
            Save(list);
        }
    }

    public static void Remove(SourceId source, SiteProjectId projectId) =>
        Remove(source.ToString(), projectId.Primitive.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));

    public static void Clear()
    {
        Preferences.Default.Remove(Key);
        Changed?.Invoke();
    }

    private static string FormatKey(string source, string projectId) => $"{source}:{projectId}";

    private static void Save(List<string> list)
    {
        Preferences.Default.Set(Key, JsonSerializer.Serialize(list));
        Changed?.Invoke();
    }
}

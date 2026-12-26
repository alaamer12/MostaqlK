using System.Text.Json;
using Microsoft.Maui.Storage;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services;

/// <summary>
/// Mobile-only half of <see cref="SavedProjectsStore"/> hydration: reads the retired
/// <see cref="SavedProjectsStore.LegacyPreferenceKey"/> preferences payload and imports it into
/// <c>saved_projects</c>. Kept out of the store itself so the store stays MAUI-free and can run
/// headless in <c>net11.0</c> tests (RX suite); the host injects
/// <see cref="ImportAsync"/> as the store's <c>importLegacyBookmarks</c> delegate.
/// </summary>
public static class LegacySavedBookmarksImporter
{
    /// <summary>
    /// One-time import of the retired <c>mostaqlk-saved</c> preferences JSON (a list of
    /// <c>"source:projectId"</c> strings) into <c>saved_projects</c>, then removes the key.
    /// Idempotent: the key is deleted even when every entry fails to parse.
    /// </summary>
    [MostaqlK.Core.ErrorOutcome(MostaqlK.Core.ErrorOutcome.Handled, Label = "SavedProjectsStore.ImportLegacyPreferencesAsync")]
    public static async Task ImportAsync(ISavedProjectRepository repository, CancellationToken cancellationToken = default)
    {
        var raw = Preferences.Default.Get(SavedProjectsStore.LegacyPreferenceKey, string.Empty);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        try
        {
            var keys = JsonSerializer.Deserialize<List<string>>(raw) ?? [];
            foreach (var key in keys)
            {
                var separator = key.IndexOf(':', StringComparison.Ordinal);
                if (separator <= 0
                    || !SourceId.TryFrom(PlainString.From(key[..separator]), out var source)
                    || !long.TryParse(key[(separator + 1)..], System.Globalization.NumberStyles.Integer,
                        System.Globalization.CultureInfo.InvariantCulture, out var rawId)
                    || !SiteProjectId.TryFrom(PlainLong.From(rawId), out var siteId))
                {
                    continue;
                }

                var identity = new SourceProjectId(source, siteId);
                _ = await repository.SetSavedAsync(identity, PlainBool.True, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (JsonException ex)
        {
            InteractionLogger.Fault(PlainString.From("SavedProjectsStore.LegacyImport.InvalidJson"), ex);
        }

        Preferences.Default.Remove(SavedProjectsStore.LegacyPreferenceKey);
    }
}

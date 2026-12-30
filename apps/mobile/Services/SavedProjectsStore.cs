using MostaqlK.Core;
using MostaqlK.Core.Sources;
using MostaqlK.Infrastructure.Database;
using MostaqlK.Services.Diagnostics;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Services;

/// <summary>
/// In-memory bookmark set backed by <see cref="ISavedProjectRepository"/> (schema v13
/// <c>saved_projects</c>). Hydrated once at startup; every read is an O(1) lock lookup so
/// <c>CollectionView</c> scroll recycling never touches disk or parses JSON. On first
/// hydration it runs the injected one-time idempotent import of the legacy
/// <c>Preferences.Default["mostaqlk-saved"]</c> JSON list (see
/// <see cref="LegacySavedBookmarksImporter"/>), then removes that key.
/// </summary>
public sealed class SavedProjectsStore
{
    /// <summary>Legacy preferences key retired by the v13 migration import.</summary>
    public const string LegacyPreferenceKey = "mostaqlk-saved";

    private readonly ISavedProjectRepository _repository;
    private readonly Func<CancellationToken, Task>? _importLegacyBookmarks;
    private readonly Action<Action> _marshal;
    private readonly SemaphoreSlim _hydrateLock = new(1, 1);
    private readonly System.Threading.Lock _gate = new();
    private HashSet<SourceProjectId> _ids = [];
    private volatile bool _hydrated;

    /// <summary>DB-backed bookmark set over <c>saved_projects</c> (schema v13).</summary>
    /// <param name="importLegacyBookmarks">
    /// One-time importer for the retired <see cref="LegacyPreferenceKey"/> preferences payload.
    /// The mobile host injects <c>LegacySavedBookmarksImporter.ImportAsync</c>; headless hosts
    /// pass <see langword="null"/> (no legacy data exists off-device).
    /// </param>
    /// <param name="marshal">Optional UI-thread marshal for <see cref="Changed"/>.</param>
    public SavedProjectsStore(
        ISavedProjectRepository repository,
        Func<CancellationToken, Task>? importLegacyBookmarks = null,
        Action<Action>? marshal = null)
    {
        _repository = repository;
        _importLegacyBookmarks = importLegacyBookmarks;
        _marshal = marshal ?? (static action => action());
    }

    /// <summary>Raised after any successful mutation or refresh.</summary>
    public event Action? Changed;

    /// <summary>O(1) membership check — safe on the UI thread during scroll recycling.</summary>
    public PlainBool IsSaved(SourceProjectId projectId)
    {
        lock (_gate)
        {
            return PlainBool.From(_ids.Contains(projectId));
        }
    }

    /// <summary>Number of hydrated bookmarks (all sources).</summary>
    public NonNegativeInt Count
    {
        get
        {
            lock (_gate)
            {
                return NonNegativeInt.From(PlainInt.From(_ids.Count));
            }
        }
    }

    /// <summary>
    /// Loads the bookmark set (and runs the one-time legacy Preferences import) on first use.
    /// Idempotent and safe to call from every page's appearing path.
    /// </summary>
    public async Task EnsureHydratedAsync(CancellationToken cancellationToken = default)
    {
        if (_hydrated)
        {
            return;
        }

        await _hydrateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_hydrated)
            {
                return;
            }

            if (_importLegacyBookmarks is { } import)
            {
                await import(cancellationToken).ConfigureAwait(false);
            }

            var result = await _repository.GetSavedIdsAsync(source: null, cancellationToken).ConfigureAwait(false);
            if (result.IsOk.Value)
            {
                lock (_gate)
                {
                    _ids = new HashSet<SourceProjectId>(result.Value);
                }

                _hydrated = true;
            }
            else
            {
                InteractionLogger.Failure(PlainString.From("SavedProjectsStore.Hydrate"), result.Error);
            }
        }
        finally
        {
            _hydrateLock.Release();
        }
    }

    /// <summary>Toggles the bookmark; returns the new saved state. Optimistic in-memory update rolled back on persistence failure.</summary>
    public async Task<PlainBool> ToggleAsync(SourceProjectId projectId, CancellationToken cancellationToken = default)
    {
        await EnsureHydratedAsync(cancellationToken).ConfigureAwait(false);
        var nowSaved = !IsSaved(projectId).Value;
        return await SetSavedCoreAsync(projectId, PlainBool.From(nowSaved), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sets the bookmark to an explicit state; returns the applied state.</summary>
    public async Task<PlainBool> SetSavedAsync(SourceProjectId projectId, PlainBool isSaved, CancellationToken cancellationToken = default)
    {
        await EnsureHydratedAsync(cancellationToken).ConfigureAwait(false);
        return await SetSavedCoreAsync(projectId, isSaved, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reloads the set from the repository (e.g. after Clear All Data).</summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        await EnsureHydratedAsync(cancellationToken).ConfigureAwait(false);
        var result = await _repository.GetSavedIdsAsync(source: null, cancellationToken).ConfigureAwait(false);
        if (result.IsOk.Value)
        {
            lock (_gate)
            {
                _ids = new HashSet<SourceProjectId>(result.Value);
            }

            RaiseChanged();
        }
    }

    /// <summary>Clears every bookmark (optionally one source) in memory and in SQLite.</summary>
    public async Task<PlainBool> ClearAllAsync(SourceId? source = null, CancellationToken cancellationToken = default)
    {
        await EnsureHydratedAsync(cancellationToken).ConfigureAwait(false);
        var result = await _repository.ClearAllSavedAsync(source, cancellationToken).ConfigureAwait(false);
        if (!result.IsOk.Value)
        {
            InteractionLogger.Failure(PlainString.From("SavedProjectsStore.ClearAll"), result.Error);
            return PlainBool.False;
        }

        lock (_gate)
        {
            if (source is { } s)
            {
                _ids.RemoveWhere(id => id.Source == s);
            }
            else
            {
                _ids.Clear();
            }
        }

        RaiseChanged();
        return PlainBool.True;
    }

    private async Task<PlainBool> SetSavedCoreAsync(SourceProjectId projectId, PlainBool isSaved, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (isSaved.Value)
            {
                _ids.Add(projectId);
            }
            else
            {
                _ids.Remove(projectId);
            }
        }

        var result = await _repository.SetSavedAsync(projectId, isSaved, cancellationToken).ConfigureAwait(false);
        if (!result.IsOk.Value)
        {
            InteractionLogger.Failure(PlainString.From("SavedProjectsStore.SetSaved"), result.Error);
            lock (_gate)
            {
                if (isSaved.Value)
                {
                    _ids.Remove(projectId);
                }
                else
                {
                    _ids.Add(projectId);
                }
            }

            return PlainBool.From(!isSaved.Value);
        }

        RaiseChanged();
        return isSaved;
    }

    private void RaiseChanged()
    {
        try
        {
            _marshal(() =>
            {
                var handler = Changed;
                if (handler is null)
                {
                    return;
                }

                foreach (var subscriber in handler.GetInvocationList())
                {
                    try
                    {
                        ((Action)subscriber)();
                    }
                    catch (Exception ex)
                    {
                        InteractionLogger.Fault(PlainString.From("SavedProjectsStore.Changed"), ex);
                    }
                }
            });
        }
        catch (Exception ex)
        {
            InteractionLogger.Fault(PlainString.From("SavedProjectsStore.Changed.Marshal"), ex);
        }
    }
}

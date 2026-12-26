using MostaqlK.Core.Sources;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Platform;

/// <summary>
/// Frame-decoupled persistence for preference/settings writes (v3 plan Steps 2–3): keystroke-rate
/// settings edits, filter applies and mark-read DB writes must NEVER run their persistence
/// synchronously on the UI/click thread. Writes go into an ordered LAST-WINS queue keyed by a
/// caller-chosen string: a newer value for the same key replaces the still-pending one (the queue
/// never persists a superseded intermediate), and execution is fire-and-forget on a background
/// worker task — one at a time, FIFO across distinct keys in request order.
/// <para>
/// <b>Thread-safety assumption (documented):</b> the persistence targets are MAUI
/// <see cref="Microsoft.Maui.Storage.IPreferences"/> (backed by <c>FilePreferences</c>, whose own
/// operations are lock-guarded) and the <see cref="ISettingsRepository"/> over it — both are safe
/// to call from a single background worker thread. Repository reads (<c>Get</c>) keep hitting the
/// in-memory layer on the UI thread and are cheap; only the WRITE is deferred here.
/// </para>
/// <para>
/// <b>Teardown:</b> <see cref="FlushAsync"/> drains the queue and awaits the in-flight write; the
/// app must call it from the window-closing path so a pending preference never dies with the
/// process. Failed writes are reported to <see cref="FaultSink"/>, retained as <see cref="LastFailure"/>,
/// and thrown by the next <see cref="FlushAsync"/> after the queue drains.
/// </para>
/// </summary>
public static class DeferredPreferences
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, Func<Task>> Pending = new(StringComparer.Ordinal);
    private static readonly Queue<string> Order = [];
    private static Task? _currentWrite;
    private static Task? _drainLoop;
    private static Exception? _lastFailure;
    private static bool _failurePendingSurface;

    public static Exception? LastFailure
    {
        get { lock (Gate) { return _lastFailure; } }
    }

    /// <summary>Optional fault reporter (wired by the app to <c>InteractionLogger.Fault</c>); tests leave it null.</summary>
    public static Action<NonEmptyString, Exception?>? FaultSink { get; set; }

    /// <summary>
    /// Defers one async write under <paramref name="key"/>. A pending write with the same key is
    /// REPLACED (last-wins); distinct keys keep request order. Fire-and-forget — never awaited by
    /// the click path.
    /// </summary>
    public static void Enqueue(NonEmptyString key, Func<Task> write)
    {
        ArgumentNullException.ThrowIfNull(write);
        var keyText = key.Value;

        lock (Gate)
        {
            if (!Pending.ContainsKey(keyText))
            {
                Order.Enqueue(keyText);
            }

            Pending[keyText] = write;

            _drainLoop ??= Task.Run(DrainAsync);
        }
    }

    /// <summary>Fire-and-forget synchronous-body write (preferences sets are sync calls behind the seam).</summary>
    public static void Enqueue(NonEmptyString key, Action write)
    {
        ArgumentNullException.ThrowIfNull(write);
        Enqueue(key, () =>
        {
            write();
            return Task.CompletedTask;
        });
    }

    /// <summary>Defers <see cref="ISettingsRepository.Set{T}"/> for one source; key = source + setting key, so repeated keystrokes collapse to the newest value.</summary>
    public static void Set<T>(ISettingsRepository settings, SourceId source, SettingKey key, T value)
    {
        Enqueue(NonEmptyString.From(PlainString.From($"settings:{source}:{key}")), () => settings.Set(source, key, value));
    }

    /// <summary>Defers <see cref="ISettingsRepository.SetGlobal{T}"/>; key = setting key.</summary>
    public static void SetGlobal<T>(ISettingsRepository settings, SettingKey key, T value)
    {
        Enqueue(NonEmptyString.From(PlainString.From($"settings:global:{key}")), () => settings.SetGlobal(key, value));
    }

    /// <summary>
    /// Defers one settings write THROUGH its scope, so a row that says "global" cannot be queued into
    /// a platform container by whichever call site happened to write it. Queue keys keep the two
    /// namespaces distinct, exactly as <see cref="Set{T}"/> and <see cref="SetGlobal{T}"/> already do.
    /// </summary>
    public static void SetScoped<T>(ISettingsRepository settings, SettingsScope scope, SourceId source, SettingKey key, T value)
    {
        if (scope == SettingsScope.Global)
        {
            SetGlobal(settings, key, value);
            return;
        }

        Set(settings, source, key, value);
    }

    /// <summary>
    /// Drains everything queued and awaits the in-flight write. The app teardown (window closing)
    /// MUST await this so pending preferences land before exit; the explicit Settings "Save" also
    /// calls it to honour "confirm nothing is pending".
    /// </summary>
    public static async Task FlushAsync()
    {
        while (true)
        {
            Task? inFlight;
            bool empty;
            lock (Gate)
            {
                empty = Pending.Count == 0;
                inFlight = _currentWrite;
            }

            if (empty && inFlight is null)
            {
                Exception? failure;
                lock (Gate)
                {
                    failure = _failurePendingSurface ? _lastFailure : null;
                    _failurePendingSurface = false;
                }

                if (failure is not null)
                {
                    throw new IOException("One or more deferred settings writes failed.", failure);
                }

                return;
            }

            if (inFlight is not null)
            {
                try
                {
                    await inFlight.ConfigureAwait(false);
                }
                catch
                {
                    // The drain loop retained and reported the failure; FlushAsync throws it after draining.
                }

                continue;
            }

            // Queued but not yet picked up by the drain worker — short poll (teardown path, not a frame path).
            await Task.Delay(10).ConfigureAwait(false);
        }
    }

    private static async Task DrainAsync()
    {
        while (true)
        {
            Func<Task>? work = null;
            lock (Gate)
            {
                while (Order.Count > 0)
                {
                    var key = Order.Dequeue();
                    if (Pending.TryGetValue(key, out var pending))
                    {
                        Pending.Remove(key);
                        work = pending;
                        break;
                    }
                }

                if (work is null)
                {
                    _drainLoop = null;
                    return;
                }

                _currentWrite = InvokeAsync(work);
            }

            await _currentWrite.ConfigureAwait(false);
            lock (Gate)
            {
                _currentWrite = null;
                Monitor.PulseAll(Gate);
            }
        }

#pragma warning disable S9415 // Captures instance state (_currentWrite, Gate); cannot be static.
        async Task InvokeAsync(Func<Task> write)
        {
            try
            {
                await write().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                lock (Gate)
                {
                    _lastFailure = ex;
                    _failurePendingSurface = true;
                }
                FaultSink?.Invoke(NonEmptyString.From(PlainString.From("DeferredPreferences")), ex);
            }
        }
#pragma warning restore S9415
    }
}

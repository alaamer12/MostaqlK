using System.Security.Cryptography;
using System.Text;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Admin.Security;

/// <summary>
/// Bounds administrator password guesses per remote address and normalized account.
/// </summary>
public sealed class LoginThrottle
{
    public static readonly PositiveInt DefaultPermitLimit = PositiveInt.From(PlainInt.From(5));
    public static readonly PositiveInt DefaultCapacity = PositiveInt.From(PlainInt.From(1024));
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromMinutes(5);

    private readonly object _gate = new();
    private readonly Dictionary<ThrottleKey, Entry> _entries = new();
    private readonly TimeProvider _timeProvider;
    private readonly PositiveInt _permitLimit;
    private readonly TimeSpan _window;
    private readonly PositiveInt _capacity;

    public LoginThrottle(TimeProvider timeProvider)
        : this(timeProvider, DefaultPermitLimit, DefaultWindow, DefaultCapacity)
    {
    }

    public LoginThrottle(TimeProvider timeProvider, PositiveInt permitLimit, TimeSpan window, PositiveInt capacity)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window));
        }

        _timeProvider = timeProvider;
        _permitLimit = permitLimit;
        _window = window;
        _capacity = capacity;
    }

    public PlainBool TryAcquire(PlainString? remoteIpAddress, PlainString? account, out TimeSpan retryAfter)
    {
        var key = CreateKey(remoteIpAddress?.Value, account?.Value);
        var now = _timeProvider.GetUtcNow();

        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var entry))
            {
                var elapsed = now - entry.WindowStartedAt;
                if (elapsed >= _window)
                {
                    _entries[key] = new Entry(now);
                    retryAfter = TimeSpan.Zero;
                    return PlainBool.True;
                }

                if (entry.Attempts >= _permitLimit.Value)
                {
                    retryAfter = _window - PositiveOrZero(elapsed);
                    return PlainBool.False;
                }

                entry.Attempts++;
                retryAfter = TimeSpan.Zero;
                return PlainBool.True;
            }

            if (_entries.Count >= _capacity.Value)
            {
                PruneExpired(now);
            }

            if (_entries.Count >= _capacity.Value)
            {
                // Fail closed for new keys rather than evicting an active counter under attack.
                retryAfter = _window;
                return PlainBool.False;
            }

            _entries.Add(key, new Entry(now));
            retryAfter = TimeSpan.Zero;
            return PlainBool.True;
        }
    }

    public void Reset(PlainString? remoteIpAddress, PlainString? account)
    {
        var key = CreateKey(remoteIpAddress?.Value, account?.Value);
        lock (_gate)
        {
            _entries.Remove(key);
        }
    }

    private void PruneExpired(DateTimeOffset now)
    {
        var expiredKeys = _entries
            .Where(pair => PositiveOrZero(now - pair.Value.WindowStartedAt) >= _window)
            .Select(pair => pair.Key)
            .ToArray();

        foreach (var key in expiredKeys)
        {
            _entries.Remove(key);
        }
    }

    private static TimeSpan PositiveOrZero(TimeSpan value) =>
        value < TimeSpan.Zero ? TimeSpan.Zero : value;

    private static ThrottleKey CreateKey(string? remoteIpAddress, string? account)
    {
        var remoteIp = string.IsNullOrWhiteSpace(remoteIpAddress) ? "unknown" : remoteIpAddress.Trim();
        var normalizedAccount = (account ?? string.Empty).Trim().ToUpperInvariant();
        return new ThrottleKey(Fingerprint(remoteIp), Fingerprint(normalizedAccount));
    }

    private static string Fingerprint(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    private readonly record struct ThrottleKey(string RemoteIpFingerprint, string AccountFingerprint);

    private sealed class Entry(DateTimeOffset windowStartedAt)
    {
        public DateTimeOffset WindowStartedAt { get; } = windowStartedAt;
        public int Attempts { get; set; } = 1;
    }
}

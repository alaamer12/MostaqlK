using System.Text;

namespace MostaqlK.Sources.Upwork.Persistence;

/// <summary>
/// Single-origin deterministic positive 64-bit FNV-1a owner fingerprint hash
/// for Upwork buyers. Always returns a strictly positive <see cref="long"/>
/// (<c>long.MinValue</c> and <c>0</c> fold to <c>1</c>) so the result is safe
/// for <c>OwnerId</c> (<c>PositiveLong</c>) without throwing.
/// </summary>
internal static class UpworkOwnerHash
{
    public static long Compute(string value)
    {
        var hash = 0xcbf29ce484222325UL;
        foreach (var b in Encoding.UTF8.GetBytes(value))
        {
            hash ^= b;
            hash *= 0x100000001b3UL;
        }

        var signed = unchecked((long)hash);
        if (signed == long.MinValue)
        {
            return 1L;
        }

        var positive = signed < 0 ? -signed : signed;
        return positive == 0 ? 1L : positive;
    }
}

using System.Text;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Primitives;

/// <summary>
/// Crockford Base32 identifier codec with a Mod-37 checksum, single origin for every
/// Platform API identifier that needs a URL-safe opaque wire form (project ids, page tokens'
/// inner payload, consumer-issued references). Encodes a non-negative <see cref="long"/>
/// payload into a 12-char payload plus a 1-char checksum = 13 chars canonical uppercase.
/// The checksum is wire-only and is never persisted.
///
/// Decode is forgiving per Crockford rules on the 12-char payload only: trims, uppercases
/// invariantly, strips <c>-</c>, and maps <c>i/l → 1</c> and <c>o → 0</c>. The Mod-37
/// checksum character at index 12 is only trimmed and uppercased (since <c>I</c>, <c>L</c>,
/// and <c>O</c> are valid distinct symbols in <see cref="ChecksumAlphabet"/>).
/// </summary>
public static class CrockfordBase32Id
{
    /// <summary>Crockford Base32 alphabet (32 symbols; I, L, O, U excluded).</summary>
    public const string PayloadAlphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>Base37 checksum alphabet (digits + uppercase + underscore = 37 symbols).</summary>
    public const string ChecksumAlphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ_";

    /// <summary>Payload characters emitted per identifier.</summary>
    public const int PayloadLength = 12;

    /// <summary>Total wire length: payload + checksum.</summary>
    public const int TotalLength = 13;

    /// <summary>Maximum encodable value: 60 bits (<c>2^60</c>), the capacity of 12 Base32 chars.</summary>
    public const long MaxValue = 1L << 60;

    private static readonly int[] PayloadValues = BuildValueTable(PayloadAlphabet);
    private static readonly int[] ChecksumValues = BuildValueTable(ChecksumAlphabet);

    /// <summary>
    /// Encodes <paramref name="value"/> into its canonical 13-char wire form
    /// (12 Crockford payload chars + 1 Mod-37 checksum char).
    /// </summary>
    public static string Encode(long value)
    {
        if (value < 0 || value >= MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, "Value must be in [0, 2^60).");
        }

        var payload = new char[PayloadLength];
        for (int i = PayloadLength - 1; i >= 0; i--)
        {
            payload[i] = PayloadAlphabet[(int)(value & 0x1F)];
            value >>= 5;
        }

        return new string(payload) + ChecksumAlphabet[ChecksumIndex(payload)];
    }

    /// <summary>
    /// Attempts to decode <paramref name="input"/> forgivingly (Crockford rules) and verify
    /// the Mod-37 checksum. On success <paramref name="value"/> holds the payload and the
    /// method returns <see langword="true"/>.
    /// </summary>
    public static bool TryDecode(PlainString input, out long value)
    {
        value = 0;
        string raw = Normalize(input.Value);
        if (raw.Length != TotalLength)
        {
            return false;
        }

        ulong payload = 0;
        int weighted = 0;
        for (int i = 0; i < PayloadLength; i++)
        {
            char c = raw[i];
            if (c >= PayloadValues.Length)
            {
                return false;
            }

            int digit = PayloadValues[c];
            if (digit < 0)
            {
                return false;
            }

            payload = (payload << 5) | (ulong)(uint)digit;
            weighted += (i + 1) * digit;
        }

        char checksumChar = raw[PayloadLength];
        if (checksumChar >= ChecksumValues.Length)
        {
            return false;
        }

        int checksumDigit = ChecksumValues[checksumChar];
        if (checksumDigit < 0 || checksumDigit != weighted % ChecksumAlphabet.Length)
        {
            return false;
        }

        value = (long)payload;
        return true;
    }

    /// <summary>Encodes and returns the value as a branded-safe canonical string.</summary>
    public static PlainString EncodeToPlain(long value) => PlainString.From(Encode(value));

    /// <summary>
    /// Forgiving normalization shared by decode paths: trim, invariant-uppercase, strip <c>-</c>,
    /// and map <c>i/l → 1</c>, <c>o → 0</c> on the 12-char payload only — never on the Mod-37
    /// checksum character at index 12 (<c>I</c>, <c>L</c>, and <c>O</c> are valid checksum symbols).
    /// </summary>
    private static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(input.Length);
        foreach (char c in input.Trim().ToUpperInvariant())
        {
            if (c == '-')
            {
                continue;
            }

            builder.Append(c);
        }

        if (builder.Length != TotalLength)
        {
            return builder.ToString();
        }

        for (int i = 0; i < PayloadLength; i++)
        {
            builder[i] = builder[i] switch
            {
                'I' or 'L' => '1',
                'O' => '0',
                _ => builder[i],
            };
        }

        return builder.ToString();
    }

    private static int ChecksumIndex(char[] payload)
    {
        int weighted = 0;
        for (int i = 0; i < payload.Length; i++)
        {
            weighted += (i + 1) * PayloadAlphabet.IndexOf(payload[i]);
        }

        return weighted % ChecksumAlphabet.Length;
    }

    private static int[] BuildValueTable(string alphabet)
    {
        var table = new int[128];
        Array.Fill(table, -1);
        for (int i = 0; i < alphabet.Length; i++)
        {
            table[alphabet[i]] = i;
        }

        return table;
    }
}

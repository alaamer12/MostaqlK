using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using MostaqlK.Types.Brands;
using MostaqlK.Types.Primitives;

namespace MostaqlK.Core.Notifications;

/// <summary>
/// Writes the brand-colored PNG a toast needs, from colors alone — no filesystem, no
/// <c>System.Drawing</c>, no SkiaSharp.
/// <para>
/// Why the app has to produce this at all: the toast surface color is owned by the shell, so the
/// only way a source's palette can appear on a notification is as an image the renderer loads from
/// disk. Generating it from <c>BrandTokenSet</c> rather than shipping one authored banner per site is
/// what keeps the promise the rest of this repo makes — a new platform brings its own identity data
/// and needs no shared edit and no new asset. A flat band also has no typography, so RTL text, font
/// fallback and theme contrast cannot go wrong inside it, and it survives whatever crop the shell
/// applies.
/// </para>
/// <para>
/// The output is a minimal but fully valid PNG: IHDR, one IDAT, IEND, with real CRC32 on every chunk.
/// The pixel payload goes through the BCL's own <see cref="System.IO.Compression.ZLibStream"/> rather
/// than a hand-written stored-block writer — a flat gradient compresses to a couple of hundred bytes,
/// where uncompressed scanlines made each cached hero image about 240 KB for no reason.
/// </para>
/// </summary>
public static class BrandImageEncoder
{
    /// <summary>An 8-bit sRGB color, alpha always opaque (a toast band has no reason to be translucent).</summary>
    [StructLayout(LayoutKind.Auto)]
    public readonly record struct Rgb(byte R, byte G, byte B);

    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>
    /// Writes <paramref name="rgba"/> as a valid PNG. The buffer is <c>width × height × 4</c>,
    /// row-major, non-premultiplied — the same shape <see cref="BrandImageDecoder"/> hands back, so a
    /// raster can be read, recomposed and written without an intermediate format.
    /// </summary>
    // boundary: byte[] RGBA pixel buffer and PNG output are binary payloads.
    public static byte[] EncodeRgba(PositiveInt widthPx, PositiveInt heightPx, byte[] rgba)
    {
        int w = widthPx.Value;
        int h = heightPx.Value;
        if (!IsSaneSize(w, h) || rgba.Length < w * h * 4)
        {
            return [];
        }

        var stride = 1 + (w * 4); // filter byte + RGBA per pixel
        var raw = new byte[stride * h];
        for (var y = 0; y < h; y++)
        {
            // Filter byte 0 ("none"): every band we generate is authored, not photographed, so
            // sub-pixel prediction would buy nothing and would make the writer longer than the
            // format requires.
            Array.Copy(rgba, y * (w * 4), raw, (y * stride) + 1, w * 4);
        }

        var png = new List<byte>(raw.Length / 8 + 128);
        png.AddRange([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        AddChunk(png, "IHDR", [
            (byte)(w >> 24), (byte)(w >> 16), (byte)(w >> 8), (byte)w,
            (byte)(h >> 24), (byte)(h >> 16), (byte)(h >> 8), (byte)h,
            8,   // bit depth
            6,   // color type: RGBA
            0, 0, 0, // compression, filter, interlace
        ]);
        AddChunk(png, "IDAT", ZlibCompress(raw));
        AddChunk(png, "IEND", []);
        return png.ToArray();
    }

    /// <summary>
    /// Fills an RGBA buffer with a linear ramp from <paramref name="from"/> at the top row to
    /// <paramref name="to"/> at the bottom. Shared by the hero band and the badge's background so the
    /// two pieces of one source's art always agree on the gradient.
    /// </summary>
    // boundary: byte[] RGBA pixel buffer is a binary payload.
    public static void FillVerticalRamp(byte[] rgba, PositiveInt widthPx, PositiveInt heightPx, Rgb from, Rgb to)
    {
        int w = widthPx.Value;
        int h = heightPx.Value;
        for (var y = 0; y < h; y++)
        {
            var t01 = h == 1 ? 0d : (double)y / (h - 1);
            var r = (byte)Math.Round(from.R + ((to.R - from.R) * t01));
            var g = (byte)Math.Round(from.G + ((to.G - from.G) * t01));
            var b = (byte)Math.Round(from.B + ((to.B - from.B) * t01));

            for (var x = 0; x < w; x++)
            {
                var p = ((y * w) + x) * 4;
                rgba[p] = r;
                rgba[p + 1] = g;
                rgba[p + 2] = b;
                rgba[p + 3] = 255;
            }
        }
    }

    /// <summary>
    /// The caps are deliberate: this is a toast decoration, and an unbounded size here would be an
    /// unbounded memory write on the notification path.
    /// </summary>
    private static bool IsSaneSize(int widthPx, int heightPx) =>
        widthPx > 0 && heightPx > 0 && widthPx <= 4096 && heightPx <= 4096;

    /// <summary>
    /// <c>#rgb</c>, <c>#rrggbb</c> or <c>#aarrggbb</c> → color, false when unparseable.
    /// The ARGB form is not hypothetical: <c>BrandTokenSet.BrandSoftDark</c> values carry an alpha
    /// prefix (e.g. <c>#245CA8DE</c>); it is dropped here because a toast band is opaque by design.
    /// </summary>
    public static PlainBool TryParseColorHex(HexColor hex, out Rgb color) =>
        TryParseColorHex(PlainString.From(hex.ToString()), out color);

    /// <summary>
    /// <c>#rgb</c>, <c>#rrggbb</c> or <c>#aarrggbb</c> → color, false when unparseable.
    /// </summary>
    public static PlainBool TryParseColorHex(PlainString? hex, out Rgb color)
    {
        color = default;
        if (hex is not { Value: var raw } || string.IsNullOrWhiteSpace(raw))
        {
            return PlainBool.False;
        }

        var value = raw.Trim().TrimStart('#');
        if (value.Length is 3 or 6 or 8)
        {
            // An 8-digit token is AARRGGBB in this repo's palette, 6-digit is RRGGBB, 3-digit shorthand.
            if (value.Length == 8)
            {
                value = value[2..];
            }
            else if (value.Length == 3)
            {
                value = string.Concat(value[0], value[0], value[1], value[1], value[2], value[2]);
            }

            if (byte.TryParse(value.AsSpan(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r)
                && byte.TryParse(value.AsSpan(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g)
                && byte.TryParse(value.AsSpan(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            {
                color = new Rgb(r, g, b);
                return PlainBool.True;
            }
        }

        return PlainBool.False;
    }

    /// <summary>Blend a color toward <paramref name="toward"/> by <paramref name="amount"/> in [0, 1].</summary>
    public static Rgb Mix(Rgb from, Rgb toward, UnitIntervalDouble amount)
    {
        var t = amount.Value;
        return new Rgb(
            (byte)Math.Round(from.R + ((toward.R - from.R) * t)),
            (byte)Math.Round(from.G + ((toward.G - from.G) * t)),
            (byte)Math.Round(from.B + ((toward.B - from.B) * t)));
    }

    private static void AddChunk(List<byte> png, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        length[0] = (byte)(data.Length >> 24);
        length[1] = (byte)(data.Length >> 16);
        length[2] = (byte)(data.Length >> 8);
        length[3] = (byte)data.Length;
        png.AddRange(length.ToArray());

        var typeBytes = new[] { (byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3] };
        png.AddRange(typeBytes);
        png.AddRange(data);

        var crc = Crc32(typeBytes, data);
        Span<byte> crcBytes = stackalloc byte[4];
        crcBytes[0] = (byte)(crc >> 24);
        crcBytes[1] = (byte)(crc >> 16);
        crcBytes[2] = (byte)(crc >> 8);
        crcBytes[3] = (byte)crc;
        png.AddRange(crcBytes.ToArray());
    }

    private static byte[] ZlibCompress(byte[] raw)
    {
        using var buffer = new MemoryStream(raw.Length / 8 + 128);
        using (var zlib = new ZLibStream(buffer, CompressionLevel.SmallestSize, leaveOpen: true))
        {
            zlib.Write(raw, 0, raw.Length);
        }

        // ZLibStream writes the two-byte zlib header and the Adler-32 trailer itself, which is the
        // whole reason this method is four lines instead of a hand-rolled deflate writer.
        return buffer.ToArray();
    }

    private static uint Crc32(byte[] type, byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var value in type)
        {
            crc = (crc >> 8) ^ CrcTable[(crc ^ value) & 0xFF];
        }

        foreach (var value in data)
        {
            crc = (crc >> 8) ^ CrcTable[(crc ^ value) & 0xFF];
        }

        return ~crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var value = i;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
            }

            table[i] = value;
        }

        return table;
    }
}

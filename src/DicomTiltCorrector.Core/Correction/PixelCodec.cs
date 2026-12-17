namespace DicomTiltCorrector.Core.Correction;

/// <summary>
/// Converts between DICOM stored pixel values (16-bit, little-endian, signed or unsigned) and
/// Hounsfield units, and lays an output plane out in the target orientation. Pure arithmetic,
/// no SimpleITK, so all of it is unit-tested directly.
/// </summary>
public static class PixelCodec
{
    /// <summary>HU written where the corrected volume lies outside the scanned volume, and for padding pixels: air.</summary>
    public const float BackgroundHu = -1000f;

    /// <summary>
    /// Decodes one plane of 16-bit stored values into HU: value × slope + intercept.
    /// Only the low <paramref name="bitsStored"/> bits count (any bits above are masked off),
    /// and signed values are sign-extended from bit <paramref name="bitsStored"/> − 1.
    /// A stored value equal to <paramref name="paddingValue"/> (PixelPaddingValue: outside the
    /// scanner's field of view) becomes <see cref="BackgroundHu"/>, so the resampler does not
    /// blend e.g. −3024 HU padding into the anatomy at the edge of the field of view.
    /// </summary>
    public static void DecodeToHu(ReadOnlySpan<byte> raw, Span<float> dest, bool signed, int bitsStored,
                                  double slope, double intercept, int? paddingValue = null)
    {
        if (raw.Length < dest.Length * 2)
            throw new ArgumentException($"Pixel data has {raw.Length} bytes; {dest.Length * 2} needed.", nameof(raw));
        if (bitsStored < 1 || bitsStored > 16) throw new ArgumentOutOfRangeException(nameof(bitsStored));

        int mask = bitsStored == 16 ? 0xFFFF : (1 << bitsStored) - 1;
        int signBit = 1 << (bitsStored - 1);

        for (int i = 0; i < dest.Length; i++)
        {
            int v = (raw[2 * i] | (raw[2 * i + 1] << 8)) & mask;
            if (signed && (v & signBit) != 0) v -= mask + 1;
            dest[i] = (paddingValue.HasValue && v == paddingValue.Value)
                ? BackgroundHu
                : (float)(v * slope + intercept);
        }
    }

    /// <summary>The range of stored values: e.g. −32768..32767 for signed 16-bit, 0..4095 for unsigned 12-bit.</summary>
    public static (int min, int max) StoredRange(bool signed, int bitsStored)
        => signed ? (-(1 << (bitsStored - 1)), (1 << (bitsStored - 1)) - 1) : (0, (1 << bitsStored) - 1);

    /// <summary>HU → stored value: (hu − intercept) / slope, rounded to the nearest integer and clamped to the stored range.</summary>
    public static int ToStored(double hu, double slope, double intercept, int min, int max)
    {
        double v = Math.Round((hu - intercept) / slope, MidpointRounding.AwayFromZero);
        if (double.IsNaN(v)) return Math.Clamp(0, min, max);
        if (v < min) return min;
        if (v > max) return max;
        return (int)v;
    }

    /// <summary>
    /// One output plane: HU values of the identity-oriented plane (x fastest, then y) become stored
    /// 16-bit words, mirrored left–right when <paramref name="flipX"/> (rows run toward patient right)
    /// and top–bottom when <paramref name="flipY"/> (columns run toward anterior).
    /// Signed values are written as their two's-complement 16-bit pattern.
    /// </summary>
    public static ushort[] EncodePlane(ReadOnlySpan<float> huPlane, int nx, int ny, bool flipX, bool flipY,
                                       double slope, double intercept, bool signed, int bitsStored)
    {
        if (huPlane.Length != nx * ny) throw new ArgumentException("Plane size does not match nx × ny.", nameof(huPlane));
        var (min, max) = StoredRange(signed, bitsStored);
        var words = new ushort[nx * ny];
        for (int y = 0; y < ny; y++)
        {
            int srcRow = (flipY ? ny - 1 - y : y) * nx;
            int dstRow = y * nx;
            for (int x = 0; x < nx; x++)
            {
                int srcX = flipX ? nx - 1 - x : x;
                int stored = ToStored(huPlane[srcRow + srcX], slope, intercept, min, max);
                words[dstRow + x] = signed ? unchecked((ushort)(short)stored) : (ushort)stored;
            }
        }
        return words;
    }
}

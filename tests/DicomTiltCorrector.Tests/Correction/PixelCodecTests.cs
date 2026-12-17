using DicomTiltCorrector.Core.Correction;

namespace DicomTiltCorrector.Tests.Correction;

public class PixelCodecTests
{
    static byte[] Le(params int[] values)
        => values.SelectMany(v => new[] { (byte)(v & 0xFF), (byte)((v >> 8) & 0xFF) }).ToArray();

    [Fact]
    public void DecodeToHu_Signed16()
    {
        var hu = new float[3];
        PixelCodec.DecodeToHu(Le(-1024 & 0xFFFF, 0, 1000), hu, signed: true, bitsStored: 16, slope: 1, intercept: 0);
        hu.Should().Equal(-1024f, 0f, 1000f);
    }

    [Fact]
    public void DecodeToHu_Unsigned16_LargeValuesStayPositive()
    {
        // 40000 would read as negative if decoded as signed (the web app's old decode)
        var hu = new float[2];
        PixelCodec.DecodeToHu(Le(40000, 24), hu, signed: false, bitsStored: 16, slope: 1, intercept: -1024);
        hu.Should().Equal(40000f - 1024f, -1000f);
    }

    [Fact]
    public void DecodeToHu_Signed12_SignExtendsAndMasksHighBits()
    {
        var hu = new float[2];
        // 0xF800 = 12-bit −2048 with the top 4 bits set; 0x5005 = 5 with garbage in the top bits
        PixelCodec.DecodeToHu(Le(0xF800, 0x5005), hu, signed: true, bitsStored: 12, slope: 1, intercept: 0);
        hu.Should().Equal(-2048f, 5f);
    }

    [Fact]
    public void DecodeToHu_SlopeIntercept()
    {
        var hu = new float[1];
        PixelCodec.DecodeToHu(Le(100), hu, signed: false, bitsStored: 16, slope: 0.5, intercept: -1000);
        hu[0].Should().Be(-950f);
    }

    [Fact]
    public void DecodeToHu_PaddingValue_BecomesAir()
    {
        var hu = new float[2];
        PixelCodec.DecodeToHu(Le(-2000 & 0xFFFF, 0), hu, signed: true, bitsStored: 16, slope: 1, intercept: -1024, paddingValue: -2000);
        hu.Should().Equal(PixelCodec.BackgroundHu, -1024f);
    }

    [Fact]
    public void DecodeToHu_TooFewBytes_Throws()
    {
        Action act = () => PixelCodec.DecodeToHu(new byte[3], new float[2], true, 16, 1, 0);
        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(true, 16, -32768, 32767)]
    [InlineData(false, 16, 0, 65535)]
    [InlineData(false, 12, 0, 4095)]
    [InlineData(true, 12, -2048, 2047)]
    public void StoredRange(bool signed, int bits, int min, int max)
        => PixelCodec.StoredRange(signed, bits).Should().Be((min, max));

    [Theory]
    [InlineData(-1000.0, 24)]
    [InlineData(-1023.5, 1)]       // rounds half away from zero
    [InlineData(-5000.0, 0)]       // clamped to the unsigned minimum
    [InlineData(100000.0, 4095)]   // clamped to the 12-bit maximum
    public void ToStored_RoundsAndClamps(double hu, int expected)
        => PixelCodec.ToStored(hu, 1, -1024, 0, 4095).Should().Be(expected);

    [Fact]
    public void ToStored_NaN_IsZeroClamped()
        => PixelCodec.ToStored(double.NaN, 1, 0, 10, 20).Should().Be(10);

    [Fact]
    public void EncodePlane_Flips()
    {
        // 3 × 2 plane, values = stored (slope 1, intercept 0)
        float[] plane = { 1, 2, 3,
                          4, 5, 6 };
        PixelCodec.EncodePlane(plane, 3, 2, false, false, 1, 0, false, 16).Select(w => (int)w).Should().Equal(1, 2, 3, 4, 5, 6);
        PixelCodec.EncodePlane(plane, 3, 2, true, false, 1, 0, false, 16).Select(w => (int)w).Should().Equal(3, 2, 1, 6, 5, 4);
        PixelCodec.EncodePlane(plane, 3, 2, false, true, 1, 0, false, 16).Select(w => (int)w).Should().Equal(4, 5, 6, 1, 2, 3);
        PixelCodec.EncodePlane(plane, 3, 2, true, true, 1, 0, false, 16).Select(w => (int)w).Should().Equal(6, 5, 4, 3, 2, 1);
    }

    [Fact]
    public void EncodePlane_SignedNegative_IsTwosComplement()
    {
        var words = PixelCodec.EncodePlane(new float[] { -1000 }, 1, 1, false, false, 1, 0, true, 16);
        ((short)words[0]).Should().Be(-1000);
    }
}

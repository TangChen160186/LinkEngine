using LinkEngine.Assets;
using Xunit;

namespace LinkEngine.Tests;

public class BcCodecTests
{
    private static RawImage Gradient(int w, int h)
    {
        var img = new RawImage(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4;
                img.RGBA[o] = (byte)(x * 255 / Math.Max(1, w - 1));
                img.RGBA[o + 1] = (byte)(y * 255 / Math.Max(1, h - 1));
                img.RGBA[o + 2] = (byte)(60 + ((x * 5 + y * 3) % 140));
                img.RGBA[o + 3] = 255;
            }
        return img;
    }

    private static RawImage Solid(int w, int h, byte r, byte g, byte b, byte a = 255)
    {
        var img = new RawImage(w, h);
        for (int i = 0; i < w * h; i++) { img.RGBA[i * 4] = r; img.RGBA[i * 4 + 1] = g; img.RGBA[i * 4 + 2] = b; img.RGBA[i * 4 + 3] = a; }
        return img;
    }

    [Theory]
    [InlineData(TextureCompression.BC1, 8)]
    [InlineData(TextureCompression.BC3, 16)]
    [InlineData(TextureCompression.BC5, 16)]
    public void EncodedSize_Matches_Block_Layout(TextureCompression c, int bytesPerBlock)
    {
        Assert.Equal(bytesPerBlock, BcCodec.BytesPerBlock(c));
        Assert.Equal(((17 + 3) / 4) * ((9 + 3) / 4) * bytesPerBlock, BcCodec.EncodedSize(17, 9, c));
    }

    [Fact]
    public void Bc1_RoundTrip_Gradient_Stays_Close_And_Solid_Blocks_Do_Not_Throw()
    {
        var img = Gradient(32, 32);
        var enc = BcCodec.Encode(img, TextureCompression.BC1);
        Assert.Equal(BcCodec.EncodedSize(32, 32, TextureCompression.BC1), enc.Length);
        var dec = BcCodec.Decode(enc, 32, 32, TextureCompression.BC1);
        long err = 0; int n = 0;
        for (int i = 0; i < img.RGBA.Length; i += 4)
            for (int c = 0; c < 3; c++) { err += Math.Abs(img.RGBA[i + c] - dec.RGBA[i + c]); n++; }
        Assert.True(err / (double)n < 14.0, $"average BC1 error {err / (double)n:F2} too high");
        // Uniform blocks used to overflow an array in the encoder; must encode/decode cleanly.
        var solid = Solid(16, 16, 30, 140, 220);
        var dec2 = BcCodec.Decode(BcCodec.Encode(solid, TextureCompression.BC1), 16, 16, TextureCompression.BC1);
        Assert.InRange(Math.Abs(dec2.RGBA[0] - 30), 0, 12);
        Assert.InRange(Math.Abs(dec2.RGBA[1] - 140), 0, 12);
        Assert.InRange(Math.Abs(dec2.RGBA[2] - 220), 0, 12);
    }

    [Fact]
    public void Bc3_Preserves_Alpha()
    {
        var img = new RawImage(16, 16);
        for (int i = 0; i < 16 * 16; i++) { img.RGBA[i * 4] = 200; img.RGBA[i * 4 + 1] = 120; img.RGBA[i * 4 + 2] = 60; img.RGBA[i * 4 + 3] = (byte)(i % 16 * 17); }
        var dec = BcCodec.Decode(BcCodec.Encode(img, TextureCompression.BC3), 16, 16, TextureCompression.BC3);
        Assert.InRange(Math.Abs(dec.RGBA[3] - img.RGBA[3]), 0, 24);
        Assert.InRange(Math.Abs(dec.RGBA[(15 * 16 + 15) * 4 + 3] - img.RGBA[(15 * 16 + 15) * 4 + 3]), 0, 24);
        Assert.InRange(Math.Abs(dec.RGBA[4] - 200), 0, 16);
    }

    [Fact]
    public void Bc5_Stores_Two_Channels_And_Reconstructs_Normal_Blue()
    {
        var img = Gradient(16, 16);
        var enc = BcCodec.Encode(img, TextureCompression.BC5);
        Assert.Equal(4 * 4 * 16, enc.Length); // 16x16 -> 4x4 blocks, 16 bytes each
        var dec = BcCodec.Decode(enc, 16, 16, TextureCompression.BC5);
        Assert.InRange(Math.Abs(dec.RGBA[15 * 4] - img.RGBA[15 * 4]), 0, 16);
        Assert.InRange(Math.Abs(dec.RGBA[15 * 4 + 1] - img.RGBA[15 * 4 + 1]), 0, 16);
        // Flat normal (128,128) must reconstruct to a blue-dominant normal.
        var flat = Solid(8, 8, 128, 128, 0);
        BcCodec.ReconstructNormalBlue(flat);
        Assert.InRange(flat.RGBA[2], 250, 255);
        Assert.Equal(255, flat.RGBA[3]);
        // BC5 decode leaves blue at 0 before reconstruction; NormalUnpack relies on reconstruction.
        var decFlat = BcCodec.Decode(BcCodec.Encode(Solid(8, 8, 128, 128, 0), TextureCompression.BC5), 8, 8, TextureCompression.BC5);
        Assert.InRange(decFlat.RGBA[0], 120, 136);
        Assert.InRange(decFlat.RGBA[1], 120, 136);
    }

    [Fact]
    public void None_Compression_Is_Raw_Rgba()
    {
        var img = Gradient(7, 5);
        var enc = BcCodec.Encode(img, TextureCompression.None);
        Assert.Equal(7 * 5 * 4, enc.Length);
        var dec = BcCodec.Decode(enc, 7, 5, TextureCompression.None);
        Assert.Equal(img.RGBA, dec.RGBA);
    }
}

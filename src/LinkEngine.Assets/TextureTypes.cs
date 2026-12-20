using LinkEngine.Core;

namespace LinkEngine.Assets;

public sealed class TextureMipLevel
{
    public int Width { get; set; }
    public int Height { get; set; }
    public int Offset { get; set; }
    public int Size { get; set; }
}

/// <summary>Metadata for an imported texture artifact. Pixel data lives in texture.bin next to this file.</summary>
public sealed class TextureArtifact
{
    public int Width { get; set; }
    public int Height { get; set; }
    public int SourceWidth { get; set; }
    public int SourceHeight { get; set; }
    public string Format { get; set; } = "RGBA8"; // RGBA8 | BC1 | BC3 | BC5
    public bool SRGB { get; set; }
    public TextureWrap Wrap { get; set; }
    public TextureFilter Filter { get; set; }
    public float AnisoLevel { get; set; } = 1f;
    public List<TextureMipLevel> Levels { get; set; } = new();
    public string DataFile { get; set; } = "texture.bin";
    public int DataSize { get; set; }
    public bool IsCompressed => Format != "RGBA8";
}

public sealed class ImportedTexture
{
    public TextureArtifact Meta { get; set; }
    public byte[] Data { get; set; }
    public int Width => Meta.Width;
    public int Height => Meta.Height;
}

public sealed class RawImage
{
    public int Width, Height;
    public byte[] RGBA;
    public RawImage(int w, int h, byte[] rgba = null) { Width = w; Height = h; RGBA = rgba ?? new byte[w * h * 4]; }
    public RawImage Clone() => new(Width, Height, (byte[])RGBA.Clone());
}

public static class ImageUtil
{
    public static RawImage Decode(byte[] encoded)
    {
        using var ms = new MemoryStream(encoded);
        var r = StbImageSharp.ImageResult.FromStream(ms, StbImageSharp.ColorComponents.RedGreenBlueAlpha);
        return new RawImage(r.Width, r.Height, r.Data);
    }
    public static RawImage DecodeFile(string path) => Decode(File.ReadAllBytes(path));
    public static byte[] EncodePng(RawImage img)
    {
        using var ms = new MemoryStream();
        var writer = new StbImageWriteSharp.ImageWriter();
        writer.WritePng(img.RGBA, img.Width, img.Height, StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, ms);
        return ms.ToArray();
    }
    public static void SavePng(string path, RawImage img)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var fs = File.Create(path);
        var writer = new StbImageWriteSharp.ImageWriter();
        writer.WritePng(img.RGBA, img.Width, img.Height, StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, fs);
    }
    public static byte[] EncodeJpg(RawImage img, int quality = 90)
    {
        using var ms = new MemoryStream();
        var writer = new StbImageWriteSharp.ImageWriter();
        writer.WriteJpg(img.RGBA, img.Width, img.Height, StbImageWriteSharp.ColorComponents.RedGreenBlueAlpha, ms, quality);
        return ms.ToArray();
    }

    public static RawImage Resize(RawImage src, int dstW, int dstH, bool bilinear = true)
    {
        dstW = Math.Max(1, dstW); dstH = Math.Max(1, dstH);
        var dst = new RawImage(dstW, dstH);
        if (!bilinear)
        {
            for (int y = 0; y < dstH; y++)
            {
                int sy = Math.Min(src.Height - 1, y * src.Height / dstH);
                for (int x = 0; x < dstW; x++)
                {
                    int sx = Math.Min(src.Width - 1, x * src.Width / dstW);
                    CopyPixel(src, sx, sy, dst, x, y);
                }
            }
            return dst;
        }
        for (int y = 0; y < dstH; y++)
        {
            float fy = (y + 0.5f) * src.Height / dstH - 0.5f; int y0 = (int)MathF.Floor(fy); float ty = fy - y0;
            int y1 = y0 + 1;
            for (int x = 0; x < dstW; x++)
            {
                float fx = (x + 0.5f) * src.Width / dstW - 0.5f; int x0 = (int)MathF.Floor(fx); float tx = fx - x0; int x1 = x0 + 1;
                int cx0 = Math.Clamp(x0, 0, src.Width - 1), cx1 = Math.Clamp(x1, 0, src.Width - 1);
                int cy0 = Math.Clamp(y0, 0, src.Height - 1), cy1 = Math.Clamp(y1, 0, src.Height - 1);
                int i00 = (cy0 * src.Width + cx0) * 4, i10 = (cy0 * src.Width + cx1) * 4, i01 = (cy1 * src.Width + cx0) * 4, i11 = (cy1 * src.Width + cx1) * 4;
                int di = (y * dstW + x) * 4;
                float w00 = (1 - tx) * (1 - ty), w10 = tx * (1 - ty), w01 = (1 - tx) * ty, w11 = tx * ty;
                for (int c = 0; c < 4; c++)
                    dst.RGBA[di + c] = (byte)Math.Clamp(src.RGBA[i00 + c] * w00 + src.RGBA[i10 + c] * w10 + src.RGBA[i01 + c] * w01 + src.RGBA[i11 + c] * w11 + 0.5f, 0, 255);
            }
        }
        return dst;
    }

    private static void CopyPixel(RawImage src, int sx, int sy, RawImage dst, int dx, int dy)
    {
        int si = (sy * src.Width + sx) * 4, di = (dy * dst.Width + dx) * 4;
        dst.RGBA[di] = src.RGBA[si]; dst.RGBA[di + 1] = src.RGBA[si + 1]; dst.RGBA[di + 2] = src.RGBA[si + 2]; dst.RGBA[di + 3] = src.RGBA[si + 3];
    }

    public static void FlipY(RawImage img)
    {
        int stride = img.Width * 4; var tmp = new byte[stride];
        for (int y = 0; y < img.Height / 2; y++)
        {
            int y2 = img.Height - 1 - y; int a = y * stride, b = y2 * stride;
            Array.Copy(img.RGBA, a, tmp, 0, stride); Array.Copy(img.RGBA, b, img.RGBA, a, stride); Array.Copy(tmp, 0, img.RGBA, b, stride);
        }
    }

    public static RawImage Fit(RawImage src, int size, byte[] bg = null, bool bilinear = true)
    {
        var dst = new RawImage(size, size);
        if (bg != null) { for (int i = 0; i < size * size; i++) Array.Copy(bg, 0, dst.RGBA, i * 4, Math.Min(4, bg.Length)); }
        float scale = MathF.Min((float)size / src.Width, (float)size / src.Height);
        int w = Math.Max(1, (int)MathF.Round(src.Width * scale)), h = Math.Max(1, (int)MathF.Round(src.Height * scale));
        var r = Resize(src, w, h, bilinear);
        int ox = (size - w) / 2, oy = (size - h) / 2;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int si = (y * w + x) * 4, di = ((oy + y) * size + ox + x) * 4;
                float a = r.RGBA[si + 3] / 255f;
                if (bg != null) { for (int c = 0; c < 3; c++) dst.RGBA[di + c] = (byte)(r.RGBA[si + c] * a + dst.RGBA[di + c] * (1 - a)); dst.RGBA[di + 3] = 255; }
                else Array.Copy(r.RGBA, si, dst.RGBA, di, 4);
            }
        return dst;
    }

    public static RawImage BoxMip(RawImage src, int dstW, int dstH)
    {
        var dst = new RawImage(Math.Max(1, dstW), Math.Max(1, dstH));
        for (int y = 0; y < dstH; y++)
            for (int x = 0; x < dstW; x++)
            {
                int sx0 = x * src.Width / dstW, sx1 = Math.Max(sx0 + 1, (x + 1) * src.Width / dstW);
                int sy0 = y * src.Height / dstH, sy1 = Math.Max(sy0 + 1, (y + 1) * src.Height / dstH);
                int r = 0, g = 0, b = 0, a = 0, n = 0;
                for (int sy = sy0; sy < sy1 && sy < src.Height; sy++)
                    for (int sx = sx0; sx < sx1 && sx < src.Width; sx++)
                    { int i = (sy * src.Width + sx) * 4; r += src.RGBA[i]; g += src.RGBA[i + 1]; b += src.RGBA[i + 2]; a += src.RGBA[i + 3]; n++; }
                int di = (y * dstW + x) * 4; n = Math.Max(1, n);
                dst.RGBA[di] = (byte)(r / n); dst.RGBA[di + 1] = (byte)(g / n); dst.RGBA[di + 2] = (byte)(b / n); dst.RGBA[di + 3] = (byte)(a / n);
            }
        return dst;
    }
}

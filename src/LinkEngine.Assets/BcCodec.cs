namespace LinkEngine.Assets;

/// <summary>
/// Block compression codec for Windows desktop OpenGL (S3TC BC1/BC3 and RGTC BC5).
/// Encoders are deterministic and self-contained; decoding is used for thumbnails and validation.
/// </summary>
public static class BcCodec
{
    public static int BlockCount(int w, int h) => ((w + 3) / 4) * ((h + 3) / 4);
    public static int BytesPerBlock(TextureCompression c) => c switch { TextureCompression.BC1 => 8, TextureCompression.BC3 => 16, TextureCompression.BC5 => 16, _ => 0 };
    public static int EncodedSize(int w, int h, TextureCompression c) => c == TextureCompression.None ? w * h * 4 : BlockCount(w, h) * BytesPerBlock(c);

    public static byte[] Encode(RawImage img, TextureCompression c)
    {
        if (c == TextureCompression.None) return (byte[])img.RGBA.Clone();
        int blocksX = (img.Width + 3) / 4, blocksY = (img.Height + 3) / 4;
        int bb = BytesPerBlock(c);
        var output = new byte[blocksX * blocksY * bb];
        var block = new byte[16 * 4];
        int o = 0;
        for (int by = 0; by < blocksY; by++)
            for (int bx = 0; bx < blocksX; bx++)
            {
                for (int y = 0; y < 4; y++)
                    for (int x = 0; x < 4; x++)
                    {
                        int sx = Math.Min(img.Width - 1, bx * 4 + x), sy = Math.Min(img.Height - 1, by * 4 + y);
                        int si = (sy * img.Width + sx) * 4, di = (y * 4 + x) * 4;
                        block[di] = img.RGBA[si]; block[di + 1] = img.RGBA[si + 1]; block[di + 2] = img.RGBA[si + 2]; block[di + 3] = img.RGBA[si + 3];
                    }
                switch (c)
                {
                    case TextureCompression.BC1: EncodeColorBlock(block, output.AsSpan(o, 8), true); break;
                    case TextureCompression.BC3:
                        EncodeBc4Block(block, 3, output.AsSpan(o, 8));
                        EncodeColorBlock(block, output.AsSpan(o + 8, 8), false);
                        break;
                    case TextureCompression.BC5:
                        EncodeBc4Block(block, 0, output.AsSpan(o, 8));
                        EncodeBc4Block(block, 1, output.AsSpan(o + 8, 8));
                        break;
                }
                o += bb;
            }
        return output;
    }

    /// <summary>Fills the blue channel of a two-channel (BC5) normal map from its XY components so previews and thumbnails look correct.</summary>
    public static void ReconstructNormalBlue(RawImage img)
    {
        var px = img.RGBA;
        for (int i = 0; i < px.Length; i += 4)
        {
            float nx = px[i] / 127.5f - 1f, ny = px[i + 1] / 127.5f - 1f;
            float nz = MathF.Sqrt(MathF.Max(0f, 1f - nx * nx - ny * ny));
            px[i + 2] = (byte)Math.Clamp((int)MathF.Round((nz * 0.5f + 0.5f) * 255f), 0, 255);
            px[i + 3] = 255;
        }
    }

    public static RawImage Decode(byte[] data, int w, int h, TextureCompression c)
    {
        if (c == TextureCompression.None)
        {
            var raw = new RawImage(w, h, new byte[w * h * 4]);
            Array.Copy(data, raw.RGBA, Math.Min(data.Length, raw.RGBA.Length));
            return raw;
        }
        var img = new RawImage(w, h);
        int blocksX = (w + 3) / 4, blocksY = (h + 3) / 4, bb = BytesPerBlock(c);
        var block = new byte[16 * 4];
        int o = 0;
        for (int by = 0; by < blocksY; by++)
            for (int bx = 0; bx < blocksX; bx++)
            {
                switch (c)
                {
                    case TextureCompression.BC1: DecodeColorBlock(data.AsSpan(o, 8), block, true); break;
                    case TextureCompression.BC3: DecodeColorBlock(data.AsSpan(o + 8, 8), block, false); DecodeBc4Block(data.AsSpan(o, 8), 3, block); break;
                    case TextureCompression.BC5: DecodeBc4Block(data.AsSpan(o, 8), 0, block); DecodeBc4Block(data.AsSpan(o + 8, 8), 1, block);
                        for (int i = 0; i < 16; i++) { block[i * 4 + 2] = 0; block[i * 4 + 3] = 255; } break;
                }
                for (int y = 0; y < 4; y++)
                    for (int x = 0; x < 4; x++)
                    {
                        int dx = bx * 4 + x, dy = by * 4 + y; if (dx >= w || dy >= h) continue;
                        int si = (y * 4 + x) * 4, di = (dy * w + dx) * 4;
                        img.RGBA[di] = block[si]; img.RGBA[di + 1] = block[si + 1]; img.RGBA[di + 2] = block[si + 2]; img.RGBA[di + 3] = block[si + 3];
                    }
                o += bb;
            }
        return img;
    }

    // ---------------- BC1 color block ----------------
    private static ushort Pack565(int r, int g, int b) => (ushort)(((r * 31 + 127) / 255 << 11) | ((g * 63 + 127) / 255 << 5) | ((b * 31 + 127) / 255));
    private static void Unpack565(ushort c, out int r, out int g, out int b)
    {
        int r5 = (c >> 11) & 31, g6 = (c >> 5) & 63, b5 = c & 31;
        r = (r5 << 3) | (r5 >> 2); g = (g6 << 2) | (g6 >> 4); b = (b5 << 3) | (b5 >> 2);
    }
    private static (int r, int g, int b) Unpack565Tuple(ushort c) { Unpack565(c, out var r, out var g, out var b); return (r, g, b); }

    private static void EncodeColorBlock(byte[] block, Span<byte> dst, bool allowTransparent)
    {
        bool hasTransparent = false;
        if (allowTransparent) for (int i = 0; i < 16; i++) if (block[i * 4 + 3] < 128) { hasTransparent = true; break; }
        int minR = 255, minG = 255, minB = 255, maxR = 0, maxG = 0, maxB = 0;
        int count = 0;
        for (int i = 0; i < 16; i++)
        {
            if (hasTransparent && block[i * 4 + 3] < 128) continue;
            int r = block[i * 4], g = block[i * 4 + 1], b = block[i * 4 + 2];
            minR = Math.Min(minR, r); minG = Math.Min(minG, g); minB = Math.Min(minB, b);
            maxR = Math.Max(maxR, r); maxG = Math.Max(maxG, g); maxB = Math.Max(maxB, b); count++;
        }
        // Inset the endpoint box slightly; this avoids extreme outlier colors dominating the palette.
        if (count > 2)
        {
            int ir = (maxR - minR) / 16, ig = (maxG - minG) / 16, ib = (maxB - minB) / 16;
            minR += ir; maxR -= ir; minG += ig; maxG -= ig; minB += ib; maxB -= ib;
        }
        ushort c0 = Pack565(maxR, maxG, maxB), c1 = Pack565(minR, minG, minB);
        if (hasTransparent)
        {
            if (c0 > c1) (c0, c1) = (c1, c0);
            if (c0 == c1 && c0 != 0) c0 = 0; // three-color mode requires c0 <= c1, with transparent index 3
        }
        else
        {
            if (c0 < c1) (c0, c1) = (c1, c0);
        }
        var p0 = Unpack565Tuple(c0); var p1 = Unpack565Tuple(c1);
        Span<(int r, int g, int b)> pal = stackalloc (int, int, int)[4];
        pal[0] = p0; pal[1] = p1;
        if (hasTransparent || c0 <= c1) { pal[2] = ((p0.r + p1.r + 1) / 2, (p0.g + p1.g + 1) / 2, (p0.b + p1.b + 1) / 2); pal[3] = (0, 0, 0); }
        else { pal[2] = ((2 * p0.r + p1.r + 1) / 3, (2 * p0.g + p1.g + 1) / 3, (2 * p0.b + p1.b + 1) / 3); pal[3] = ((p0.r + 2 * p1.r + 1) / 3, (p0.g + 2 * p1.g + 1) / 3, (p0.b + 2 * p1.b + 1) / 3); }
        uint indices = 0;
        for (int i = 0; i < 16; i++)
        {
            int idx;
            if (hasTransparent && block[i * 4 + 3] < 128) idx = 3;
            else
            {
                int r = block[i * 4], g = block[i * 4 + 1], b = block[i * 4 + 2];
                int best = int.MaxValue; idx = 0;
                int limit = hasTransparent ? 3 : 4;
                for (int k = 0; k < limit; k++)
                {
                    int dr = r - pal[k].r, dg = g - pal[k].g, db = b - pal[k].b; int err = dr * dr + dg * dg + db * db;
                    if (err < best) { best = err; idx = k; }
                }
            }
            indices |= (uint)idx << (2 * i);
        }
        dst[0] = (byte)(c0 & 0xFF); dst[1] = (byte)(c0 >> 8); dst[2] = (byte)(c1 & 0xFF); dst[3] = (byte)(c1 >> 8);
        dst[4] = (byte)(indices & 0xFF); dst[5] = (byte)((indices >> 8) & 0xFF); dst[6] = (byte)((indices >> 16) & 0xFF); dst[7] = (byte)((indices >> 24) & 0xFF);
    }

    private static void DecodeColorBlock(ReadOnlySpan<byte> src, byte[] block, bool allowTransparent)
    {
        ushort c0 = (ushort)(src[0] | src[1] << 8), c1 = (ushort)(src[2] | src[3] << 8);
        uint indices = (uint)(src[4] | src[5] << 8 | src[6] << 16 | src[7] << 24);
        var p0 = Unpack565Tuple(c0); var p1 = Unpack565Tuple(c1);
        Span<(int r, int g, int b, int a)> pal = stackalloc (int, int, int, int)[4];
        pal[0] = (p0.r, p0.g, p0.b, 255); pal[1] = (p1.r, p1.g, p1.b, 255);
        if (allowTransparent && c0 <= c1) { pal[2] = ((p0.r + p1.r + 1) / 2, (p0.g + p1.g + 1) / 2, (p0.b + p1.b + 1) / 2, 255); pal[3] = (0, 0, 0, 0); }
        else { pal[2] = ((2 * p0.r + p1.r + 1) / 3, (2 * p0.g + p1.g + 1) / 3, (2 * p0.b + p1.b + 1) / 3, 255); pal[3] = ((p0.r + 2 * p1.r + 1) / 3, (p0.g + 2 * p1.g + 1) / 3, (p0.b + 2 * p1.b + 1) / 3, 255); }
        for (int i = 0; i < 16; i++)
        {
            int idx = (int)((indices >> (2 * i)) & 3); var p = pal[idx];
            block[i * 4] = (byte)p.r; block[i * 4 + 1] = (byte)p.g; block[i * 4 + 2] = (byte)p.b; block[i * 4 + 3] = (byte)p.a;
        }
    }

    // ---------------- BC4 single-channel block ----------------
    private static void EncodeBc4Block(byte[] block, int channel, Span<byte> dst)
    {
        Span<int> v = stackalloc int[16];
        int mn = 255, mx = 0;
        for (int i = 0; i < 16; i++) { int x = block[i * 4 + channel]; v[i] = x; mn = Math.Min(mn, x); mx = Math.Max(mx, x); }
        if (mx == mn)
        {
            dst[0] = (byte)mx; dst[1] = (byte)mx; for (int i = 2; i < 8; i++) dst[i] = 0; return;
        }
        // 8-alpha mode: a0=max, a1=min.
        Span<int> p8 = stackalloc int[8]; p8[0] = mx; p8[1] = mn;
        for (int k = 1; k <= 6; k++) p8[k + 1] = ((7 - k) * mx + k * mn + 3) / 7;
        // 6-alpha mode: a0=min, a1=max, indices 6/7 are 0/255.
        Span<int> p6 = stackalloc int[8]; p6[0] = mn; p6[1] = mx;
        for (int k = 1; k <= 4; k++) p6[k + 1] = ((5 - k) * mn + k * mx + 2) / 5;
        p6[6] = 0; p6[7] = 255;
        long err8 = 0, err6 = 0;
        for (int i = 0; i < 16; i++) { err8 += NearestError(v[i], p8, 8); err6 += NearestError(v[i], p6, 8); }
        bool use8 = err8 <= err6;
        var pal = use8 ? p8 : p6;
        byte a0 = (byte)(use8 ? mx : mn), a1 = (byte)(use8 ? mn : mx);
        ulong bits = 0;
        for (int i = 0; i < 16; i++)
        {
            int best = int.MaxValue, idx = 0;
            for (int k = 0; k < 8; k++) { int d = v[i] - pal[k]; int err = d * d; if (err < best) { best = err; idx = k; } }
            bits |= (ulong)idx << (3 * i);
        }
        dst[0] = a0; dst[1] = a1;
        for (int i = 0; i < 6; i++) dst[2 + i] = (byte)((bits >> (8 * i)) & 0xFF);
    }

    private static long NearestError(int value, Span<int> pal, int count)
    {
        int best = int.MaxValue;
        for (int k = 0; k < count; k++) { int d = value - pal[k]; int err = d * d; if (err < best) best = err; }
        return best;
    }

    private static void DecodeBc4Block(ReadOnlySpan<byte> src, int channel, byte[] block)
    {
        int a0 = src[0], a1 = src[1];
        Span<int> pal = stackalloc int[8]; pal[0] = a0; pal[1] = a1;
        if (a0 > a1) { for (int k = 1; k <= 6; k++) pal[k + 1] = ((7 - k) * a0 + k * a1 + 3) / 7; }
        else
        {
            for (int k = 1; k <= 4; k++) pal[k + 1] = ((5 - k) * a0 + k * a1 + 2) / 5;
            pal[6] = 0; pal[7] = 255;
        }
        ulong bits = 0; for (int i = 0; i < 6; i++) bits |= (ulong)src[2 + i] << (8 * i);
        for (int i = 0; i < 16; i++) block[i * 4 + channel] = (byte)pal[(int)((bits >> (3 * i)) & 7)];
    }
}

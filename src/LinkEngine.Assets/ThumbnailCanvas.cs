using LinkEngine.Core;

namespace LinkEngine.Assets;

/// <summary>Small anti-aliased 2D software canvas used to compose 128x128 asset thumbnails without a GPU.</summary>
public sealed class ThumbnailCanvas
{
    public int Width { get; }
    public int Height { get; }
    public RawImage Image { get; }

    public ThumbnailCanvas(int width = 128, int height = 128)
    {
        Width = width; Height = height; Image = new RawImage(width, height);
    }

    public static Color4 Hex(string hex) => Color4.FromHex(hex);
    public static Color4 Mix(Color4 a, Color4 b, float t) => new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t, a.A + (b.A - a.A) * t);

    public void Blend(int x, int y, Color4 c, float coverage = 1f)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height) return;
        float a = MathUtil.Clamp01(c.A * coverage);
        if (a <= 0) return;
        int i = (y * Width + x) * 4;
        Image.RGBA[i] = (byte)(c.R * 255 * a + Image.RGBA[i] * (1 - a) + 0.5f);
        Image.RGBA[i + 1] = (byte)(c.G * 255 * a + Image.RGBA[i + 1] * (1 - a) + 0.5f);
        Image.RGBA[i + 2] = (byte)(c.B * 255 * a + Image.RGBA[i + 2] * (1 - a) + 0.5f);
        Image.RGBA[i + 3] = (byte)(255 * a + Image.RGBA[i + 3] * (1 - a) + 0.5f);
    }

    public void Fill(Color4 c) { for (int i = 0; i < Width * Height; i++) { Image.RGBA[i * 4] = (byte)(c.R * 255); Image.RGBA[i * 4 + 1] = (byte)(c.G * 255); Image.RGBA[i * 4 + 2] = (byte)(c.B * 255); Image.RGBA[i * 4 + 3] = 255; } }

    public void FillGradient(Color4 top, Color4 bottom)
    {
        for (int y = 0; y < Height; y++)
        {
            float t = Height > 1 ? y / (float)(Height - 1) : 0f; var c = Mix(top, bottom, t);
            for (int x = 0; x < Width; x++) { int i = (y * Width + x) * 4; Image.RGBA[i] = (byte)(c.R * 255); Image.RGBA[i + 1] = (byte)(c.G * 255); Image.RGBA[i + 2] = (byte)(c.B * 255); Image.RGBA[i + 3] = 255; }
        }
    }

    public void FillRadialGlow(float cx, float cy, float radius, Color4 center, float strength = 1f)
    {
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                float dx = (x + 0.5f - cx) / radius, dy = (y + 0.5f - cy) / radius; float d = MathF.Sqrt(dx * dx + dy * dy);
                if (d >= 1f) continue; float a = (1f - d) * (1f - d) * strength; Blend(x, y, center, a);
            }
    }

    private static float SdRoundBox(float px, float py, float halfW, float halfH, float radius)
    {
        float r = MathF.Min(radius, MathF.Min(halfW, halfH));
        float qx = MathF.Abs(px) - (halfW - r), qy = MathF.Abs(py) - (halfH - r);
        float ox = MathF.Max(qx, 0f), oy = MathF.Max(qy, 0f);
        return MathF.Sqrt(ox * ox + oy * oy) + MathF.Min(MathF.Max(qx, qy), 0f) - r;
    }

    public void FillRect(float x, float y, float w, float h, Color4 color, float radius = 0f, float softness = 0f)
    {
        if (w <= 0 || h <= 0) return;
        int x0 = Math.Max(0, (int)MathF.Floor(x - softness - 1)), x1 = Math.Min(Width - 1, (int)MathF.Ceiling(x + w + softness + 1));
        int y0 = Math.Max(0, (int)MathF.Floor(y - softness - 1)), y1 = Math.Min(Height - 1, (int)MathF.Ceiling(y + h + softness + 1));
        float cx = x + w * 0.5f, cy = y + h * 0.5f, hw = w * 0.5f, hh = h * 0.5f;
        for (int py = y0; py <= y1; py++)
            for (int px = x0; px <= x1; px++)
            {
                float d = SdRoundBox(px + 0.5f - cx, py + 0.5f - cy, hw, hh, radius);
                float cov = softness > 0.01f ? MathUtil.Clamp01(0.5f - (d - softness * 0.35f) / MathF.Max(softness, 0.5f)) : MathUtil.Clamp01(0.5f - d);
                if (cov > 0) Blend(px, py, color, cov);
            }
    }

    public void StrokeRect(float x, float y, float w, float h, Color4 color, float thickness = 1.5f, float radius = 0f)
    {
        int x0 = Math.Max(0, (int)MathF.Floor(x - 2)), x1 = Math.Min(Width - 1, (int)MathF.Ceiling(x + w + 2));
        int y0 = Math.Max(0, (int)MathF.Floor(y - 2)), y1 = Math.Min(Height - 1, (int)MathF.Ceiling(y + h + 2));
        float cx = x + w * 0.5f, cy = y + h * 0.5f, hw = w * 0.5f, hh = h * 0.5f;
        for (int py = y0; py <= y1; py++)
            for (int px = x0; px <= x1; px++)
            {
                float d = SdRoundBox(px + 0.5f - cx, py + 0.5f - cy, hw, hh, radius);
                float cov = MathUtil.Clamp01(thickness * 0.5f + 0.5f - MathF.Abs(d + thickness * 0.5f));
                if (cov > 0) Blend(px, py, color, cov);
            }
    }

    public void FillCircle(float cx, float cy, float r, Color4 color)
    {
        int x0 = Math.Max(0, (int)MathF.Floor(cx - r - 1)), x1 = Math.Min(Width - 1, (int)MathF.Ceiling(cx + r + 1));
        int y0 = Math.Max(0, (int)MathF.Floor(cy - r - 1)), y1 = Math.Min(Height - 1, (int)MathF.Ceiling(cy + r + 1));
        for (int py = y0; py <= y1; py++)
            for (int px = x0; px <= x1; px++)
            {
                float dx = px + 0.5f - cx, dy = py + 0.5f - cy; float cov = MathUtil.Clamp01(r + 0.5f - MathF.Sqrt(dx * dx + dy * dy));
                if (cov > 0) Blend(px, py, color, cov);
            }
    }

    public void DrawLine(float x0, float y0, float x1, float y1, Color4 color, float thickness = 1.5f)
    {
        float pad = thickness + 1.5f;
        int minx = Math.Max(0, (int)MathF.Floor(MathF.Min(x0, x1) - pad)), maxx = Math.Min(Width - 1, (int)MathF.Ceiling(MathF.Max(x0, x1) + pad));
        int miny = Math.Max(0, (int)MathF.Floor(MathF.Min(y0, y1) - pad)), maxy = Math.Min(Height - 1, (int)MathF.Ceiling(MathF.Max(y0, y1) + pad));
        float dx = x1 - x0, dy = y1 - y0; float len2 = dx * dx + dy * dy;
        for (int py = miny; py <= maxy; py++)
            for (int px = minx; px <= maxx; px++)
            {
                float fx = px + 0.5f - x0, fy = py + 0.5f - y0; float t = len2 > 1e-6f ? MathUtil.Clamp01((fx * dx + fy * dy) / len2) : 0f;
                float ex = fx - dx * t, ey = fy - dy * t; float dist = MathF.Sqrt(ex * ex + ey * ey);
                float cov = MathUtil.Clamp01(thickness * 0.5f + 0.5f - dist);
                if (cov > 0) Blend(px, py, color, cov);
            }
    }

    public void DrawPolyline(ReadOnlySpan<(float x, float y)> pts, Color4 color, float thickness = 1.5f, bool closed = false)
    {
        for (int i = 0; i + 1 < pts.Length; i++) DrawLine(pts[i].x, pts[i].y, pts[i + 1].x, pts[i + 1].y, color, thickness);
        if (closed && pts.Length > 2) DrawLine(pts[^1].x, pts[^1].y, pts[0].x, pts[0].y, color, thickness);
    }

    public void DrawBezier(float x0, float y0, float c0x, float c0y, float c1x, float c1y, float x1, float y1, Color4 color, float thickness = 1.5f, int steps = 24)
    {
        float px = x0, py = y0;
        for (int i = 1; i <= steps; i++)
        {
            float t = i / (float)steps, u = 1 - t;
            float x = u * u * u * x0 + 3 * u * u * t * c0x + 3 * u * t * t * c1x + t * t * t * x1;
            float y = u * u * u * y0 + 3 * u * u * t * c0y + 3 * u * t * t * c1y + t * t * t * y1;
            DrawLine(px, py, x, y, color, thickness); px = x; py = y;
        }
    }

    public void Blit(RawImage src, float x, float y, float w, float h, float opacity = 1f)
    {
        if (src == null) return;
        float scaleX = src.Width / w, scaleY = src.Height / h;
        for (int py = Math.Max(0, (int)MathF.Floor(y)); py < Math.Min(Height, (int)MathF.Ceiling(y + h)); py++)
            for (int px = Math.Max(0, (int)MathF.Floor(x)); px < Math.Min(Width, (int)MathF.Ceiling(x + w)); px++)
            {
                float fx = (px + 0.5f - x) * scaleX - 0.5f, fy = (py + 0.5f - y) * scaleY - 0.5f;
                int ix = (int)MathF.Round(fx), iy = (int)MathF.Round(fy); if (ix < 0 || iy < 0 || ix >= src.Width || iy >= src.Height) continue;
                int si = (iy * src.Width + ix) * 4; var c = new Color4(src.RGBA[si] / 255f, src.RGBA[si + 1] / 255f, src.RGBA[si + 2] / 255f, src.RGBA[si + 3] / 255f * opacity);
                Blend(px, py, c);
            }
    }

    public void FillPolygon(ReadOnlySpan<(float x, float y)> pts, Color4 color)
    {
        if (pts.Length < 3) return;
        float minY = float.MaxValue, maxY = float.MinValue;
        foreach (var p in pts) { minY = MathF.Min(minY, p.y); maxY = MathF.Max(maxY, p.y); }
        int y0 = Math.Max(0, (int)MathF.Floor(minY)), y1 = Math.Min(Height - 1, (int)MathF.Ceiling(maxY));
        var xs = new List<float>();
        for (int y = y0; y <= y1; y++)
        {
            float sy = y + 0.5f; xs.Clear();
            for (int i = 0; i < pts.Length; i++)
            {
                var a = pts[i]; var b = pts[(i + 1) % pts.Length];
                if ((a.y <= sy && b.y > sy) || (b.y <= sy && a.y > sy))
                    xs.Add(a.x + (sy - a.y) / (b.y - a.y) * (b.x - a.x));
            }
            xs.Sort();
            for (int k = 0; k + 1 < xs.Count; k += 2)
            {
                int xa = Math.Max(0, (int)MathF.Ceiling(xs[k] - 0.5f)), xb = Math.Min(Width - 1, (int)MathF.Floor(xs[k + 1] - 0.5f));
                for (int x = xa; x <= xb; x++) Blend(x, y, color);
            }
        }
    }

    public RawImage Downsample(int factor)
    {
        if (factor <= 1) return Image;
        int w = Width / factor, h = Height / factor; var dst = new RawImage(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int r = 0, g = 0, b = 0, a = 0, n = 0;
                for (int sy = 0; sy < factor; sy++)
                    for (int sx = 0; sx < factor; sx++)
                    {
                        int i = ((y * factor + sy) * Width + x * factor + sx) * 4; r += Image.RGBA[i]; g += Image.RGBA[i + 1]; b += Image.RGBA[i + 2]; a += Image.RGBA[i + 3]; n++;
                    }
                int di = (y * w + x) * 4; dst.RGBA[di] = (byte)(r / n); dst.RGBA[di + 1] = (byte)(g / n); dst.RGBA[di + 2] = (byte)(b / n); dst.RGBA[di + 3] = 255;
            }
        return dst;
    }
}

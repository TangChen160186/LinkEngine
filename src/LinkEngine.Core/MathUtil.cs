using System.Numerics;

namespace LinkEngine.Core;

/// <summary>Core math helpers. CPU convention: row vectors (System.Numerics); world = local * parent.</summary>
public static class MathUtil
{
    public const float Pi = MathF.PI;
    public const float TwoPi = MathF.PI * 2f;
    public const float Deg2Rad = MathF.PI / 180f;
    public const float Rad2Deg = 180f / MathF.PI;
    public const float Epsilon = 1e-6f;

    public static float Clamp(float v, float min, float max) => v < min ? min : (v > max ? max : v);
    public static float Clamp01(float v) => Clamp(v, 0f, 1f);
    public static float Lerp(float a, float b, float t) => a + (b - a) * t;
    public static float InverseLerp(float a, float b, float v) => MathF.Abs(b - a) < Epsilon ? 0f : Clamp01((v - a) / (b - a));
    public static float SmoothStep(float e0, float e1, float x) { var t = Clamp01((x - e0) / (e1 - e0)); return t * t * (3f - 2f * t); }
    public static float Remap(float v, float a0, float a1, float b0, float b1) => b0 + (b1 - b0) * InverseLerp(a0, a1, v);
    public static Vector2 Remap(Vector2 v, float a0, float a1, float b0, float b1) => new(Remap(v.X, a0, a1, b0, b1), Remap(v.Y, a0, a1, b0, b1));
    public static Vector3 Remap(Vector3 v, float a0, float a1, float b0, float b1) => new(Remap(v.X, a0, a1, b0, b1), Remap(v.Y, a0, a1, b0, b1), Remap(v.Z, a0, a1, b0, b1));
    public static float MoveTowards(float current, float target, float maxDelta) => MathF.Abs(target - current) <= maxDelta ? target : current + MathF.Sign(target - current) * maxDelta;

    public static Vector3 SafeNormalize(Vector3 v) { var l = v.Length(); return l > 1e-8f ? v / l : Vector3.UnitZ; }
    public static Vector2 SafeNormalize(Vector2 v) { var l = v.Length(); return l > 1e-8f ? v / l : Vector2.UnitX; }

    /// <summary>Compose TRS in row-vector convention: M = S * R * T.</summary>
    public static Matrix4x4 Compose(Vector3 position, Quaternion rotation, Vector3 scale)
        => Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromQuaternion(rotation) * Matrix4x4.CreateTranslation(position);

    public static void Decompose(Matrix4x4 m, out Vector3 position, out Quaternion rotation, out Vector3 scale)
    {
        if (!Matrix4x4.Decompose(m, out scale, out rotation, out position))
        {
            position = m.Translation;
            rotation = Quaternion.Identity;
            scale = new Vector3(
                new Vector3(m.M11, m.M12, m.M13).Length(),
                new Vector3(m.M21, m.M22, m.M23).Length(),
                new Vector3(m.M31, m.M32, m.M33).Length());
        }
    }

    public static Matrix4x4 Perspective(float fovYRadians, float aspect, float near, float far)
        => Matrix4x4.CreatePerspectiveFieldOfView(fovYRadians, MathF.Max(aspect, 0.0001f), near, far);

    public static Matrix4x4 Orthographic(float width, float height, float near, float far)
        => Matrix4x4.CreateOrthographic(width, height, near, far);

    public static Matrix4x4 LookAt(Vector3 eye, Vector3 target, Vector3 up)
    {
        var fwd = target - eye;
        if (fwd.LengthSquared() < 1e-10f) fwd = -Vector3.UnitZ;
        var upN = MathF.Abs(Vector3.Dot(SafeNormalize(fwd), SafeNormalize(up))) > 0.999f ? Vector3.UnitZ : up;
        return Matrix4x4.CreateLookAt(eye, eye + fwd, upN);
    }

    public static Vector3 Forward(Quaternion q) => Vector3.Transform(-Vector3.UnitZ, q);
    public static Vector3 Right(Quaternion q) => Vector3.Transform(Vector3.UnitX, q);
    public static Vector3 Up(Quaternion q) => Vector3.Transform(Vector3.UnitY, q);

    /// <summary>System.Numerics quaternion multiplication applies the right operand first. With row-vector matrices world = local * parent, so worldRot = parentRot * localRot.</summary>
    public static Quaternion ComposeRotation(Quaternion local, Quaternion parent) => Quaternion.Normalize(parent * local);
    /// <summary>Converts a world rotation to a local rotation given the parent world rotation (row-vector hierarchy).</summary>
    public static Quaternion WorldToLocalRotation(Quaternion parentWorld, Quaternion world) => Quaternion.Normalize(Quaternion.Inverse(parentWorld) * world);
    /// <summary>Composes a local rotation delta on top of a base local rotation (M(delta)*M(base)).</summary>
    public static Quaternion ApplyLocalDelta(Quaternion baseLocal, Quaternion delta) => Quaternion.Normalize(baseLocal * delta);

    public static Quaternion EulerToQuaternion(Vector3 eulerDegrees)
    {
        // Unity-style intrinsic YXZ (yaw, pitch, roll) in degrees. Row-vector composition: Y then X then Z.
        var q = Quaternion.CreateFromYawPitchRoll(eulerDegrees.Y * Deg2Rad, eulerDegrees.X * Deg2Rad, eulerDegrees.Z * Deg2Rad);
        return Quaternion.Normalize(q);
    }

    /// <summary>Extracts Unity-style YXZ (yaw=Y, pitch=X, roll=Z) Euler angles in degrees from a rotation built by CreateFromYawPitchRoll.</summary>
    public static Vector3 QuaternionToEuler(Quaternion q)
    {
        q = Quaternion.Normalize(q);
        float x = q.X, y = q.Y, z = q.Z, w = q.W;
        float pitch = MathF.Asin(Math.Clamp(2f * (w * x - y * z), -1f, 1f));
        float yaw = MathF.Atan2(2f * (w * y + x * z), 1f - 2f * (x * x + y * y));
        float roll = MathF.Atan2(2f * (w * z + x * y), 1f - 2f * (x * x + z * z));
        return new Vector3(pitch * Rad2Deg, yaw * Rad2Deg, roll * Rad2Deg);
    }

    public static uint FloatToBits(float v) => BitConverter.SingleToUInt32Bits(v);
    public static float BitsToFloat(uint v) => BitConverter.UInt32BitsToSingle(v);
    public static float Hash01(int x, int y = 0) { unchecked { uint h = (uint)x * 374761393u + (uint)y * 668265263u; h = (h ^ (h >> 13)) * 1274126177u; return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777216f; } }

    public static bool RaySphere(Vector3 origin, Vector3 dir, Vector3 center, float radius, out float t)
    {
        t = 0; var oc = origin - center; float b = Vector3.Dot(oc, dir); float c = oc.LengthSquared() - radius * radius; float h = b * b - c;
        if (h < 0) return false; h = MathF.Sqrt(h); float t0 = -b - h; if (t0 < 0) t0 = -b + h; if (t0 < 0) return false; t = t0; return true;
    }

    /// <summary>Creates a rotation that aligns +Z with the given direction (useful for spot lights / cameras).</summary>
    public static Quaternion LookRotation(Vector3 forward, Vector3 up)
    {
        forward = SafeNormalize(forward);
        var right = Vector3.Cross(up, forward);
        if (right.LengthSquared() < 1e-8f) right = Vector3.Cross(Vector3.UnitZ, forward);
        right = SafeNormalize(right);
        var realUp = Vector3.Cross(forward, right);
        // Row-vector matrices store the local axes as rows (row1 = X axis, row2 = Y axis, row3 = Z axis).
        var m = new Matrix4x4(
            right.X, right.Y, right.Z, 0,
            realUp.X, realUp.Y, realUp.Z, 0,
            forward.X, forward.Y, forward.Z, 0,
            0, 0, 0, 1);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }

    public static Matrix4x4 Transpose(in Matrix4x4 m) => Matrix4x4.Transpose(m);
    public static Quaternion Slerp(Quaternion a, Quaternion b, float t) => Quaternion.Normalize(Quaternion.Slerp(a, b, t));
    public static Color4 ToColor(Vector4 v) => new(v.X, v.Y, v.Z, v.W);
    public static Vector4 ToVector(Color4 c) => new(c.R, c.G, c.B, c.A);
}

/// <summary>Simple RGBA color struct used for serializable colors.</summary>
public struct Color4
{
    public float R, G, B, A;
    public Color4(float r, float g, float b, float a = 1f) { R = r; G = g; B = b; A = a; }
    public static Color4 White => new(1, 1, 1, 1);
    public static Color4 Black => new(0, 0, 0, 1);
    public static Color4 FromHex(string hex)
    {
        hex = hex.TrimStart('#');
        if (hex.Length == 6) hex += "FF";
        var v = uint.Parse(hex, System.Globalization.NumberStyles.HexNumber);
        return new Color4(((v >> 24) & 255) / 255f, ((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f);
    }
    public string ToHex() => $"{(int)(MathUtil.Clamp01(R) * 255):X2}{(int)(MathUtil.Clamp01(G) * 255):X2}{(int)(MathUtil.Clamp01(B) * 255):X2}";
    public Vector3 RGB => new(R, G, B);
    public Vector4 Vector4 => new(R, G, B, A);
    public Vector3 ToLinear() => new(MathF.Pow(MathF.Max(R, 0), 2.2f), MathF.Pow(MathF.Max(G, 0), 2.2f), MathF.Pow(MathF.Max(B, 0), 2.2f));
    public Color4 WithAlpha(float a) => new(R, G, B, a);
    public static Color4 operator *(Color4 c, float s) => new(c.R * s, c.G * s, c.B * s, c.A * s);
}

public struct Ray
{
    public Vector3 Origin, Direction;
    public Ray(Vector3 origin, Vector3 direction) { Origin = origin; Direction = MathUtil.SafeNormalize(direction); }
    public Vector3 At(float t) => Origin + Direction * t;
    public Vector3 PointAt(float distance) => Origin + Direction * distance;
    public Ray Transformed(Matrix4x4 m)
    {
        return new Ray(Vector3.Transform(Origin, m), Vector3.TransformNormal(Direction, m));
    }
}

public struct Bounds3
{
    public Vector3 Min, Max;
    public Bounds3(Vector3 min, Vector3 max) { Min = min; Max = max; }
    public Vector3 Center => (Min + Max) * 0.5f;
    public Vector3 Size => Max - Min;
    public Vector3 Extents => (Max - Min) * 0.5f;
    public bool IsValid => Min.X <= Max.X && Min.Y <= Max.Y && Min.Z <= Max.Z;
    public static Bounds3 Empty => new(new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));
    public void Encapsulate(Vector3 p) { Min = Vector3.Min(Min, p); Max = Vector3.Max(Max, p); }
    public void Encapsulate(Bounds3 b) { Min = Vector3.Min(Min, b.Min); Max = Vector3.Max(Max, b.Max); }
    public Bounds3 Expanded(float amount) => new(Min - new Vector3(amount), Max + new Vector3(amount));
    public Vector3[] Corners() => new[] {
        new Vector3(Min.X, Min.Y, Min.Z), new Vector3(Max.X, Min.Y, Min.Z), new Vector3(Max.X, Max.Y, Min.Z), new Vector3(Min.X, Max.Y, Min.Z),
        new Vector3(Min.X, Min.Y, Max.Z), new Vector3(Max.X, Min.Y, Max.Z), new Vector3(Max.X, Max.Y, Max.Z), new Vector3(Min.X, Max.Y, Max.Z) };
    public static Bounds3 Transform(Bounds3 b, Matrix4x4 m)
    {
        var r = Empty; foreach (var c in b.Corners()) r.Encapsulate(Vector3.Transform(c, m)); return r;
    }
    public bool IntersectRay(Vector3 origin, Vector3 dir, out float tmin)
    {
        tmin = 0f; float tmax = float.PositiveInfinity;
        for (int i = 0; i < 3; i++)
        {
            float o = i == 0 ? origin.X : (i == 1 ? origin.Y : origin.Z);
            float d = i == 0 ? dir.X : (i == 1 ? dir.Y : dir.Z);
            float mn = i == 0 ? Min.X : (i == 1 ? Min.Y : Min.Z);
            float mx = i == 0 ? Max.X : (i == 1 ? Max.Y : Max.Z);
            if (MathF.Abs(d) < 1e-8f) { if (o < mn || o > mx) return false; }
            else
            {
                float inv = 1f / d; float t1 = (mn - o) * inv, t2 = (mx - o) * inv;
                if (t1 > t2) (t1, t2) = (t2, t1);
                tmin = MathF.Max(tmin, t1); tmax = MathF.Min(tmax, t2);
                if (tmin > tmax) return false;
            }
        }
        return true;
    }
}

/// <summary>Möller–Trumbore ray/triangle intersection.</summary>
public static class Intersect
{
    public static bool RayTriangle(Vector3 orig, Vector3 dir, Vector3 v0, Vector3 v1, Vector3 v2, out float t, out float u, out float v, bool cullBackface = false)
    {
        t = u = v = 0;
        var e1 = v1 - v0; var e2 = v2 - v0; var p = Vector3.Cross(dir, e2); float det = Vector3.Dot(e1, p);
        if (cullBackface) { if (det < 1e-8f) return false; } else if (MathF.Abs(det) < 1e-8f) return false;
        float invDet = 1f / det; var tv = orig - v0; u = Vector3.Dot(tv, p) * invDet; if (u < 0 || u > 1) return false;
        var q = Vector3.Cross(tv, e1); v = Vector3.Dot(dir, q) * invDet; if (v < 0 || u + v > 1) return false;
        t = Vector3.Dot(e2, q) * invDet; return t > 1e-5f;
    }

    public static bool RayPlane(Vector3 orig, Vector3 dir, Vector3 planePoint, Vector3 planeNormal, out float t)
    {
        t = 0; float denom = Vector3.Dot(dir, planeNormal); if (MathF.Abs(denom) < 1e-7f) return false;
        t = Vector3.Dot(planePoint - orig, planeNormal) / denom; return t >= 0;
    }

    /// <summary>Closest points between two lines; returns parameters along each line.</summary>
    public static void ClosestPointsLineLine(Vector3 p1, Vector3 d1, Vector3 p2, Vector3 d2, out float t1, out float t2)
    {
        var r = p1 - p2; float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r), c = Vector3.Dot(d1, r), b = Vector3.Dot(d1, d2);
        float denom = a * e - b * b; if (MathF.Abs(denom) < 1e-8f) { t1 = 0; t2 = f / MathF.Max(e, 1e-8f); return; }
        t1 = (b * f - c * e) / denom; t2 = (a * f - b * c) / denom;
    }
}

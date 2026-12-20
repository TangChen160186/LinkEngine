using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;

namespace LinkEngine.Rendering;

public sealed class RenderCameraInfo
{
    public Vector3 Position { get; set; }
    public Matrix4x4 View { get; set; } = Matrix4x4.Identity;
    public Matrix4x4 Projection { get; set; } = Matrix4x4.Identity;
    public float Near { get; set; } = 0.1f;
    public float Far { get; set; } = 500f;
    public float FieldOfView { get; set; } = 60f;
    public string Name { get; set; } = "";
    public Vector3 ForwardWorld { get { Matrix4x4.Invert(View, out var inv); return MathUtil.SafeNormalize(Vector3.TransformNormal(-Vector3.UnitZ, inv)); } }

    /// <summary>World-space picking ray from top-left-origin viewport pixels.</summary>
    public Ray ScreenPointToRay(Vector2 screen, float viewportWidth, float viewportHeight)
    {
        float ndcX = screen.X / MathF.Max(1f, viewportWidth) * 2f - 1f;
        float ndcY = 1f - screen.Y / MathF.Max(1f, viewportHeight) * 2f;
        if (!Matrix4x4.Invert(View * Projection, out var invVP)) return new Ray(Position, ForwardWorld);
        var near4 = Vector4.Transform(new Vector4(ndcX, ndcY, 0f, 1f), invVP); near4 /= near4.W;
        var far4 = Vector4.Transform(new Vector4(ndcX, ndcY, 1f, 1f), invVP); far4 /= far4.W;
        var near = new Vector3(near4.X, near4.Y, near4.Z); var far = new Vector3(far4.X, far4.Y, far4.Z);
        return new Ray(near, far - near);
    }

    /// <summary>Projects a world point into top-left-origin viewport pixels.</summary>
    public bool WorldToViewport(Vector3 world, float viewportWidth, float viewportHeight, out Vector2 screen, out float ndcDepth)
    {
        screen = default; ndcDepth = 0;
        var clip = Vector4.Transform(new Vector4(world, 1f), View * Projection);
        if (clip.W <= 0.0001f) return false;
        float x = clip.X / clip.W, y = clip.Y / clip.W, z = clip.Z / clip.W;
        screen = new Vector2((x * 0.5f + 0.5f) * viewportWidth, (1f - (y * 0.5f + 0.5f)) * viewportHeight);
        ndcDepth = z; return true;
    }

    public static RenderCameraInfo FromPositionRotation(Vector3 position, Quaternion rotation, float fovDegrees, float aspect, float near, float far, string name = "Camera")
    {
        var forward = Vector3.Transform(-Vector3.UnitZ, rotation); var up = Vector3.Transform(Vector3.UnitY, rotation);
        if (MathF.Abs(Vector3.Dot(forward, Vector3.Normalize(up))) > 0.999f) up = Vector3.Cross(forward, Vector3.UnitX);
        return new RenderCameraInfo
        {
            Position = position, View = Matrix4x4.CreateLookAt(position, position + forward, up),
            Projection = MathUtil.Perspective(fovDegrees * MathUtil.Deg2Rad, aspect, near, far), Near = near, Far = far, FieldOfView = fovDegrees, Name = name
        };
    }
}

public enum RenderLightKind { Directional, Point, Spot }

/// <summary>Scene-agnostic light instance consumed by the renderer (no dependency on the Scene layer).</summary>
public sealed class RenderLightInstance
{
    public RenderLightKind Kind { get; set; }
    public Vector3 Position { get; set; }
    public Vector3 Direction { get; set; } = -Vector3.UnitZ;
    public Vector3 Color { get; set; } = Vector3.One;
    public float Intensity { get; set; } = 1f;
    public float Range { get; set; } = 8f;
    public float SpotAngle { get; set; } = 45f;
    public float InnerSpotAngle { get; set; } = 25f;
    public bool CastShadows { get; set; } = true;
}

/// <summary>Scene-agnostic renderable instance: mesh reference, overrides, transform and optional skinning palette.</summary>
public sealed class RenderableInstance
{
    public bool IsBuiltin { get; set; }
    public BuiltinMesh BuiltinMesh { get; set; }
    public string ModelGuid { get; set; } = "";
    public int MeshIndex { get; set; }
    public AssetRef[] MaterialOverrides { get; set; } = Array.Empty<AssetRef>();
    public Matrix4x4 ModelMatrix { get; set; } = Matrix4x4.Identity;
    public bool CastShadows { get; set; } = true;
    public bool Skinned { get; set; }
    /// <summary>Skinning palette in model space (row-vector matrices). Referenced directly from the animator pose.</summary>
    public Matrix4x4[] SkinMatrices { get; set; }
}

/// <summary>Flat render-world snapshot extracted from a scene or authored procedurally for tests/tools.</summary>
public sealed class RenderSceneSnapshot
{
    public List<RenderableInstance> Renderables { get; } = new();
    public List<RenderLightInstance> Lights { get; } = new();
    public RenderCameraInfo Camera { get; set; }
    public void Clear() { Renderables.Clear(); Lights.Clear(); Camera = null; }
}

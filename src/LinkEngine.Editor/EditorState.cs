using System.Numerics;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Rendering;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using LinkEngine.UI.Paper;
using LScene = LinkEngine.Scene.Scene;

namespace LinkEngine.Editor;

public enum TransformTool { View, Move, Rotate, Scale, Transform }
public enum PlayState { Stopped, Playing, Paused }

/// <summary>Free-flying editor scene camera (right mouse look + WASD, Alt+LMB orbit, wheel zoom).</summary>
public sealed class SceneViewCamera
{
    public Vector3 Position { get; set; } = new(4.2f, 2.9f, 6.6f);
    public float YawDegrees { get; set; } = 0.58f * MathUtil.Rad2Deg;
    public float PitchDegrees { get; set; } = -14f;
    public float FieldOfView { get; set; } = 48f;
    public float Near { get; set; } = 0.05f;
    public float Far { get; set; } = 1200f;
    public Vector3 FocusPoint { get; set; } = new(0, 1.0f, 0.4f);
    public float FocusDistance { get; set; } = 8f;

    public Vector3 Forward
    {
        get
        {
            float y = YawDegrees * MathUtil.Deg2Rad, p = PitchDegrees * MathUtil.Deg2Rad;
            return new Vector3(-MathF.Sin(y) * MathF.Cos(p), MathF.Sin(p), -MathF.Cos(y) * MathF.Cos(p));
        }
    }
    public Vector3 Right { get { float y = YawDegrees * MathUtil.Deg2Rad; return new Vector3(MathF.Cos(y), 0, -MathF.Sin(y)); } }
    public Vector3 Up => MathUtil.SafeNormalize(Vector3.Cross(Forward, Right)) * -1f;

    public Quaternion GetRotation()
    {
        // Look rotation aligning -Z with Forward, computed via LookRotation(-forward) then keeping our yaw/pitch convention.
        var m = Matrix4x4.CreateFromYawPitchRoll(YawDegrees * MathUtil.Deg2Rad, PitchDegrees * MathUtil.Deg2Rad, 0f);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(m));
    }

    public RenderCameraInfo ToInfo(float aspect) => RenderCameraInfo.FromPositionRotation(Position, GetRotation(), FieldOfView, MathF.Max(0.01f, aspect), Near, Far, "Scene Camera");

    /// <summary>Aligns the scene-view camera with a scene camera (position, look direction and vertical FOV).</summary>
    public void AlignWith(Vector3 position, Vector3 forward, float fovDeg, float focusDistance = 8f)
    {
        Position = position;
        if (forward.LengthSquared() < 1e-8f) return;
        forward = Vector3.Normalize(forward);
        PitchDegrees = MathF.Asin(Math.Clamp(forward.Y, -1f, 1f)) * MathUtil.Rad2Deg;
        YawDegrees = MathF.Atan2(-forward.X, -forward.Z) * MathUtil.Rad2Deg;
        FieldOfView = fovDeg > 1f ? fovDeg : 48f;
        FocusDistance = focusDistance; FocusPoint = position + forward * focusDistance;
    }

    public void LookAt(Vector3 from, Vector3 target)
    {
        Position = from; var d = target - from;
        if (d.LengthSquared() < 1e-8f) return;
        d = Vector3.Normalize(d);
        PitchDegrees = MathF.Asin(Math.Clamp(d.Y, -1f, 1f)) * MathUtil.Rad2Deg;
        YawDegrees = MathF.Atan2(-d.X, -d.Z) * MathUtil.Rad2Deg;
        FocusPoint = target; FocusDistance = (target - from).Length();
    }

    public void FocusBounds(Bounds3 bounds)
    {
        float radius = MathF.Max(0.5f, bounds.Extents.Length());
        float dist = radius / MathF.Sin(FieldOfView * 0.5f * MathUtil.Deg2Rad) * 1.15f;
        var dir = Forward; // keep orientation
        LookAt(bounds.Center - dir * dist, bounds.Center);
    }
}

/// <summary>Shared editor session state: open scene, selection, theme, rendering settings, play mode and cached render results.</summary>
public sealed class EditorState
{
    public string ProjectRoot { get; set; } = "";
    public AssetDatabase Db { get; set; }
    /// <summary>Paper theme derived from <see cref="StyleConfig"/>; applied to the editor PaperUi every frame.</summary>
    public PaperTheme PaperTheme { get; set; }
    public EditorStyleConfig StyleConfig { get; set; } = new();
    public RenderSettings RenderSettings { get; set; } = new();
    private TagManager _tags;
    /// <summary>Project-wide tag and layer registry (ProjectSettings/TagManager.json), created on first use.</summary>
    public TagManager Tags => _tags ??= new TagManager(ProjectRoot);
    public LScene Scene { get; set; }
    public string ScenePath { get; set; } = "";
    public List<GameObject> Selection { get; } = new();
    public List<int> SelectionHistory { get; } = new();
    private AssetRef _selectedAsset;
    /// <summary>Asset shown in the Inspector (set by selecting an asset in the Project panel or by "Inspect").</summary>
    public AssetRef SelectedAsset { get => _selectedAsset; set { _selectedAsset = value; LocatedAsset = AssetRef.None; } }
    /// <summary>Asset pinged by a locate (double-click in an Inspector field): highlighted in the Project panel only —
    /// it never switches the Inspector, which keeps showing whatever was selected before.</summary>
    public AssetRef LocatedAsset { get; set; }
    public bool HasLocatedAsset => !LocatedAsset.IsEmpty;
    /// <summary>Paper-native dock workspace: docked leaves, tabs, floating windows and the five-way drop guide.</summary>
    public PaperDockWorkspace PaperWorkspace { get; } = new();
    public RuntimeWorld Runtime { get; set; }
    public PlayState PlayState { get; set; } = PlayState.Stopped;
    public TransformTool Tool { get; set; } = TransformTool.Move;
    public bool LocalSpace { get; set; }
    // Unity-style incremental snapping for the transform gizmo (toolbar toggle, Y-independent)
    public bool SnapEnabled { get; set; }
    public float MoveSnap { get; set; } = 0.25f;
    public float RotateSnap { get; set; } = 15f;
    public float ScaleSnap { get; set; } = 0.1f;
    public SceneViewCamera SceneCamera { get; } = new();

    public RectF SceneViewRect, GameViewRect;
    public bool SceneViewVisible, GameViewVisible, SceneViewActiveTab, GameViewActiveTab;
    public RenderResult SceneResult, GameResult;
    public int DrawCalls => SceneResult?.Stats?.DrawCalls ?? 0;
    public string StatusMessage { get; private set; } = "Ready";
    public DateTime StatusTime { get; private set; } = DateTime.Now;
    public string ActiveGraphAsset { get; set; } = ""; // controller or shader graph guid currently shown in topology panels
    public Func<GameObject, RectF> RequestFocusCallback; // set by scene panel to focus bounds
    public Action<string> OpenSceneRequested;
    public Action<string> OpenAssetRequested;
    public Action<string> LocateAssetRequested;
    public Action<GameObject> FocusObjectRequested;
    public Action PlayToggleRequested, PlayPauseRequested, PlayStepRequested, PlayStopRequested;
    public Action OpenPreferencesRequested;

    public GameObject SelectedObject => Selection.Count > 0 ? Selection[^1] : null;
    public bool IsPlaying => PlayState != PlayState.Stopped;
    public string SettingsDir => Path.Combine(ProjectRoot, "ProjectSettings");

    public void Hint(string message) { StatusMessage = message; StatusTime = DateTime.Now; }

    // ---------------- selection
    public void SelectSingle(GameObject go)
    {
        LocatedAsset = AssetRef.None;
        Selection.Clear(); if (go != null) { Selection.Add(go); SelectionHistory.Remove(go.InstanceId); SelectionHistory.Add(go.InstanceId); }
    }
    public void ToggleSelect(GameObject go)
    {
        if (go == null) return;
        LocatedAsset = AssetRef.None;
        if (Selection.Contains(go)) Selection.Remove(go); else { Selection.Add(go); SelectionHistory.Remove(go.InstanceId); SelectionHistory.Add(go.InstanceId); }
    }
    public void SelectRange(GameObject go, IList<GameObject> orderedRows)
    {
        if (go == null) return;
        var anchor = SelectedObject; if (anchor == null || orderedRows == null) { SelectSingle(go); return; }
        int a = orderedRows.IndexOf(anchor), b = orderedRows.IndexOf(go); if (a < 0 || b < 0) { SelectSingle(go); return; }
        LocatedAsset = AssetRef.None;
        Selection.Clear(); int lo = Math.Min(a, b), hi = Math.Max(a, b); for (int i = lo; i <= hi; i++) Selection.Add(orderedRows[i]);
    }
    public void ClearSelection() { LocatedAsset = AssetRef.None; Selection.Clear(); }
    public void PruneSelection() { Selection.RemoveAll(g => g == null || g.Scene != Scene); SelectionHistory.RemoveAll(id => Scene == null || Scene.FindByInstanceId(id) == null); }

    // ---------------- style / settings persistence
    public void LoadSettings()
    {
        string stylePath = Path.Combine(SettingsDir, "EditorStyle.json"), renderPath = Path.Combine(SettingsDir, "RenderSettings.json");
        bool firstRun = false;
        try { if (File.Exists(stylePath)) StyleConfig = JsonUtil.LoadFile<EditorStyleConfig>(stylePath); else { StyleConfig = new EditorStyleConfig(); firstRun = true; } } catch { StyleConfig = new EditorStyleConfig(); }
        try { if (File.Exists(renderPath)) RenderSettings = JsonUtil.LoadFile<RenderSettings>(renderPath); else { RenderSettings = new RenderSettings(); firstRun = true; } } catch { RenderSettings = new RenderSettings(); }
        PaperTheme = EditorPaperTheme.Create(StyleConfig);
        _ = Tags; // materialize the tag/layer registry on open
        if (RenderSettings.Quality == RenderQualityPreset.High && RenderSettings.ShadowResolution == 2048 && RenderSettings.TileSize == 16) RenderSettings.ApplyPreset(RenderQualityPreset.High);
        // Materialize project settings on first open so the standalone player and later sessions share the same configuration.
        if (firstRun)
        {
            try { Directory.CreateDirectory(SettingsDir); JsonUtil.SaveFile(stylePath, StyleConfig); JsonUtil.SaveFile(renderPath, RenderSettings); } catch { }
        }
    }
    public void ApplyStyleConfig(EditorStyleConfig cfg)
    {
        StyleConfig = cfg ?? new EditorStyleConfig(); PaperTheme = EditorPaperTheme.Create(StyleConfig);
        try { Directory.CreateDirectory(SettingsDir); JsonUtil.SaveFile(Path.Combine(SettingsDir, "EditorStyle.json"), StyleConfig); } catch { }
    }
    public void SaveRenderSettings()
    {
        try { Directory.CreateDirectory(SettingsDir); JsonUtil.SaveFile(Path.Combine(SettingsDir, "RenderSettings.json"), RenderSettings); } catch { }
    }

    public string GetSelectionTitle()
    {
        if (!SelectedAsset.IsEmpty && Db?.GetInfo(SelectedAsset) != null) { var info = Db.GetInfo(SelectedAsset); return info.DisplayName + " (" + info.Type + ")"; }
        if (Selection.Count == 0) return "Nothing selected";
        if (Selection.Count == 1) return SelectedObject?.Name ?? "None";
        return $"{Selection.Count} objects selected";
    }
}

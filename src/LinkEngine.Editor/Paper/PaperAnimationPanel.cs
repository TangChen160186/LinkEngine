using Color4 = LinkEngine.UI.Core.UiColor;
using System.Numerics;
using LinkEngine.Animation;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using LinkEngine.UI.Core;
using LinkEngine.UI.Paper;

namespace LinkEngine.Editor;

/// <summary>
/// Paper Unity-style Animation window: preview/record/transport toolbar, clip selector + timecode ruler, animated
/// property list with per-track enable/remove/Add Property, Dope Sheet / Curves timeline and overlays for the clip menu,
/// clip settings, keyframe editor and Add Property browser. The timeline canvas paints/polls raw input in a Draw
/// callback while toolbar, rows, tabs and overlays are regular Paper elements.
/// </summary>
public sealed class PaperAnimationPanel
{
    private readonly EditorApplication _app;
    public AssetRef CurrentClip { get; private set; }
    private AnimationClipData _clip;
    private bool _dirty; private double _dirtyTime;
    private bool _playing; private float _time;
    private bool _preview = true;
    private bool _record;
    private string _previewTargetName = "";
    private readonly Dictionary<(string Path, AnimPropertyKind Kind), AnimValue> _defaults = new();

    // ---------------- view state
    private int _viewMode; // 0 = Dope Sheet, 1 = Curves
    private float _sheetScroll; private float _contentH = 300f;

    // ---------------- selection
    private sealed class KeySelection { public int Track; public object Key; }
    private readonly List<KeySelection> _keySelection = new();
    private int _selectedTrack = -1;

    // ---------------- dope sheet drag / box select
    private bool _draggingKeys; private float _dragStartRawTime; private int _dragLastDeltaFrames; private bool _dragMoved;
    private readonly Dictionary<object, float> _dragOrig = new();
    private int _dragClickedTrack = -1; private object _dragClickedKey;
    private bool _boxSelecting; private Vector2 _boxStart, _boxCur; private bool _boxMoved, _boxAdditive;
    private bool _scrubbing;

    // ---------------- curves drag
    private bool _curveDragging; private object _curveDragKey; private int _curveDragTrack = -1; private int _curveDragComp;
    private bool _curveRangeFrozen; private float _curveRangeMin, _curveRangeMax;

    // ---------------- record snapshot
    private struct TransformSnapshot { public Vector3 Position; public Quaternion Rotation; public Vector3 Scale; }
    private readonly Dictionary<Transform, TransformSnapshot> _seen = new();
    private GameObject _seenRoot;

    // ---------------- overlays / pending actions
    private string _addPropSearch = ""; private float _addPropScroll;
    private float _clipMenuScroll;
    private int _keyPopupTrack = -1; private object _keyPopupKey;
    private AssetRef _pendingOpenClip = AssetRef.None;
    private RectF _rect;
    private bool _clipMenuOpen; private float _clipMenuX, _clipMenuY, _clipMenuW;
    private float _clipDropdownX, _clipDropdownY;
    private bool _clipSettingsOpen; private float _clipSettingsX, _clipSettingsY;
    private bool _keyPopupOpen; private float _keyPopupX, _keyPopupY;
    private bool _addPropOpen; private float _addPropX, _addPropY;

    private const float Row1H = 32f, Row2H = 28f, TabsH = 26f, RowH = 26f, TopPad = 6f;

    public PaperAnimationPanel(EditorApplication app) { _app = app; }

    /// <summary>True while Record mode is armed (transform edits under the preview target are auto-keyed).</summary>
    public bool IsRecording => _record;
    /// <summary>Current playhead time in seconds (frame-snapped when scrubbed).</summary>
    public float PlayheadTime => _time;
    public bool IsPlayingPreview => _playing;
    public bool IsPreviewEnabled => _preview;
    public bool IsCurvesView => _viewMode == 1;
    public int SelectedKeyCount => _keySelection.Count;
    public int SelectedTrackIndex => _selectedTrack;

    // ================================================================ open / save
    public void OpenFirstAvailable()
    {
        var a = _app.Db.MainAssets.FirstOrDefault(x => x.Type == AssetType.AnimationClip && x.Name.Equals("PropAnim", StringComparison.OrdinalIgnoreCase))
             ?? _app.Db.MainAssets.FirstOrDefault(x => x.Type == AssetType.AnimationClip);
        if (a != null) OpenClip(new AssetRef(a.Guid));
    }

    public void OpenClip(AssetRef r)
    {
        if (r.IsEmpty) return;
        if (_dirty && !CurrentClip.IsEmpty) Save();
        var clip = _app.Db.LoadClip(r); if (clip == null) { _app.State.Hint("Failed to load animation clip"); return; }
        CurrentClip = r; _clip = clip; _dirty = false; _playing = false; _time = 0f;
        _selectedTrack = -1; _keySelection.Clear(); _draggingKeys = false; _dragOrig.Clear(); _dragClickedKey = null; _scrubbing = false;
        _boxSelecting = false; _boxMoved = false; _curveDragging = false; _curveRangeFrozen = false; _curveDragKey = null;
        _record = false; _seen.Clear(); _seenRoot = null;
        _viewMode = 0; _sheetScroll = 0f; _addPropSearch = ""; _addPropScroll = 0f; _clipMenuScroll = 0f;
        _keyPopupTrack = -1; _keyPopupKey = null; _pendingOpenClip = AssetRef.None;
        _clipMenuOpen = false; _clipSettingsOpen = false; _keyPopupOpen = false; _addPropOpen = false;
        AutoPickTarget(); RefreshDefaults();
        var ws = _app.State.PaperWorkspace;
        ws.OpenPanel("animation", "center"); ws.ActivatePanel("animation");
        _app.State.Hint($"Opened animation clip '{clip.Name}'");
    }

    /// <summary>Switches between the Dope Sheet (false) and Curves (true) bottom tabs (demo / automation helper).</summary>
    public void SetCurvesView(bool curves) { _viewMode = curves ? 1 : 0; }

    /// <summary>Demo helper: select a track/key and place the playhead.</summary>
    public void SetPreviewState(int track, int key, float time)
    {
        _selectedTrack = _clip != null && track >= 0 && track < _clip.Tracks.Count ? track : -1;
        _keySelection.Clear();
        if (_selectedTrack >= 0 && key >= 0 && key < AnimationClipEditOps.KeyCount(_clip.Tracks[_selectedTrack]))
        {
            var kr = AnimationClipEditOps.KeyRef(_clip.Tracks[_selectedTrack], key);
            if (kr != null) _keySelection.Add(new KeySelection { Track = _selectedTrack, Key = kr });
        }
        _time = _clip != null ? AnimationClipEditOps.ClampTime(_clip, time) : 0f;
        _playing = false; _draggingKeys = false; _boxSelecting = false; _curveDragging = false; _curveRangeFrozen = false;
    }

    private void MarkDirty() { _dirty = true; _dirtyTime = EngineTime.TotalTime; }

    private void Save()
    {
        if (_clip == null || CurrentClip.IsEmpty) return;
        if (string.IsNullOrWhiteSpace(_clip.Name)) _clip.Name = "Animation";
        _app.Db.SaveAnimationClip(CurrentClip.Guid, _clip);
        _dirty = false;
        RebuildDependentPreviews();
    }

    /// <summary>Rebuilds edit-mode Animator previews whose controller plays this clip (their track maps may be stale after edits).</summary>
    private void RebuildDependentPreviews()
    {
        _seen.Clear(); _seenRoot = null;
        var st = _app.State; if (st.Scene == null || st.IsPlaying) return;
        var guid = CurrentClip.Guid; bool any = false;
        foreach (var go in st.Scene.AllObjects())
        {
            var ac = go.GetComponent<AnimatorComponent>(); if (ac == null || ac.PreviewRuntime == null) continue;
            var ctrl = _app.Db.LoadController(ac.ControllerRef); if (ctrl == null) continue;
            if (ctrl.Layers.SelectMany(l => l.States).Any(s => AssetRef.Parse(s.Clip).Guid.Equals(guid, StringComparison.OrdinalIgnoreCase))) { ac.PreviewRuntime = null; any = true; }
        }
        if (!any) return;
        ApplyDefaults();
        RuntimeWorld.EnsurePreviewAnimators(st.Scene, _app.Db);
    }

    private void AutoPickTarget()
    {
        _previewTargetName = "";
        var scene = _app.State.Scene; if (scene == null) return;
        var guid = CurrentClip.Guid;
        foreach (var go in scene.AllObjects())
        {
            var ac = go.GetComponent<AnimatorComponent>(); if (ac == null) continue;
            var ctrl = _app.Db.LoadController(ac.ControllerRef); if (ctrl == null) continue;
            if (ctrl.Layers.SelectMany(l => l.States).Any(s => AssetRef.Parse(s.Clip).Guid.Equals(guid, StringComparison.OrdinalIgnoreCase))) { _previewTargetName = go.Name; return; }
        }
        var sel = _app.State.SelectedObject;
        if (sel != null) _previewTargetName = sel.Name;
        else if (scene.RootObjects.Count > 0) _previewTargetName = scene.RootObjects[0].Name;
    }

    private GameObject ResolvePreviewRoot() => string.IsNullOrEmpty(_previewTargetName) ? null : _app.State.Scene?.FindByName(_previewTargetName);

    /// <summary>Row crosshair button: use the currently selected scene object as preview target (Unity animates the selection).</summary>
    private void SetTargetFromSelection()
    {
        var sel = _app.State.SelectedObject;
        if (sel == null) { _app.State.Hint("Select an object in the Hierarchy or Scene view first"); return; }
        _previewTargetName = sel.Name;
        RefreshDefaults(); _seen.Clear(); _seenRoot = null;
        _app.State.Hint($"Animation preview target: {sel.Name}");
    }

    /// <summary>
    /// True when the edit-mode Animator preview of <paramref name="animatorGo"/> must stay dormant because the Animation
    /// panel is driving the same hierarchy itself (its own preview / recording owns these Transforms).
    /// </summary>
    public bool SuppressesAnimatorPreview(GameObject animatorGo)
    {
        if (!_preview || _clip == null || animatorGo == null) return false;
        if (_app.State.IsPlaying) return false;
        if (!_app.State.PaperWorkspace.IsPanelOpen("animation")) return false;
        var root = ResolvePreviewRoot(); if (root == null) return false;
        return animatorGo == root || animatorGo.IsDescendantOf(root) || root.IsDescendantOf(animatorGo);
    }

    private static AnimValue DefaultFallback(AnimPropertyKind kind) => kind switch
    {
        AnimPropertyKind.LocalRotation => new AnimValue { Rotation = Quaternion.Identity },
        AnimPropertyKind.LocalScale => new AnimValue { Vector = Vector3.One },
        _ => new AnimValue { Vector = Vector3.Zero }
    };

    private void RefreshDefaults()
    {
        _defaults.Clear();
        if (_clip == null) return;
        var root = ResolvePreviewRoot();
        foreach (var tr in _clip.Tracks)
        {
            var kind = AnimationClipEditOps.KindOf(tr); if (kind == null) continue;
            var xf = root?.FindTransformByPath(tr.Path ?? "");
            _defaults[(tr.Path ?? "", kind.Value)] = xf == null ? DefaultFallback(kind.Value) : kind.Value switch
            {
                AnimPropertyKind.LocalRotation => new AnimValue { Rotation = xf.LocalRotation },
                AnimPropertyKind.LocalScale => new AnimValue { Vector = xf.LocalScale },
                _ => new AnimValue { Vector = xf.LocalPosition }
            };
        }
    }

    private AnimValue DefaultOf(AnimPropertyTrackData track)
    {
        var kind = AnimationClipEditOps.KindOf(track) ?? AnimPropertyKind.LocalPosition;
        return _defaults.TryGetValue((track.Path ?? "", kind), out var d) ? d : DefaultFallback(kind);
    }

    private void ApplyDefaults()
    {
        _seen.Clear(); _seenRoot = null;
        if (_clip == null) return;
        var root = ResolvePreviewRoot(); if (root == null) return;
        foreach (var tr in _clip.Tracks)
        {
            var kind = AnimationClipEditOps.KindOf(tr); if (kind == null) continue;
            var xf = root.FindTransformByPath(tr.Path ?? ""); if (xf == null) continue;
            var def = DefaultOf(tr);
            WriteTransform(xf, kind.Value, def);
        }
    }

    private static void WriteTransform(Transform xf, AnimPropertyKind kind, AnimValue v)
    {
        if (kind == AnimPropertyKind.LocalRotation) xf.SetLocalRotationAnimated(v.Rotation);
        else if (kind == AnimPropertyKind.LocalPosition) xf.SetLocalPositionAnimated(v.Vector);
        else xf.SetLocalScaleAnimated(v.Vector);
    }

    private void ApplyPreview()
    {
        var st = _app.State;
        if (!_preview || _clip == null || st.Scene == null || st.IsPlaying) return;
        var root = ResolvePreviewRoot(); if (root == null) return;
        foreach (var tr in _clip.Tracks)
        {
            var kind = AnimationClipEditOps.KindOf(tr); if (kind == null) continue;
            var xf = root.FindTransformByPath(tr.Path ?? ""); if (xf == null) continue;
            var def = DefaultOf(tr);
            var v = tr.Enabled ? AnimationClipEditOps.Sample(tr, _time, def.Vector, def.Rotation) : def;
            WriteTransform(xf, kind.Value, v);
        }
    }

    /// <summary>
    /// Advances the playback clock, records transform edits (Record mode) and writes the edited clip into the scene
    /// (silent Transform writes, no scene dirty). Called once per editor frame in edit mode, so the preview keeps
    /// updating even while the Scene tab is in front of the Animation tab.
    /// </summary>
    public void TickPreview(LinkEngine.Scene.Scene scene, float dt)
    {
        if (!_pendingOpenClip.IsEmpty)
        {
            var next = _pendingOpenClip; _pendingOpenClip = AssetRef.None;
            if (scene != null && _app.State.PaperWorkspace.IsPanelOpen("animation")) { OpenClip(next); return; }
        }
        if (_clip == null || scene == null) return;
        if (!_app.State.PaperWorkspace.IsPanelOpen("animation")) { _seen.Clear(); _seenRoot = null; return; }
        if (_playing && dt > 0f)
        {
            _time += dt;
            if (_time > _clip.Duration)
            {
                if (_clip.Loop) _time = AnimationClipEditOps.WrapOrClampTime(_clip, _time);
                else { _time = _clip.Duration; _playing = false; }
            }
        }
        _time = AnimationClipEditOps.ClampTime(_clip, _time);
        if (_record) DetectRecordedChanges();
        ApplyPreview();
        if (_record) CaptureSeen();
        var p = _app.Paper;
        if (_dirty && p != null && !p.LeftDown && !p.IsEditing && EngineTime.TotalTime - _dirtyTime > 0.4) Save();
    }

    // ================================================================ selection helpers
    private bool IsKeySelected(int trackIndex, object keyRef)
    {
        for (int i = 0; i < _keySelection.Count; i++)
            if (_keySelection[i].Track == trackIndex && ReferenceEquals(_keySelection[i].Key, keyRef)) return true;
        return false;
    }

    private void SelectKeyOnly(int track, object keyRef)
    {
        _keySelection.Clear();
        if (keyRef != null) _keySelection.Add(new KeySelection { Track = track, Key = keyRef });
        _selectedTrack = track;
    }

    private void AddKeySelection(int track, object keyRef)
    {
        if (keyRef == null || IsKeySelected(track, keyRef)) return;
        _keySelection.Add(new KeySelection { Track = track, Key = keyRef });
    }

    private void RemoveKeySelection(int track, object keyRef)
    {
        for (int i = _keySelection.Count - 1; i >= 0; i--)
            if (_keySelection[i].Track == track && ReferenceEquals(_keySelection[i].Key, keyRef)) _keySelection.RemoveAt(i);
    }

    private void PruneSelection()
    {
        if (_clip == null) { _keySelection.Clear(); _selectedTrack = -1; return; }
        for (int i = _keySelection.Count - 1; i >= 0; i--)
        {
            var s = _keySelection[i];
            if (s.Track < 0 || s.Track >= _clip.Tracks.Count || AnimationClipEditOps.IndexOfKeyRef(_clip.Tracks[s.Track], s.Key) < 0) _keySelection.RemoveAt(i);
        }
        if (_selectedTrack >= _clip.Tracks.Count) _selectedTrack = -1;
    }

    // ================================================================ editing actions
    private void AddTrack(string path, AnimPropertyKind kind)
    {
        if (_clip == null) return;
        path ??= "";
        var root = ResolvePreviewRoot();
        var xf = root?.FindTransformByPath(path);
        var def = xf == null ? DefaultFallback(kind) : kind switch
        {
            AnimPropertyKind.LocalRotation => new AnimValue { Rotation = xf.LocalRotation },
            AnimPropertyKind.LocalScale => new AnimValue { Vector = xf.LocalScale },
            _ => new AnimValue { Vector = xf.LocalPosition }
        };
        _defaults[(path, kind)] = def;
        int ti = AnimationClipEditOps.EnsureTrack(_clip, path, kind, 0f, def.Vector, def.Rotation);
        _selectedTrack = ti;
        if (ti >= 0)
        {
            var tr = _clip.Tracks[ti];
            int k = AnimationClipEditOps.FindKeyNear(tr, 0f, 1e-3f);
            SelectKeyOnly(ti, k >= 0 ? AnimationClipEditOps.KeyRef(tr, k) : null);
        }
        _draggingKeys = false; MarkDirty();
    }

    private void AddKeyAtPlayhead()
    {
        if (_clip == null) return;
        int ti = _selectedTrack;
        if (ti < 0 && _keySelection.Count > 0) ti = _keySelection[0].Track;
        if (ti < 0 && _clip.Tracks.Count > 0) ti = 0;
        AddKeyAtTrack(ti, AnimationClipEditOps.SnapToFrame(_clip, _time));
    }

    private void AddKeyAtTrack(int trackIndex, float time)
    {
        if (_clip == null || trackIndex < 0 || trackIndex >= _clip.Tracks.Count) return;
        var tr = _clip.Tracks[trackIndex]; var def = DefaultOf(tr);
        float kt = AnimationClipEditOps.ClampTime(_clip, time);
        var v = AnimationClipEditOps.Sample(tr, kt, def.Vector, def.Rotation);
        int idx = AnimationClipEditOps.AddOrReplaceKey(tr, kt, v, _clip.Duration);
        SelectKeyOnly(trackIndex, AnimationClipEditOps.KeyRef(tr, idx));
        _draggingKeys = false; MarkDirty();
    }

    private void DeleteSelectedKeys()
    {
        if (_clip == null || _keySelection.Count == 0) return;
        PruneSelection();
        var byTrack = new Dictionary<int, List<object>>();
        foreach (var s in _keySelection)
        {
            if (!byTrack.TryGetValue(s.Track, out var list)) byTrack[s.Track] = list = new();
            list.Add(s.Key);
        }
        bool any = false;
        foreach (var kv in byTrack)
        {
            var tr = _clip.Tracks[kv.Key];
            foreach (var key in kv.Value)
            {
                int idx = AnimationClipEditOps.IndexOfKeyRef(tr, key);
                if (idx >= 0 && AnimationClipEditOps.DeleteKey(tr, idx)) any = true;
            }
        }
        _keySelection.Clear(); _draggingKeys = false; _boxSelecting = false; _curveDragging = false;
        if (any) MarkDirty();
    }

    private void DeleteTrackAt(int t)
    {
        if (_clip == null || t < 0 || t >= _clip.Tracks.Count) return;
        if (AnimationClipEditOps.DeleteTrack(_clip, t))
        {
            _keySelection.RemoveAll(s => s.Track == t);
            foreach (var s in _keySelection) if (s.Track > t) s.Track--;
            if (_selectedTrack == t) _selectedTrack = -1; else if (_selectedTrack > t) _selectedTrack--;
            if (_keyPopupTrack == t) _keyPopupTrack = -1;
            else if (_keyPopupTrack > t) _keyPopupTrack--;
            _draggingKeys = false; _boxSelecting = false; _curveDragging = false; MarkDirty();
        }
    }

    private void StepFrame(int dir)
    {
        if (_clip == null) return;
        _playing = false;
        int total = AnimationClipEditOps.TotalFrames(_clip);
        int f = AnimationClipEditOps.FrameOf(_clip, _time);
        int nf = Math.Clamp(f + dir, 0, total);
        _time = AnimationClipEditOps.FrameTime(_clip, nf);
    }

    private void GoToFrame(int frame)
    {
        if (_clip == null) return;
        _playing = false;
        frame = Math.Clamp(frame, 0, AnimationClipEditOps.TotalFrames(_clip));
        _time = AnimationClipEditOps.FrameTime(_clip, frame);
    }

    // ================================================================ Record mode
    private void SetRecord(bool on)
    {
        if (on && _clip == null) return;
        _record = on;
        _seen.Clear(); _seenRoot = null;
        if (_record) CaptureSeen();
        _app.State.Hint(_record
            ? "Animation recording ON — move / rotate / scale objects under the preview target to key them at the playhead frame"
            : "Animation recording off");
    }

    private static TransformSnapshot SnapshotOf(Transform t) => new() { Position = t.LocalPosition, Rotation = t.LocalRotation, Scale = t.LocalScale };

    private void CaptureSeen()
    {
        _seen.Clear();
        var root = ResolvePreviewRoot();
        _seenRoot = root;
        if (root == null) return;
        _seen[root.Transform] = SnapshotOf(root.Transform);
        foreach (var go in root.Descendants()) _seen[go.Transform] = SnapshotOf(go.Transform);
    }

    private void DetectRecordedChanges()
    {
        var root = ResolvePreviewRoot();
        if (root == null) { _seen.Clear(); _seenRoot = null; return; }
        if (_seen.Count == 0 || _seenRoot != root) { CaptureSeen(); return; }
        RecordIfChanged(root, root);
        foreach (var go in root.Descendants()) RecordIfChanged(root, go);
    }

    private void RecordIfChanged(GameObject root, GameObject go)
    {
        var xf = go.Transform;
        if (!_seen.TryGetValue(xf, out var old)) { _seen[xf] = SnapshotOf(xf); return; }
        var cur = SnapshotOf(xf);
        string path = RelativePathUnder(root, go) ?? "";
        float t = AnimationClipEditOps.SnapToFrame(_clip, _time);
        bool changed = false;
        if ((cur.Position - old.Position).LengthSquared() > 1e-10f) { RecordVectorChange(path, AnimPropertyKind.LocalPosition, old.Position, cur.Position, t); changed = true; }
        if (1f - MathF.Abs(Quaternion.Dot(cur.Rotation, old.Rotation)) > 1e-6f) { RecordRotationChange(path, old.Rotation, cur.Rotation, t); changed = true; }
        if ((cur.Scale - old.Scale).LengthSquared() > 1e-10f) { RecordVectorChange(path, AnimPropertyKind.LocalScale, old.Scale, cur.Scale, t); changed = true; }
        _seen[xf] = cur;
        if (changed) MarkDirty();
    }

    private void RecordVectorChange(string path, AnimPropertyKind kind, Vector3 oldValue, Vector3 newValue, float time)
    {
        int ti = AnimationClipEditOps.FindTrack(_clip, path, kind);
        if (ti < 0) ti = AnimationClipEditOps.EnsureTrack(_clip, path, kind, 0f, oldValue, Quaternion.Identity);
        if (ti < 0) return;
        var tr = _clip.Tracks[ti];
        _defaults[(path, kind)] = new AnimValue { Vector = oldValue };
        AnimationClipEditOps.AddOrReplaceKey(tr, time, new AnimValue { Vector = newValue }, _clip.Duration);
        if (_selectedTrack < 0) _selectedTrack = ti;
    }

    private void RecordRotationChange(string path, Quaternion oldValue, Quaternion newValue, float time)
    {
        int ti = AnimationClipEditOps.FindTrack(_clip, path, AnimPropertyKind.LocalRotation);
        if (ti < 0) ti = AnimationClipEditOps.EnsureTrack(_clip, path, AnimPropertyKind.LocalRotation, 0f, Vector3.Zero, oldValue);
        if (ti < 0) return;
        var tr = _clip.Tracks[ti];
        _defaults[(path, AnimPropertyKind.LocalRotation)] = new AnimValue { Rotation = oldValue };
        AnimationClipEditOps.AddOrReplaceKey(tr, time, new AnimValue { Rotation = newValue }, _clip.Duration);
        if (_selectedTrack < 0) _selectedTrack = ti;
    }

    // ================================================================ geometry / formatting helpers
    private static float TimeToX(float time, float tx0, float tx1, float dur) => tx0 + MathUtil.Clamp(time, 0f, dur) / dur * (tx1 - tx0);
    private static float XToTime(float x, float tx0, float tx1, float dur) => MathUtil.Clamp((x - tx0) / MathF.Max(1f, tx1 - tx0), 0f, 1f) * dur;
    private static float XToTimeRaw(float x, float tx0, float tx1, float dur) => (x - tx0) / MathF.Max(1f, tx1 - tx0) * dur;

    private string FullPathLabel(string path) => string.IsNullOrEmpty(path) ? "(Preview target itself)" : path;

    private string ObjectDisplayName(string path)
    {
        if (string.IsNullOrEmpty(path)) return ResolvePreviewRoot()?.Name ?? "(Self)";
        int i = path.LastIndexOf('/'); return i >= 0 ? path[(i + 1)..] : path;
    }

    private string TrackLabel(AnimPropertyTrackData tr) => $"{ObjectDisplayName(tr.Path ?? "")} : Transform.{AnimationClipEditOps.PropertyLabel(tr.Property)}";

    private static Color4 KindColor(PaperTheme t, string property) => property switch
    {
        AnimProperties.LocalPosition => t.Accent,
        AnimProperties.LocalRotation => t.Warning,
        _ => t.Success
    };

    private static Color4 ComponentColor(PaperTheme t, int comp) => comp == 0 ? t.Danger : comp == 1 ? t.Success : t.Accent;

    private static float NiceTimeStep(float duration, float spanPx)
    {
        float raw = MathF.Max(1e-4f, duration) * 110f / MathF.Max(1f, spanPx);
        float mag = MathF.Pow(10f, MathF.Floor(MathF.Log10(raw)));
        float n = raw / mag;
        float nice = n < 1.5f ? 1f : n < 3.5f ? 2f : n < 7.5f ? 5f : 10f;
        return nice * mag;
    }

    private static string FormatTimeLabel(float time, float step)
    {
        if (step >= 0.999f)
        {
            int total = (int)MathF.Round(time);
            return $"{total / 60}:{total % 60:00}";
        }
        return $"{time:0.0#}s";
    }

    private static void Paragraph(PaperUi ui, string id, string text, float x, float y, float w, UiColor color, float fontSize = 0f)
    {
        float fs = fontSize <= 0f ? ui.Theme.SmallFontSize : fontSize;
        ui.Box(id).Position(x, y).Width(MathF.Max(10f, w)).Text(text).FontSize(fs).TextColor(color).TextWrap(true).IsNotInteractable();
    }

    // ================================================================ build
    public void Build(PaperUi ui)
    {
        var t = ui.Theme;
        var root = ui.Box("animation.root").Width(UnitValue.Stretch()).Height(UnitValue.Stretch()).BackgroundColor(t.PanelBg).Clip();
        root.OnPostLayout(r => _rect = r);
        using (root.Enter())
        {
            float W = _rect.W, H = _rect.H;
            if (W < 1f || H < 1f) { }
            else if (_clip == null)
            {
                float cy = H * 0.36f;
                ui.IconAt("animclip.empty.icon", "animator", W * 0.5f - 26f, cy - 30f, 52f, t.TextDim.WithAlpha(0.6f));
                ui.TextAt("animclip.empty.title", "Animation", 0f, cy + 34f, W, t.TextDim, t.HeaderFontSize, true, false, 1);
                ui.TextAt("animclip.empty.sub", "Create or open a .anim clip to edit its property tracks and keyframes.", 0f, cy + 64f, W, t.TextDisabled, t.SmallFontSize + 1f, false, false, 1);
                Eui.ButtonAt(ui, "anim_open_first", new RectF(W * 0.5f - 100f, cy + 96f, 200f, 32f), "Open Animation Clip", OpenFirstAvailable, ButtonVariant.Primary, "animator");
            }
            else
            {
                PruneSelection();
                _time = AnimationClipEditOps.ClampTime(_clip, _time);
                if (_dirty && !ui.LeftDown && !ui.IsEditing && EngineTime.TotalTime - _dirtyTime > 0.4) Save();
                BuildEditor(ui, W, H);
            }
        }
        BuildClipMenu(ui);
        BuildClipSettings(ui);
        BuildKeyPopup(ui);
        BuildAddPropertyPopup(ui);
    }

    private void BuildEditor(PaperUi ui, float W, float H)
    {
        var t = ui.Theme;
        float propW = MathUtil.Clamp(W * 0.32f, 220f, 340f);
        float tx0 = propW + 8f, tx1 = W - 12f;

        var row1 = new RectF(0, 0, W, Row1H);
        var row2 = new RectF(0, Row1H, W, Row2H);
        var content = new RectF(0, row2.Bottom, W, MathF.Max(40f, H - Row1H - Row2H - TabsH));
        var tabs = new RectF(0, H - TabsH, W, TabsH);

        // background slabs
        ui.Box("anim.bg.row1").Position(row1.X, row1.Y).Size(row1.W, row1.H).BackgroundColor(t.PanelAlt)
            .DrawForeground((dl, r) => dl.DrawRect(r.X, r.Bottom - 1f, r.W, 1f, t.Border)).IsNotInteractable();
        ui.Box("anim.bg.row2").Position(row2.X, row2.Y).Size(row2.W, row2.H).BackgroundColor(t.PanelAlt)
            .DrawForeground((dl, r) => dl.DrawRect(r.X, r.Bottom - 1f, r.W, 1f, t.Border)).IsNotInteractable();
        ui.Box("anim.bg.list").Position(content.X, content.Y).Size(propW, content.H).BackgroundColor(t.PanelAlt).IsNotInteractable();
        ui.Box("anim.bg.sheet").Position(content.X + propW, content.Y).Size(MathF.Max(1f, W - propW), content.H).BackgroundColor(t.PanelBg).IsNotInteractable();
        ui.Box("anim.bg.divider").Position(content.X + propW, content.Y).Size(1f, content.H).BackgroundColor(t.Border).IsNotInteractable();
        ui.Box("anim.bg.tabs").Position(tabs.X, tabs.Y).Size(tabs.W, tabs.H).BackgroundColor(t.PanelAlt)
            .DrawForeground((dl, r) => dl.DrawRect(r.X, r.Y, r.W, 1f, t.Border)).IsNotInteractable();

        BuildTopToolbar(ui, row1);
        BuildClipRulerRow(ui, row2, W, propW, tx0, tx1);
        BuildContent(ui, content, propW, W, tx0, tx1);
        BuildBottomTabs(ui, tabs);
    }

    // ================================================================ top toolbar (row 1)
    private void BuildTopToolbar(PaperUi ui, RectF tb)
    {
        var t = ui.Theme;
        float x = 8f, cy = tb.Y + Row1H * 0.5f;

        var prev = Eui.ButtonAt(ui, "anim_preview", new RectF(x, cy - 13f, 76f, 26f), "Preview", () =>
        {
            _preview = !_preview; _seen.Clear(); _seenRoot = null;
            if (_preview) RefreshDefaults();
            _app.State.Hint(_preview ? "Animation preview ON" : "Animation preview OFF");
        }, _preview ? ButtonVariant.Primary : ButtonVariant.Default);
        prev.Tooltip(_preview ? "Preview on — the clip drives the preview target" : "Preview off — stop writing the clip onto the scene");
        x += 80f;
        ui.Box("anim.sep.1").Position(x + 1f, tb.Y + 5f).Size(1f, tb.H - 10f).BackgroundColor(t.Border).IsNotInteractable(); x += 8f;

        var recRect = new RectF(x, cy - 14f, 28f, 28f);
        if (_record) ui.Box("anim_record.halo").Position(recRect.X, recRect.Y).Size(28f, 28f).Rounded(14f).BackgroundColor(t.Danger.WithAlpha(0.22f)).IsNotInteractable();
        Eui.IconButtonAt(ui, "anim_record", recRect, "record", () => SetRecord(!_record), _record, true, t.Danger, 11f,
            _record ? "Stop recording transform changes" : "Record: auto-key transform changes of objects under the preview target at the playhead");
        x += 32f;
        ui.Box("anim.sep.2").Position(x + 1f, tb.Y + 5f).Size(1f, tb.H - 10f).BackgroundColor(t.Border).IsNotInteractable(); x += 8f;

        Eui.IconButtonAt(ui, "anim_first_frame", new RectF(x, cy - 14f, 28f, 28f), "frame-first", () => GoToFrame(0), false, true, null, 14f, "Go to first frame"); x += 30f;
        Eui.IconButtonAt(ui, "anim_prev_frame", new RectF(x, cy - 14f, 28f, 28f), "frame-prev", () => StepFrame(-1), false, true, null, 14f, "Previous frame"); x += 30f;
        Eui.IconButtonAt(ui, "anim_play", new RectF(x, cy - 14f, 28f, 28f), _playing ? "pause" : "play", () =>
        {
            _playing = !_playing;
            if (_playing && _clip != null && !_clip.Loop && _time >= _clip.Duration - 1e-4f) _time = 0f;
        }, _playing, true, null, 14f, _playing ? "Pause preview" : "Play preview"); x += 30f;
        Eui.IconButtonAt(ui, "anim_next_frame", new RectF(x, cy - 14f, 28f, 28f), "frame-next", () => StepFrame(+1), false, true, null, 14f, "Next frame"); x += 30f;
        Eui.IconButtonAt(ui, "anim_last_frame", new RectF(x, cy - 14f, 28f, 28f), "frame-last", () => GoToFrame(AnimationClipEditOps.TotalFrames(_clip)), false, true, null, 14f, "Go to last frame"); x += 36f;

        int total = AnimationClipEditOps.TotalFrames(_clip);
        int frame = AnimationClipEditOps.FrameOf(_clip, _time);
        ui.NumericField("anim_frame", () => frame, v =>
        {
            int nf = Math.Clamp((int)MathF.Round(v), 0, Math.Max(0, total));
            if (nf != frame) { _playing = false; _time = AnimationClipEditOps.FrameTime(_clip, nf); }
        }, 0.35f, 0, Math.Max(0, total), "0").Position(x, cy - 12f).Size(74f, 24f);
        x += 82f;
        if (_dirty) ui.Box("anim.dirtydot").Position(x, cy - 3.2f).Size(6.4f, 6.4f).Rounded(3.2f).BackgroundColor(t.Warning).IsNotInteractable();
    }

    // ================================================================ row 2: clip selector + ruler
    private void BuildClipRulerRow(PaperUi ui, RectF rect, float W, float propW, float tx0, float tx1)
    {
        var t = ui.Theme;
        float iconsW = 62f;
        var clipRect = new RectF(rect.X + 1f, rect.Y + 3f, propW - iconsW - 2f, rect.H - 7f);

        var clipEl = ui.Box("anim_clip_dropdown").Name("anim_clip_dropdown").Position(clipRect.X, clipRect.Y).Size(clipRect.W, clipRect.H).Rounded(3f)
            .BackgroundColor(t.PanelBg).BorderColor(t.Border).BorderWidth(1f).Transition(UiProp.BackgroundColor, 0.09f).Transition(UiProp.BorderColor, 0.09f);
        clipEl.Hovered.BackgroundColor(t.InputBg).BorderColor(t.BorderStrong).End();
        string clipName = _clip.Name;
        clipEl.Draw((dl, r) =>
        {
            dl.PushClip(r);
            Canvas.Label(ui, clipName, r.X + 9f, Canvas.CenterY(ui, r.Center.Y), r.W - 34f, t.Text, 13f);
            ui.DrawIcon("chevron-down", r.Right - 22f, r.Center.Y - 6f, 12f, t.TextDim);
            dl.PopClip();
        });
        clipEl.OnClick(() =>
        {
            if (_clipMenuOpen) { _clipMenuOpen = false; _clipMenuScroll = 0f; return; }
            _clipDropdownX = _rect.X + clipRect.X;
            _clipDropdownY = _rect.Y + clipRect.Bottom + 2f;
            _clipMenuX = _clipDropdownX; _clipMenuY = _clipDropdownY; _clipMenuW = MathF.Max(220f, clipRect.W);
            _clipMenuOpen = true; _clipMenuScroll = 0f;
        });

        float ix = rect.X + propW - iconsW;
        Eui.IconButtonAt(ui, "anim_target_pick", new RectF(ix, rect.Y + 2f, 28f, rect.H - 4f), "locate", SetTargetFromSelection, false, true, null, 14f,
            $"Set preview target to the selected scene object (current: {(_previewTargetName.Length > 0 ? _previewTargetName : "(none)")})");
        ix += 28f;
        Eui.IconButtonAt(ui, "anim_add_key", new RectF(ix, rect.Y + 2f, 28f, rect.H - 4f), "key-add", AddKeyAtPlayhead, false, _clip.Tracks.Count > 0, null, 15f,
            "Add a keyframe at the playhead on the selected property (or the first property)");

        var ruler = ui.Box("anim_ruler").Name("anim_ruler").Position(rect.X + propW, rect.Y).Size(MathF.Max(1f, W - propW), rect.H).Clip();
        int rid = ruler.ElementId;
        ruler.Draw((dl, r) => DrawRuler(ui, r, rid, tx0, tx1));
    }

    private void DrawRuler(PaperUi ui, RectF r, int rid, float tx0Local, float tx1Local)
    {
        var t = ui.Theme; var dl = ui.DrawList;
        // tx0Local = propW + 8 and r.X = panelX + propW, so tx0 = r.X + 8; tx1 = panelX + W - 12 = r.Right - 12
        float tx0 = r.X + 8f;
        float tx1 = r.Right - 12f;
        float dur = MathF.Max(0.0001f, _clip.Duration);
        var input = new CanvasInput(ui); var mouse = input.Mouse;
        bool blocked = ui.HasBackdrop || ui.IsEditing;
        bool hovered = r.Contains(mouse) && !blocked && ui.IsElementHovered(rid);

        dl.PushClip(r);
        float span = MathF.Max(1f, tx1 - tx0);
        float step = NiceTimeStep(dur, span);
        float minor = step / 5f;
        int minorCount = (int)MathF.Floor(dur / minor + 1e-4f);
        for (int k = 1; k <= minorCount; k++)
        {
            float tm = k * minor; if (tm > dur + 1e-4f) break;
            bool major = MathF.Abs(tm / step - MathF.Round(tm / step)) < 1e-3f;
            float x = TimeToX(tm, tx0, tx1, dur);
            dl.DrawRect(x, r.Bottom - (major ? 8f : 4f), 1f, major ? 8f : 4f, major ? t.BorderStrong : t.Border);
        }
        dl.DrawRect(tx0, r.Bottom - 8f, 1f, 8f, t.BorderStrong);
        int labelCount = (int)MathF.Floor(dur / step + 1e-3f);
        for (int k = 0; k <= labelCount; k++)
        {
            float tm = k * step; if (tm > dur + 1e-3f) break;
            float x = TimeToX(tm, tx0, tx1, dur);
            if (k > 0) dl.DrawRect(x, r.Bottom - 8f, 1f, 8f, t.BorderStrong);
            string lab = FormatTimeLabel(tm, step);
            float lx = MathF.Min(x + 3f, r.Right - 44f);
            if (lx >= tx0 - 2f) Canvas.Label(ui, lab, lx, r.Y + 5f, 44f, t.TextDim, 10.8f, false, true);
        }

        if (hovered && input.LeftPressed)
        {
            _scrubbing = true; _draggingKeys = false; _boxSelecting = false; _curveDragging = false;
            _playing = false;
            _time = AnimationClipEditOps.SnapToFrame(_clip, XToTime(mouse.X, tx0, tx1, dur));
        }
        if (_scrubbing)
        {
            if (input.LeftDown && !blocked) _time = AnimationClipEditOps.SnapToFrame(_clip, XToTime(mouse.X, tx0, tx1, dur));
            else _scrubbing = false;
        }
        _time = AnimationClipEditOps.ClampTime(_clip, _time);

        Color4 phColor = _record ? t.Danger : t.Text;
        float phx = TimeToX(_time, tx0, tx1, dur);
        if (phx >= tx0 - 1f && phx <= tx1 + 1f)
        {
            dl.DrawRect(phx - 0.75f, r.Y + 1f, 1.5f, r.H - 1f, phColor);
            Canvas.Triangle(dl, new Vector2(phx - 4.5f, r.Y + 1f), new Vector2(phx + 4.5f, r.Y + 1f), new Vector2(phx, r.Y + 7f), phColor);
        }
        dl.PopClip();
    }

    // ================================================================ content: property rows + sheet/curves canvas
    private void BuildContent(PaperUi ui, RectF content, float propW, float W, float tx0, float tx1)
    {
        var t = ui.Theme;
        float contentH = _viewMode == 0
            ? MathF.Max(content.H, TopPad + _clip.Tracks.Count * RowH + 8f + 28f + 14f)
            : content.H;
        if (_viewMode == 0) _contentH = contentH;

        var scroll = ui.Column("anim_sheet").Name("anim_sheet").Position(content.X, content.Y).Size(content.W, content.H).Clip()
            .Scrollable(() => _sheetScroll, v => _sheetScroll = v, 42f);
        using (scroll.Enter())
        {
            ui.Box("anim.extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
            if (_viewMode == 0)
            {
                var canvas = ui.Box("anim_sheet_canvas").Position(0, 0).Size(content.W, contentH).Clip();
                int cid = canvas.ElementId;
                canvas.Draw((dl, r) => DrawDopesheetCanvas(ui, r, cid, content, propW, W));
            }
            else
            {
                var canvas = ui.Box("anim_curves").Name("anim_curves").Position(0, 0).Size(content.W, contentH).Clip();
                int cid = canvas.ElementId;
                canvas.Draw((dl, r) => DrawCurvesCanvas(ui, r, cid, content, propW, W, tx0, tx1));
            }
            BuildPropertyRows(ui, content, propW, tx0, tx1, contentH);
        }
    }

    private void BuildPropertyRows(PaperUi ui, RectF content, float propW, float tx0Local, float tx1Local, float contentH)
    {
        var t = ui.Theme;
        for (int i = 0; i < _clip.Tracks.Count; i++)
        {
            int idx = i; var tr = _clip.Tracks[i];
            float ry = TopPad + i * RowH;
            bool sel = i == _selectedTrack;
            var row = ui.Box("anim.track.row." + i).Name("trk_row." + i).Position(0, ry).Size(propW, RowH)
                .BackgroundColor(sel ? t.Selection.WithAlpha(0.20f) : UiColor.Transparent).Transition(UiProp.BackgroundColor, 0.08f);
            if (!sel) row.Hovered.BackgroundColor(t.Hover.WithAlpha(0.45f)).End();
            row.OnClick(() => { _selectedTrack = idx; if (!ui.CtrlDown) _keySelection.Clear(); _curveDragging = false; });
            row.Tooltip($"{FullPathLabel(tr.Path ?? "")} · Transform.{tr.Property} · {AnimationClipEditOps.KeyCount(tr)} key(s)");
            string label = TrackLabel(tr); bool enabled = tr.Enabled; Color4 kc = KindColor(t, tr.Property);
            row.Draw((dl, r) =>
            {
                dl.PushClip(r);
                dl.DrawRect(r.X, r.Bottom - 1f, r.W, 1f, t.Border.WithAlpha(0.45f));
                ui.DrawIcon("cube", r.X + 9f, r.Y + (RowH - 14f) * 0.5f, 14f, enabled ? kc : t.TextDisabled);
                Canvas.Label(ui, label, r.X + 29f, r.Y + (RowH - 15f) * 0.5f, MathF.Max(30f, r.W - 29f - 64f), enabled ? t.Text : t.TextDisabled, 12.2f, sel);
                dl.PopClip();
            });
            ui.Checkbox("trk_enabled." + i, () => tr.Enabled, v => { if (v != tr.Enabled) { tr.Enabled = v; MarkDirty(); } }).Position(propW - 58f, ry + 2.5f);
            Eui.IconButtonAt(ui, "trk_remove." + i, new RectF(propW - 28f, ry + 3f, 20f, 20f), "minus", () => DeleteTrackAt(idx), false, true, t.TextDim, 12f, "Remove property track");
        }
        float addY = TopPad + _clip.Tracks.Count * RowH + 8f;
        Eui.ButtonAt(ui, "anim_add_track", new RectF(14f, addY, MathF.Max(40f, propW - 28f), 28f), "Add Property", () =>
        {
            _addPropX = _rect.X + 14f;
            _addPropY = _rect.Y + content.Y + addY + 30f - _sheetScroll;
            _addPropSearch = ""; _addPropScroll = 0f; _addPropOpen = true;
        }, ButtonVariant.Default, "plus");

        if (_clip.Tracks.Count == 0 && _viewMode == 0)
            ui.TextAt("anim.no_tracks", "No animation properties — click Add Property to add a Transform property.", tx0Local + 8f, 14f, MathF.Max(60f, tx1Local - tx0Local - 16f), t.TextDim, 12f);
    }

    // ================================================================ dope sheet canvas
    private void DrawDopesheetCanvas(PaperUi ui, RectF r, int cid, RectF content, float propW, float W)
    {
        var t = ui.Theme; var dl = ui.DrawList;
        float propX = _rect.X + content.X;
        float tx0 = propX + propW + 8f;
        float tx1 = _rect.X + W - 12f;
        var contentWorld = new RectF(_rect.X + content.X, _rect.Y + content.Y, content.W, content.H);
        float y0 = r.Y;
        float dur = MathF.Max(0.0001f, _clip.Duration);
        float fps = AnimationClipEditOps.Fps(_clip);

        var input = new CanvasInput(ui); var mouse = input.Mouse;
        bool blocked = ui.HasBackdrop || ui.IsEditing;
        bool inContent = contentWorld.Contains(mouse) && !blocked;

        float RowCenterY(int i) => y0 + TopPad + i * RowH + RowH * 0.5f;
        bool HitKeyAt(Vector2 m, out int hitTrack, out int hitKey, out object hitRef)
        {
            hitTrack = -1; hitKey = -1; hitRef = null; float best = 64f;
            for (int i = 0; i < _clip.Tracks.Count; i++)
            {
                float ky = RowCenterY(i);
                if (MathF.Abs(m.Y - ky) > RowH * 0.5f) continue;
                var tr = _clip.Tracks[i]; int n = AnimationClipEditOps.KeyCount(tr);
                for (int k = 0; k < n; k++)
                {
                    float dx = m.X - TimeToX(AnimationClipEditOps.KeyTime(tr, k), tx0, tx1, dur);
                    float dy = m.Y - ky; float d2 = dx * dx + dy * dy;
                    if (MathF.Abs(dx) <= 7f && d2 < best) { best = d2; hitTrack = i; hitKey = k; hitRef = AnimationClipEditOps.KeyRef(tr, k); }
                }
            }
            return hitTrack >= 0;
        }
        int RowAtY(float y)
        {
            int i = (int)MathF.Floor((y - (y0 + TopPad)) / RowH);
            return i >= 0 && i < _clip.Tracks.Count ? i : -1;
        }

        if (inContent && input.KeyPressed(Key.Delete) && _keySelection.Count > 0) DeleteSelectedKeys();
        bool pressHandled = false;
        if (inContent && input.LeftPressed)
        {
            if (input.DoubleClick && HitKeyAt(mouse, out int dti, out _, out object dref))
            {
                SelectKeyOnly(dti, dref);
                var tr = _clip.Tracks[dti]; int ki = AnimationClipEditOps.IndexOfKeyRef(tr, dref);
                float kx = TimeToX(AnimationClipEditOps.KeyTime(tr, Math.Max(0, ki)), tx0, tx1, dur);
                OpenKeyPopup(kx - 8f, RowCenterY(dti) + 10f, dti, dref);
                pressHandled = true;
            }
            else if (input.DoubleClick && mouse.X >= tx0 - 4f && mouse.X <= tx1 + 4f && RowAtY(mouse.Y) is int row && row >= 0)
            {
                AddKeyAtTrack(row, AnimationClipEditOps.SnapToFrame(_clip, XToTime(mouse.X, tx0, tx1, dur)));
                pressHandled = true;
            }
            if (!pressHandled && mouse.X >= propX + propW && mouse.X <= tx1 + 8f)
            {
                if (HitKeyAt(mouse, out int hitTrack, out _, out object hitRef))
                {
                    if (input.Ctrl)
                    {
                        if (IsKeySelected(hitTrack, hitRef)) RemoveKeySelection(hitTrack, hitRef); else AddKeySelection(hitTrack, hitRef);
                        _selectedTrack = hitTrack;
                    }
                    else
                    {
                        if (!IsKeySelected(hitTrack, hitRef)) SelectKeyOnly(hitTrack, hitRef);
                        _selectedTrack = hitTrack;
                        _draggingKeys = true; _dragStartRawTime = XToTimeRaw(mouse.X, tx0, tx1, dur); _dragLastDeltaFrames = 0; _dragMoved = false;
                        _dragClickedTrack = hitTrack; _dragClickedKey = hitRef;
                        _dragOrig.Clear();
                        foreach (var s in _keySelection) _dragOrig[s.Key] = AnimationClipEditOps.KeyRefTime(s.Key);
                        _scrubbing = false; _boxSelecting = false;
                    }
                }
                else
                {
                    float playX = TimeToX(_time, tx0, tx1, dur);
                    if (MathF.Abs(mouse.X - playX) <= 5f && mouse.X >= tx0 - 6f && mouse.X <= tx1 + 6f)
                    {
                        _scrubbing = true; _time = AnimationClipEditOps.SnapToFrame(_clip, XToTime(mouse.X, tx0, tx1, dur));
                    }
                    else if (mouse.X >= tx0 - 4f && mouse.X <= tx1 + 4f)
                    {
                        _boxSelecting = true; _boxStart = mouse; _boxCur = mouse; _boxMoved = false; _boxAdditive = input.Ctrl;
                        if (!_boxAdditive) _keySelection.Clear();
                        int rowIdx = RowAtY(mouse.Y); if (rowIdx >= 0) _selectedTrack = rowIdx;
                    }
                }
            }
        }

        if (_draggingKeys)
        {
            if (input.LeftDown)
            {
                float curRaw = XToTimeRaw(mouse.X, tx0, tx1, dur);
                int deltaFrames = (int)MathF.Round((curRaw - _dragStartRawTime) * fps);
                if (deltaFrames != _dragLastDeltaFrames)
                {
                    var touched = new HashSet<int>();
                    foreach (var s in _keySelection)
                    {
                        if (s.Track < 0 || s.Track >= _clip.Tracks.Count) continue;
                        if (!_dragOrig.TryGetValue(s.Key, out float orig)) continue;
                        float nt = AnimationClipEditOps.SnapToFrame(_clip, orig + deltaFrames / fps);
                        AnimationClipEditOps.SetKeyRefTime(s.Key, nt);
                        touched.Add(s.Track);
                    }
                    foreach (var ti in touched) AnimationClipEditOps.SortKeys(_clip.Tracks[ti]);
                    if (touched.Count > 0) MarkDirty();
                    if (deltaFrames != 0) _dragMoved = true;
                    _dragLastDeltaFrames = deltaFrames;
                }
            }
            else
            {
                if (!_dragMoved && _keySelection.Count > 1 && _dragClickedKey != null) SelectKeyOnly(_dragClickedTrack, _dragClickedKey);
                _draggingKeys = false; _dragOrig.Clear(); _dragClickedKey = null;
            }
        }

        if (_boxSelecting)
        {
            if (input.LeftDown)
            {
                _boxCur = mouse;
                if (MathF.Abs(mouse.X - _boxStart.X) > 3f || MathF.Abs(mouse.Y - _boxStart.Y) > 3f) _boxMoved = true;
            }
            else
            {
                _boxCur = mouse;
                if (_boxMoved)
                {
                    float bx0 = MathF.Min(_boxStart.X, _boxCur.X), bx1 = MathF.Max(_boxStart.X, _boxCur.X);
                    float by0 = MathF.Min(_boxStart.Y, _boxCur.Y), by1 = MathF.Max(_boxStart.Y, _boxCur.Y);
                    for (int i = 0; i < _clip.Tracks.Count; i++)
                    {
                        float ky = RowCenterY(i);
                        if (ky < by0 - 2f || ky > by1 + 2f) continue;
                        var tr = _clip.Tracks[i]; int n = AnimationClipEditOps.KeyCount(tr);
                        for (int k = 0; k < n; k++)
                        {
                            float kx = TimeToX(AnimationClipEditOps.KeyTime(tr, k), tx0, tx1, dur);
                            if (kx < bx0 - 4f || kx > bx1 + 4f) continue;
                            var kr = AnimationClipEditOps.KeyRef(tr, k);
                            if (!IsKeySelected(i, kr)) { _keySelection.Add(new KeySelection { Track = i, Key = kr }); if (_selectedTrack < 0) _selectedTrack = i; }
                        }
                    }
                }
                _boxSelecting = false;
            }
        }
        _time = AnimationClipEditOps.ClampTime(_clip, _time);

        // keep the property rows / add button in sync when tracks were removed inside the canvas
        // (row controls are rebuilt next frame; drawing below is clipped to the visible content)
        dl.PushClip(contentWorld);
        // vertical time grid
        float span = MathF.Max(1f, tx1 - tx0);
        float step = NiceTimeStep(dur, span); float minor = step / 5f;
        int minorCount = (int)MathF.Floor(dur / minor + 1e-4f);
        for (int k = 1; k <= minorCount; k++)
        {
            float tm = k * minor; if (tm > dur + 1e-4f) break;
            bool major = MathF.Abs(tm / step - MathF.Round(tm / step)) < 1e-3f;
            float x = TimeToX(tm, tx0, tx1, dur);
            dl.DrawRect(x, contentWorld.Y, 1f, contentWorld.H, t.Border.WithAlpha(major ? 0.50f : 0.22f));
        }

        for (int i = 0; i < _clip.Tracks.Count; i++)
        {
            float ry = y0 + TopPad + i * RowH;
            if (ry + RowH < contentWorld.Y - 2f || ry > contentWorld.Bottom + 2f) continue;
            var tr = _clip.Tracks[i];
            dl.DrawRect(propX + propW, ry + RowH - 1f, contentWorld.W - propW, 1f, t.Border.WithAlpha(0.35f));
            float ky = ry + RowH * 0.5f; int n = AnimationClipEditOps.KeyCount(tr);
            for (int k = 0; k < n; k++)
            {
                var kr = AnimationClipEditOps.KeyRef(tr, k);
                float tm = AnimationClipEditOps.KeyTime(tr, k);
                float kx = TimeToX(tm, tx0, tx1, dur);
                bool selKey = IsKeySelected(i, kr);
                ui.PublishNamedRect($"key.{i}.{k}", new RectF(kx - 7f, ky - 7f, 14f, 14f));
                if (kx < tx0 - 8f || kx > tx1 + 8f) continue;
                Color4 kc = selKey ? t.Text : tr.Enabled ? t.TextDim : t.TextDisabled.WithAlpha(0.6f);
                Canvas.RotRect(dl, kx, ky, selKey ? 12f : 9.5f, selKey ? 12f : 9.5f, MathF.PI * 0.25f, kc);
                if (selKey) Canvas.Circle(dl, kx, ky, 1.5f, t.PanelBg);
            }
        }

        Color4 phColor = _record ? t.Danger : t.Text;
        float phx = TimeToX(_time, tx0, tx1, dur);
        if (phx >= tx0 - 1f && phx <= tx1 + 1f) dl.DrawRect(phx - 0.75f, contentWorld.Y, 1.5f, contentWorld.H, phColor);
        if (_boxSelecting && _boxMoved)
        {
            float bx0 = MathF.Min(_boxStart.X, _boxCur.X), bx1 = MathF.Max(_boxStart.X, _boxCur.X);
            float by0 = MathF.Min(_boxStart.Y, _boxCur.Y), by1 = MathF.Max(_boxStart.Y, _boxCur.Y);
            dl.DrawRect(bx0, by0, bx1 - bx0, by1 - by0, t.Accent.WithAlpha(0.14f));
            dl.DrawStroke(bx0 + 0.5f, by0 + 0.5f, bx1 - bx0 - 1f, by1 - by0 - 1f, t.Accent, 1f);
        }
        dl.PopClip();
    }

    // ================================================================ curves view
    private Vector3 SampleComponents(AnimPropertyTrackData tr, float time, AnimValue fallback)
    {
        var v = AnimationClipEditOps.Sample(tr, time, fallback.Vector, fallback.Rotation);
        if (AnimationClipEditOps.IsRotationTrack(tr)) { var e = MathUtil.QuaternionToEuler(v.Rotation); return new Vector3(e.X, e.Y, e.Z); }
        return v.Vector;
    }

    private Vector3 KeyComponents(AnimPropertyTrackData tr, int keyIndex)
    {
        var kv = AnimationClipEditOps.KeyValue(tr, keyIndex);
        if (AnimationClipEditOps.IsRotationTrack(tr)) { var e = MathUtil.QuaternionToEuler(kv.Rotation); return new Vector3(e.X, e.Y, e.Z); }
        return kv.Vector;
    }

    private static Vector3 UnwrapEuler(Vector3 raw, Vector3 prev)
    {
        float ux = raw.X, uy = raw.Y, uz = raw.Z;
        while (ux - prev.X > 180f) ux -= 360f; while (ux - prev.X < -180f) ux += 360f;
        while (uy - prev.Y > 180f) uy -= 360f; while (uy - prev.Y < -180f) uy += 360f;
        while (uz - prev.Z > 180f) uz -= 360f; while (uz - prev.Z < -180f) uz += 360f;
        return new Vector3(ux, uy, uz);
    }

    /// <summary>Euler components of a rotation track unwrapped across keys so multi-turn rotations stay continuous on the graph.</summary>
    private List<Vector3> UnwrappedKeyComponents(AnimPropertyTrackData tr)
    {
        int n = AnimationClipEditOps.KeyCount(tr);
        var list = new List<Vector3>(n);
        if (AnimationClipEditOps.IsRotationTrack(tr))
        {
            Vector3 prev = default; bool first = true;
            for (int k = 0; k < n; k++)
            {
                var raw = MathUtil.QuaternionToEuler(AnimationClipEditOps.KeyValue(tr, k).Rotation);
                if (!first) raw = UnwrapEuler(raw, prev);
                prev = raw; first = false; list.Add(raw);
            }
        }
        else
        {
            for (int k = 0; k < n; k++) list.Add(AnimationClipEditOps.KeyValue(tr, k).Vector);
        }
        return list;
    }

    private Vector3 SampleCurveComponents(AnimPropertyTrackData tr, float time, AnimValue fallback, ref Vector3 prev, ref bool first)
    {
        if (!AnimationClipEditOps.IsRotationTrack(tr)) return SampleComponents(tr, time, fallback);
        var v = AnimationClipEditOps.Sample(tr, time, fallback.Vector, fallback.Rotation);
        var raw = MathUtil.QuaternionToEuler(v.Rotation);
        if (!first) raw = UnwrapEuler(raw, prev);
        prev = raw; first = false; return raw;
    }

    private (float Min, float Max, bool Any) ComputeCurveRange(Dictionary<int, List<Vector3>> keyCache)
    {
        float min = float.MaxValue, max = float.MinValue; bool any = false;
        float dur = MathF.Max(0.0001f, _clip.Duration);
        for (int ti = 0; ti < _clip.Tracks.Count; ti++)
        {
            var tr = _clip.Tracks[ti];
            if (!tr.Enabled || AnimationClipEditOps.KeyCount(tr) == 0) continue;
            if (!keyCache.TryGetValue(ti, out var keys)) keyCache[ti] = keys = UnwrappedKeyComponents(tr);
            foreach (var kc in keys)
            {
                min = MathF.Min(min, MathF.Min(kc.X, MathF.Min(kc.Y, kc.Z))); max = MathF.Max(max, MathF.Max(kc.X, MathF.Max(kc.Y, kc.Z))); any = true;
            }
            var def = DefaultOf(tr);
            Vector3 prev = default; bool first = true;
            const int samples = 48;
            for (int i = 0; i <= samples; i++)
            {
                var c = SampleCurveComponents(tr, dur * i / samples, def, ref prev, ref first);
                if (!float.IsFinite(c.X) || !float.IsFinite(c.Y) || !float.IsFinite(c.Z)) continue;
                min = MathF.Min(min, MathF.Min(c.X, MathF.Min(c.Y, c.Z))); max = MathF.Max(max, MathF.Max(c.X, MathF.Max(c.Y, c.Z))); any = true;
            }
        }
        if (!any) return (-1f, 1f, false);
        if (max - min < 1e-4f) { float mid = (max + min) * 0.5f; return (mid - 1f, mid + 1f, true); }
        float pad = (max - min) * 0.12f;
        return (min - pad, max + pad, true);
    }

    private static float ValueToY(float value, RectF chart, float min, float max) => chart.Bottom - (value - min) / MathF.Max(1e-5f, max - min) * chart.H;
    private static float YToValue(float y, RectF chart, float min, float max) => min + (chart.Bottom - y) / MathF.Max(1f, chart.H) * (max - min);

    private void DrawCurvesCanvas(PaperUi ui, RectF r, int cid, RectF content, float propW, float W, float tx0Local, float tx1Local)
    {
        var t = ui.Theme; var dl = ui.DrawList;
        float propX = _rect.X + content.X;
        var contentWorld = new RectF(_rect.X + content.X, _rect.Y + content.Y, content.W, content.H);
        float tx0 = contentWorld.X + propW + 8f;
        float tx1 = _rect.X + W - 12f;
        float dur = MathF.Max(0.0001f, _clip.Duration);
        var input = new CanvasInput(ui); var mouse = input.Mouse;
        bool blocked = ui.HasBackdrop || ui.IsEditing;
        bool inContent = contentWorld.Contains(mouse) && !blocked;
        var chart = new RectF(tx0, contentWorld.Y + 14f, MathF.Max(24f, tx1 - tx0), MathF.Max(30f, contentWorld.H - 30f));

        var keyCache = new Dictionary<int, List<Vector3>>();
        List<Vector3> KeysOf(int ti)
        {
            if (!keyCache.TryGetValue(ti, out var list)) keyCache[ti] = list = UnwrappedKeyComponents(_clip.Tracks[ti]);
            return list;
        }
        var (min, max, any) = ComputeCurveRange(keyCache);

        bool HitCurvePoint(Vector2 m, out int hitTrack, out int hitKey, out int hitComp, out object hitRef)
        {
            hitTrack = -1; hitKey = -1; hitComp = 0; hitRef = null; float best = 81f;
            if (!any) return false;
            for (int i = 0; i < _clip.Tracks.Count; i++)
            {
                var tr = _clip.Tracks[i]; if (!tr.Enabled) continue;
                int n = AnimationClipEditOps.KeyCount(tr);
                var keys = KeysOf(i);
                for (int k = 0; k < n; k++)
                {
                    var c = keys[k]; float kx = TimeToX(AnimationClipEditOps.KeyTime(tr, k), tx0, tx1, dur);
                    for (int comp = 0; comp < 3; comp++)
                    {
                        float val = comp == 0 ? c.X : comp == 1 ? c.Y : c.Z;
                        float px = kx, py = ValueToY(val, chart, min, max);
                        float dx = m.X - px, dy = m.Y - py; float d2 = dx * dx + dy * dy;
                        if (d2 <= best) { best = d2; hitTrack = i; hitKey = k; hitComp = comp; hitRef = AnimationClipEditOps.KeyRef(tr, k); }
                    }
                }
            }
            return hitTrack >= 0;
        }

        if (inContent && input.KeyPressed(Key.Delete) && _keySelection.Count > 0) DeleteSelectedKeys();
        if (inContent && chart.Contains(mouse) && input.LeftPressed)
        {
            if (HitCurvePoint(mouse, out int hti, out _, out int hcomp, out object href))
            {
                if (input.DoubleClick)
                {
                    SelectKeyOnly(hti, href);
                    OpenKeyPopup(mouse.X - 10f, mouse.Y + 12f, hti, href);
                }
                else
                {
                    SelectKeyOnly(hti, href);
                    _curveDragging = true; _curveDragTrack = hti; _curveDragKey = href; _curveDragComp = hcomp;
                    _curveRangeFrozen = true; _curveRangeMin = min; _curveRangeMax = max;
                }
            }
            else
            {
                if (!input.Ctrl) _keySelection.Clear();
                _curveDragging = false; _curveRangeFrozen = false;
            }
        }
        if (_curveDragging)
        {
            if (input.LeftDown)
            {
                if (_clip != null && _curveDragTrack >= 0 && _curveDragTrack < _clip.Tracks.Count && _curveDragKey != null)
                {
                    var tr = _clip.Tracks[_curveDragTrack];
                    int ki = AnimationClipEditOps.IndexOfKeyRef(tr, _curveDragKey);
                    if (ki >= 0)
                    {
                        float nt = AnimationClipEditOps.SnapToFrame(_clip, XToTime(mouse.X, tx0, tx1, dur));
                        float nv = YToValue(mouse.Y, chart, _curveRangeMin, _curveRangeMax);
                        if (!float.IsFinite(nv)) nv = 0f;
                        nv = MathUtil.Clamp(nv, -100000f, 100000f);
                        var kv = AnimationClipEditOps.KeyValue(tr, ki);
                        if (AnimationClipEditOps.IsRotationTrack(tr))
                        {
                            var e = MathUtil.QuaternionToEuler(kv.Rotation);
                            if (_curveDragComp == 0) e.X = nv; else if (_curveDragComp == 1) e.Y = nv; else e.Z = nv;
                            AnimationClipEditOps.SetKeyValue(tr, ki, new AnimValue { Rotation = MathUtil.EulerToQuaternion(e) });
                        }
                        else
                        {
                            var v = kv.Vector;
                            if (_curveDragComp == 0) v.X = nv; else if (_curveDragComp == 1) v.Y = nv; else v.Z = nv;
                            AnimationClipEditOps.SetKeyValue(tr, ki, new AnimValue { Vector = v });
                        }
                        AnimationClipEditOps.SetKeyRefTime(_curveDragKey, nt);
                        AnimationClipEditOps.SortKeys(tr);
                        MarkDirty();
                    }
                }
            }
            else { _curveDragging = false; _curveRangeFrozen = false; }
        }
        _time = AnimationClipEditOps.ClampTime(_clip, _time);
        keyCache.Clear();
        if (!_curveRangeFrozen && !_curveDragging) (min, max, any) = ComputeCurveRange(keyCache);

        dl.PushClip(contentWorld);
        float span = MathF.Max(1f, tx1 - tx0);
        float step = NiceTimeStep(dur, span); float minor = step / 5f;
        int minorCount = (int)MathF.Floor(dur / minor + 1e-4f);
        for (int k = 1; k <= minorCount; k++)
        {
            float tm = k * minor; if (tm > dur + 1e-4f) break;
            bool major = MathF.Abs(tm / step - MathF.Round(tm / step)) < 1e-3f;
            float x = TimeToX(tm, tx0, tx1, dur);
            dl.DrawRect(x, chart.Y, 1f, chart.H, t.Border.WithAlpha(major ? 0.45f : 0.20f));
        }
        for (int g = 0; g <= 4; g++)
        {
            float gy = chart.Y + chart.H * g / 4f;
            dl.DrawRect(chart.X, gy, chart.W, 1f, t.Border.WithAlpha(g == 0 || g == 4 ? 0.45f : 0.22f));
            float val = YToValue(gy, chart, min, max);
            Canvas.Label(ui, val.ToString("0.##"), chart.X + 4f, gy + (g == 0 ? 3f : -14f), 80f, t.TextDisabled, 10f, false, true);
        }

        if (any)
        {
            dl.PushClip(chart);
            int pxCount = Math.Max(4, (int)(chart.W / 2f));
            for (int ti = 0; ti < _clip.Tracks.Count; ti++)
            {
                var tr = _clip.Tracks[ti];
                if (!tr.Enabled || AnimationClipEditOps.KeyCount(tr) == 0) continue;
                bool selTrack = ti == _selectedTrack;
                var def = DefaultOf(tr);
                var samples = new Vector3[pxCount + 1];
                Vector3 prevRot = default; bool firstRot = true;
                for (int i = 0; i <= pxCount; i++)
                    samples[i] = SampleCurveComponents(tr, dur * i / pxCount, def, ref prevRot, ref firstRot);
                for (int comp = 0; comp < 3; comp++)
                {
                    Color4 col = ComponentColor(t, comp);
                    if (!selTrack) col = col.WithAlpha(0.32f);
                    float th = selTrack ? 1.8f : 1.0f;
                    float prevX = 0f, prevY = 0f; bool hasPrev = false;
                    for (int i = 0; i <= pxCount; i++)
                    {
                        var c = samples[i];
                        float val = comp == 0 ? c.X : comp == 1 ? c.Y : c.Z;
                        if (!float.IsFinite(val)) { hasPrev = false; continue; }
                        float tm = dur * i / pxCount;
                        float x = TimeToX(tm, tx0, tx1, dur), y = ValueToY(val, chart, min, max);
                        if (hasPrev) Canvas.Line(dl, prevX, prevY, x, y, col, th);
                        prevX = x; prevY = y; hasPrev = true;
                    }
                }
            }
            for (int i = 0; i < _clip.Tracks.Count; i++)
            {
                var tr = _clip.Tracks[i]; if (!tr.Enabled) continue;
                int n = AnimationClipEditOps.KeyCount(tr);
                var keys = KeysOf(i);
                for (int k = 0; k < n; k++)
                {
                    var kr = AnimationClipEditOps.KeyRef(tr, k);
                    bool selKey = IsKeySelected(i, kr);
                    var c = keys[k];
                    float kx = TimeToX(AnimationClipEditOps.KeyTime(tr, k), tx0, tx1, dur);
                    for (int comp = 0; comp < 3; comp++)
                    {
                        float val = comp == 0 ? c.X : comp == 1 ? c.Y : c.Z;
                        float py = ValueToY(val, chart, min, max);
                        if (selKey) Canvas.Circle(dl, kx, py, 5.2f, t.Text);
                        Canvas.Circle(dl, kx, py, selKey ? 3.4f : 2.6f, ComponentColor(t, comp));
                        if (comp == 0) ui.PublishNamedRect($"key.{i}.{k}", new RectF(kx - 7f, py - 7f, 14f, 14f));
                    }
                }
            }
            dl.PopClip();
        }
        else
        {
            Canvas.Label(ui, "No animation curves — add a property and keyframes to see curves.", chart.X + 16f, chart.Y + 18f, MathF.Max(60f, chart.W - 32f), t.TextDim, 12f);
        }

        Color4 phColor = _record ? t.Danger : t.Text;
        float phx = TimeToX(_time, tx0, tx1, dur);
        if (phx >= tx0 - 1f && phx <= tx1 + 1f) dl.DrawRect(phx - 0.75f, chart.Y, 1.5f, chart.H, phColor);
        dl.PopClip();
    }

    // ================================================================ bottom tabs
    private void BuildBottomTabs(PaperUi ui, RectF tabs)
    {
        var t = ui.Theme;
        float x = tabs.X + 8f; float w = 88f;
        BuildTab(ui, "anim_tab_dopesheet", x, tabs, w, "Dopesheet", 0); x += w + 2f;
        BuildTab(ui, "anim_tab_curves", x, tabs, w, "Curves", 1);
    }

    private void BuildTab(PaperUi ui, string id, float x, RectF tabs, float w, string label, int mode)
    {
        var t = ui.Theme;
        var r = new RectF(x, tabs.Y + 2f, w, tabs.H - 2f);
        bool active = _viewMode == mode;
        var b = ui.Box(id).Name(id).Position(r.X, r.Y).Size(r.W, r.H).BackgroundColor(active ? t.PanelBg : UiColor.Transparent).Transition(UiProp.BackgroundColor, 0.09f);
        b.Hovered.BackgroundColor(active ? t.PanelBg : t.Hover).End();
        if (active) b.DrawForeground((dl, rr) => dl.DrawRect(rr.X, rr.Y, rr.W, 2f, t.Accent));
        b.Draw((dl, rr) =>
        {
            dl.PushClip(rr);
            Canvas.Label(ui, label, rr.X, Canvas.CenterY(ui, rr.Center.Y), rr.W, active ? t.Text : t.TextDim, 12f, active, false, 1);
            dl.PopClip();
        });
        b.OnClick(() =>
        {
            if (_viewMode == mode) return;
            _viewMode = mode; _boxSelecting = false; _draggingKeys = false; _curveDragging = false; _curveRangeFrozen = false;
        });
    }

    // ================================================================ overlays: clip menu
    private void BuildClipMenu(PaperUi ui)
    {
        if (!_clipMenuOpen) return;
        if (ui.IsKeyPressed(UiKey.Escape)) { _clipMenuOpen = false; _clipMenuScroll = 0f; return; }
        var t = ui.Theme;
        var clips = _app.Db.MainAssets.Where(a => a.Type == AssetType.AnimationClip).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        const float rowH = 26f;
        int shown = Math.Min(Math.Max(clips.Count, 1), 10);
        float w = MathF.Max(220f, _clipMenuW), h = shown * rowH + 8f + 9f + 32f + 6f;
        float x = Math.Clamp(_clipMenuX, 4f, MathF.Max(4f, ui.Width - w - 4f));
        float y = _clipMenuY;
        if (y + h > ui.Height - 4f) y = MathF.Max(4f, ui.Height - h - 4f);

        ui.Backdrop("anim_clipmenu.backdrop", () => { _clipMenuOpen = false; _clipMenuScroll = 0f; });
        using (ui.PopupPanel("anim_clipmenu", x, y, w, h).Name("popup.root").Enter())
        {
            float listH = h - 9f - 32f - 6f;
            float listW = w - 8f, listRectH = listH - 4f;
            float contentH = MathF.Max(listRectH, clips.Count * rowH + 4f);
            _clipMenuScroll = Math.Clamp(_clipMenuScroll, 0f, MathF.Max(0f, contentH - listRectH));
            var list = ui.Column("clip_list_scroll").Position(4f, 4f).Size(listW, listRectH).Clip().Scrollable(() => _clipMenuScroll, v => _clipMenuScroll = v, 40f);
            using (list.Enter())
            {
                ui.Box("clip_list_extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
                for (int i = 0; i < clips.Count; i++)
                {
                    var a = clips[i];
                    bool cur = a.Guid.Equals(CurrentClip.Guid, StringComparison.OrdinalIgnoreCase);
                    var row = ui.Box("clip_row." + i).Name("clipitem." + i).Position(0, 2f + i * rowH).Size(listW, rowH).Rounded(4f)
                        .BackgroundColor(cur ? t.SelectionSoft : UiColor.Transparent).Transition(UiProp.BackgroundColor, 0.08f);
                    row.Hovered.BackgroundColor(t.Hover).End();
                    string aname = a.Name; string guid = a.Guid;
                    row.OnClick(() => { _clipMenuScroll = 0f; _pendingOpenClip = new AssetRef(guid); _clipMenuOpen = false; });
                    row.Draw((dl, r) =>
                    {
                        dl.PushClip(r);
                        ui.DrawIcon("animator", r.X + 6f, r.Y + 6f, 14f, cur ? t.Accent : t.TextDim);
                        Canvas.Label(ui, aname, r.X + 26f, Canvas.CenterY(ui, r.Center.Y), r.W - 36f, t.Text, 12.5f);
                        dl.PopClip();
                    });
                }
                if (clips.Count == 0) ui.TextAt("clip_menu.empty", "No .anim clips in the project.", 12f, 8f, listW - 24f, t.TextDim, 12f);
            }
            float sy = h - 37f;
            ui.Box("clip_menu.sep").Position(6f, sy).Size(MathF.Max(4f, w - 12f), 1f).BackgroundColor(t.Border).IsNotInteractable();
            var settingsRow = ui.Box("clip_settings").Name("clip_settings").Position(4f, sy + 4f).Size(MathF.Max(4f, w - 8f), 26f).Rounded(4f).BackgroundColor(UiColor.Transparent);
            settingsRow.Hovered.BackgroundColor(t.Hover).End();
            settingsRow.OnClick(() =>
            {
                _clipMenuOpen = false; _clipMenuScroll = 0f;
                _clipSettingsX = _clipDropdownX; _clipSettingsY = _clipDropdownY; _clipSettingsOpen = true;
            });
            settingsRow.Draw((dl, r) =>
            {
                dl.PushClip(r);
                ui.DrawIcon("settings", r.X + 6f, r.Y + 6f, 14f, t.TextDim);
                Canvas.Label(ui, "Clip Settings…", r.X + 26f, Canvas.CenterY(ui, r.Center.Y), r.W - 36f, t.Text, 12.5f);
                dl.PopClip();
            });
        }
    }

    // ================================================================ overlay: clip settings
    private void BuildClipSettings(PaperUi ui)
    {
        if (!_clipSettingsOpen) return;
        if (_clip == null || ui.IsKeyPressed(UiKey.Escape)) { _clipSettingsOpen = false; return; }
        var t = ui.Theme;
        const float w = 304f, h = 286f;
        float x = Math.Clamp(_clipSettingsX, 4f, MathF.Max(4f, ui.Width - w - 4f));
        float y = MathF.Max(4f, MathF.Min(_clipSettingsY, ui.Height - h - 4f));
        ui.Backdrop("anim_clipsettings.backdrop", () => _clipSettingsOpen = false);
        using (ui.PopupPanel("anim_clipsettings", x, y, w, h).Name("popup.root").Enter())
        {
            float px = 12f, pw = w - 24f, py = 12f;
            ui.TextAt("clipsettings.title", "Clip Settings", px, py, pw, t.Text, 14f, true); py += 26f;

            ui.TextAt("clipsettings.name_lbl", "Name", px, py + 6f, 68f, t.TextDim);
            ui.TextField("anim_name", () => _clip.Name, s => { if (s != _clip.Name) { _clip.Name = s; MarkDirty(); } }, "Clip name").Position(px + 70f, py).Size(pw - 70f, 27f);
            py += 32f;

            ui.TextAt("clipsettings.dur_lbl", "Duration", px, py + 6f, 68f, t.TextDim);
            ui.NumericField("anim_duration", () => _clip.Duration, v =>
            {
                float nd = MathF.Max(0.01f, v);
                if (MathF.Abs(nd - _clip.Duration) > 1e-4f)
                {
                    _clip.Duration = nd; AnimationClipEditOps.ClampKeys(_clip);
                    if (_time > _clip.Duration) _time = _clip.Duration;
                    MarkDirty();
                }
            }, 0.01f, 0.01f, 600f, "0.00").Position(px + 70f, py).Size(pw - 70f, 27f);
            py += 32f;

            ui.Checkbox("anim_loop", () => _clip.Loop, v => { if (v != _clip.Loop) { _clip.Loop = v; MarkDirty(); } }, "Loop").Position(px, py + 3f);
            ui.TextAt("clipsettings.fps_lbl", "FPS", px + pw - 78f, py + 6f, 28f, t.TextDim);
            ui.NumericField("anim_fps", () => _clip.FrameRate, v => { if (MathF.Abs(v - _clip.FrameRate) > 1e-3f) { _clip.FrameRate = MathF.Max(1f, v); MarkDirty(); } }, 1f, 1f, 120f, "0").Position(px + pw - 48f, py).Size(48f, 27f);
            py += 34f;

            ui.TextAt("clipsettings.target_title", "Preview Target", px, py, pw, t.TextDim, t.SmallFontSize, true); py += 18f;
            var names = new List<string> { "(None)" };
            var scene = _app.State.Scene;
            if (scene != null) foreach (var o in scene.AllObjects()) names.Add(o.Name);
            int cur = 0; if (!string.IsNullOrEmpty(_previewTargetName)) { int i = names.FindIndex(n => n.Equals(_previewTargetName, StringComparison.Ordinal)); if (i > 0) cur = i; }
            ui.Dropdown("anim_target", () => cur, i =>
            {
                if (i >= 0 && i < names.Count)
                {
                    _previewTargetName = i <= 0 ? "" : names[i];
                    RefreshDefaults(); _seen.Clear(); _seenRoot = null;
                    _clipSettingsOpen = false;
                }
            }, names).Position(px, py).Size(pw, 27f);
            py += 34f;

            int resolved = 0; var root = ResolvePreviewRoot();
            if (root != null) foreach (var tr in _clip.Tracks) if (root.FindTransformByPath(tr.Path ?? "") != null) resolved++;
            string info = root == null ? "No preview target selected" : $"{resolved}/{_clip.Tracks.Count} path(s) resolve under '{root.Name}'";
            ui.TextAt("clipsettings.info", info, px, py, pw, root != null && resolved < _clip.Tracks.Count ? t.Warning : t.TextDim, t.SmallFontSize); py += 20f;
            ui.TextAt("clipsettings.stats", $"{_clip.Tracks.Count} tracks · {AnimationClipEditOps.TotalKeyCount(_clip)} keys · {AnimationClipEditOps.TotalFrames(_clip)} frames · {_clip.FrameRate:0.##} fps", px, py, pw, t.TextDisabled, t.SmallFontSize);
        }
    }

    // ================================================================ overlay: keyframe popup
    private void OpenKeyPopup(float screenX, float screenY, int track, object keyRef)
    {
        _keyPopupTrack = track; _keyPopupKey = keyRef;
        _keyPopupX = screenX; _keyPopupY = screenY; _keyPopupOpen = true;
    }

    private void CloseKeyPopup() { _keyPopupOpen = false; _keyPopupKey = null; _keyPopupTrack = -1; }

    private void BuildKeyPopup(PaperUi ui)
    {
        if (!_keyPopupOpen) return;
        if (_clip == null || _keyPopupTrack < 0 || _keyPopupTrack >= _clip.Tracks.Count || _keyPopupKey == null) { CloseKeyPopup(); return; }
        if (ui.IsKeyPressed(UiKey.Escape)) { CloseKeyPopup(); return; }
        var tr = _clip.Tracks[_keyPopupTrack];
        int ki = AnimationClipEditOps.IndexOfKeyRef(tr, _keyPopupKey);
        if (ki < 0) { CloseKeyPopup(); return; }
        var t = ui.Theme;
        const float w = 248f, h = 246f;
        float x = Math.Clamp(_keyPopupX, 4f, MathF.Max(4f, ui.Width - w - 4f));
        float y = Math.Clamp(_keyPopupY, 4f, MathF.Max(4f, ui.Height - h - 4f));
        ui.Backdrop("anim_keypopup.backdrop", CloseKeyPopup);
        using (ui.PopupPanel("anim_keypopup", x, y, w, h).Name("popup.root").Enter())
        {
            float px = 12f, pw = w - 24f, py = 10f;
            float kt = AnimationClipEditOps.KeyTime(tr, ki);
            ui.TextAt("key_header", "Keyframe", px, py, pw - 84f, t.Text, 13.5f, true);
            ui.TextAt("key_frame", $"frame {AnimationClipEditOps.FrameOf(_clip, kt)}", px + pw - 84f, py + 1f, 84f, t.TextDisabled, 11.5f, false, true, 2);
            py += 20f;
            ui.TextAt("key_track", $"{ObjectDisplayName(tr.Path ?? "")} : Transform.{AnimationClipEditOps.PropertyLabel(tr.Property)}", px, py, pw, t.TextDim, 11.2f); py += 18f;

            var val = AnimationClipEditOps.KeyValue(tr, ki);
            ui.TextAt("key_time_lbl", "Time (s)", px, py + 6f, 54f, t.TextDim);
            ui.NumericField("key_time", () => kt, v =>
            {
                float nt = AnimationClipEditOps.SnapToFrame(_clip, Math.Clamp(v, 0f, _clip.Duration));
                if (MathF.Abs(nt - kt) > 1e-4f)
                {
                    AnimationClipEditOps.SetKeyRefTime(_keyPopupKey, nt);
                    AnimationClipEditOps.SortKeys(tr);
                    MarkDirty();
                }
            }, 0.01f, 0f, _clip.Duration, "0.000").Position(px + 56f, py).Size(pw - 56f, 26f);
            py += 34f;

            if (AnimationClipEditOps.IsRotationTrack(tr))
            {
                ui.TextAt("key_rot_lbl", "Rotation (Euler°, XYZ)", px, py, pw, t.TextDim, t.SmallFontSize); py += 18f;
                var e = MathUtil.QuaternionToEuler(val.Rotation);
                void SetRot(int comp, float nv)
                {
                    int idx = AnimationClipEditOps.IndexOfKeyRef(tr, _keyPopupKey);
                    if (idx < 0) return;
                    var ee = MathUtil.QuaternionToEuler(AnimationClipEditOps.KeyValue(tr, idx).Rotation);
                    if (comp == 0) ee.X = nv; else if (comp == 1) ee.Y = nv; else ee.Z = nv;
                    AnimationClipEditOps.SetKeyValue(tr, idx, new AnimValue { Rotation = MathUtil.EulerToQuaternion(ee) });
                    MarkDirty();
                }
                ui.NumericField("key_rx", () => e.X, v => SetRot(0, v), 0.5f, -3600f, 3600f, "0.##", true, "X", t.Danger).Position(px, py).Size(pw, 25f);
                ui.NumericField("key_ry", () => e.Y, v => SetRot(1, v), 0.5f, -3600f, 3600f, "0.##", true, "Y", t.Success).Position(px, py + 29f).Size(pw, 25f);
                ui.NumericField("key_rz", () => e.Z, v => SetRot(2, v), 0.5f, -3600f, 3600f, "0.##", true, "Z", t.Accent).Position(px, py + 58f).Size(pw, 25f);
                py += 88f;
            }
            else
            {
                ui.TextAt("key_val_lbl", "Value (XYZ)", px, py, pw, t.TextDim, t.SmallFontSize); py += 18f;
                void SetVec(int comp, float nv)
                {
                    int idx = AnimationClipEditOps.IndexOfKeyRef(tr, _keyPopupKey);
                    if (idx < 0) return;
                    var v = AnimationClipEditOps.KeyValue(tr, idx).Vector;
                    if (comp == 0) v.X = nv; else if (comp == 1) v.Y = nv; else v.Z = nv;
                    AnimationClipEditOps.SetKeyValue(tr, idx, new AnimValue { Vector = v });
                    MarkDirty();
                }
                ui.NumericField("key_vx", () => val.Vector.X, v => SetVec(0, v), 0.01f, -1e6f, 1e6f, "0.###", true, "X", t.Danger).Position(px, py).Size(pw, 25f);
                ui.NumericField("key_vy", () => val.Vector.Y, v => SetVec(1, v), 0.01f, -1e6f, 1e6f, "0.###", true, "Y", t.Success).Position(px, py + 29f).Size(pw, 25f);
                ui.NumericField("key_vz", () => val.Vector.Z, v => SetVec(2, v), 0.01f, -1e6f, 1e6f, "0.###", true, "Z", t.Accent).Position(px, py + 58f).Size(pw, 25f);
                py += 88f;
            }
            Eui.ButtonAt(ui, "anim_del_key2", new RectF(px, py, pw, 27f), "Delete Key", () => { DeleteSelectedKeys(); CloseKeyPopup(); }, ButtonVariant.Default, "trash");
        }
    }

    // ================================================================ overlay: add property browser
    private sealed class AddPropObj { public string Path = ""; public string Name = ""; public int Depth; }

    private static List<AddPropObj> CollectAddPropertyObjects(GameObject root)
    {
        var list = new List<AddPropObj>();
        if (root == null) return list;
        list.Add(new AddPropObj { Path = "", Name = root.Name, Depth = 0 });
        void Walk(GameObject go, string prefix, int depth)
        {
            foreach (var c in go.Children)
            {
                if (list.Count >= 80) return;
                string p = string.IsNullOrEmpty(prefix) ? c.Name : prefix + "/" + c.Name;
                list.Add(new AddPropObj { Path = p, Name = c.Name, Depth = depth });
                if (c.Children.Count > 0) Walk(c, p, depth + 1);
            }
        }
        Walk(root, "", 1);
        return list;
    }

    private void OpenAddPropertyPopup(float screenX, float screenY)
    {
        _addPropX = screenX; _addPropY = screenY;
        _addPropSearch = ""; _addPropScroll = 0f; _addPropOpen = true;
    }

    private void BuildAddPropertyPopup(PaperUi ui)
    {
        if (!_addPropOpen) return;
        if (_clip == null || ui.IsKeyPressed(UiKey.Escape)) { _addPropOpen = false; return; }
        var t = ui.Theme;
        const float w = 336f, h = 324f;
        float x = Math.Clamp(_addPropX, 4f, MathF.Max(4f, ui.Width - w - 4f));
        float y = Math.Clamp(_addPropY, 4f, MathF.Max(4f, ui.Height - h - 4f));
        ui.Backdrop("anim_addprop.backdrop", () => _addPropOpen = false);
        using (ui.PopupPanel("anim_addprop", x, y, w, h).Name("popup.root").Enter())
        {
            var root = ResolvePreviewRoot();
            ui.IconAt("at_title.icon", "plus", 12f, 12f, 14f, t.Accent);
            ui.TextAt("at_title", "Add Property", 32f, 10f, w - 44f, t.Text, 14f, true);
            ui.TextField("at_search", () => _addPropSearch, v => _addPropSearch = v, "Search property or object…").Position(10f, 34f).Size(w - 20f, 28f);
            float listX = 4f, listY = 70f, listW = w - 8f, listH = MathF.Max(40f, h - 80f);
            if (root == null)
            {
                Paragraph(ui, "at_notarget", "No preview target. Select a scene object and click the crosshair button next to the clip name.", 12f, 84f, w - 24f, t.TextDim, 12f);
                return;
            }
            var objs = CollectAddPropertyObjects(root);
            string query = (_addPropSearch ?? "").Trim().ToLowerInvariant();
            var entries = new List<(int Obj, AnimPropertyKind Kind, string Id, string Label)>();
            for (int oi = 0; oi < objs.Count; oi++)
            {
                var o = objs[oi];
                string pathText = string.IsNullOrEmpty(o.Path) ? root.Name : o.Path;
                for (int pk = 0; pk < 3; pk++)
                {
                    var kind = pk == 0 ? AnimPropertyKind.LocalPosition : pk == 1 ? AnimPropertyKind.LocalRotation : AnimPropertyKind.LocalScale;
                    string propLabel = kind == AnimPropertyKind.LocalPosition ? "Position" : kind == AnimPropertyKind.LocalRotation ? "Rotation" : "Scale";
                    if (query.Length > 0)
                    {
                        string hay = ($"{propLabel} {AnimPropertyTarget.KindToProperty(kind)} transform {pathText} {o.Name}").ToLowerInvariant();
                        if (!hay.Contains(query)) continue;
                    }
                    string id = oi == 0
                        ? (kind == AnimPropertyKind.LocalPosition ? "at_pos" : kind == AnimPropertyKind.LocalRotation ? "at_rot" : "at_scale")
                        : (kind == AnimPropertyKind.LocalPosition ? "at_pos." + oi : kind == AnimPropertyKind.LocalRotation ? "at_rot." + oi : "at_scale." + oi);
                    entries.Add((oi, kind, id, propLabel));
                }
            }
            const float rowH = 26f;
            float contentH = MathF.Max(listH, entries.Count * rowH + 8f);
            _addPropScroll = Math.Clamp(_addPropScroll, 0f, MathF.Max(0f, contentH - listH));
            var list = ui.Column("at_list").Position(listX, listY).Size(listW, listH).Clip().Scrollable(() => _addPropScroll, v => _addPropScroll = v, 40f);
            using (list.Enter())
            {
                ui.Box("at_extent").Position(0, 0).Size(1f, contentH).IsNotInteractable();
                if (entries.Count == 0) ui.TextAt("at_empty", "No matching property.", 12f, 6f, listW - 24f, t.TextDim, 12f);
                for (int ei = 0; ei < entries.Count; ei++)
                {
                    var e = entries[ei]; var o = objs[e.Obj];
                    int trIdx = AnimationClipEditOps.FindTrack(_clip, o.Path, e.Kind);
                    bool exists = trIdx >= 0;
                    Color4 kc = KindColor(t, AnimPropertyTarget.KindToProperty(e.Kind));
                    var row = ui.Box(e.Id).Name(e.Id).Position(2f, 4f + ei * rowH).Size(MathF.Max(20f, w - 12f), rowH).Rounded(4f).BackgroundColor(UiColor.Transparent).Transition(UiProp.BackgroundColor, 0.08f);
                    row.Hovered.BackgroundColor(exists ? t.Hover.WithAlpha(0.45f) : t.Hover).End();
                    row.Tooltip(exists ? "Already animated — click to select its track" : "Add track with a key at time 0 holding the current value");
                    string elabel = e.Label; var kind = e.Kind; string opath = o.Path; int objidx = e.Obj; int tidx = trIdx;
                    row.OnClick(() =>
                    {
                        if (exists) _selectedTrack = tidx;
                        else AddTrack(opath, kind);
                        _addPropOpen = false;
                    });
                    float indent = MathF.Min(4, Math.Max(0, o.Depth)) * 8f;
                    string pathLabel = string.IsNullOrEmpty(o.Path) ? "(self)" : o.Path;
                    row.Draw((dl, r) =>
                    {
                        dl.PushClip(r);
                        Canvas.Circle(dl, r.X + 10f, r.Center.Y, 3f, exists ? kc.WithAlpha(0.45f) : kc);
                        Canvas.Label(ui, elabel, r.X + 20f + indent, Canvas.CenterY(ui, r.Center.Y), 70f, exists ? t.TextDim : t.Text, 12f, true);
                        float pathX = r.X + 20f + indent + 74f;
                        float pathW = r.Right - pathX - (exists ? 68f : 6f);
                        if (pathW > 20f) Canvas.Label(ui, pathLabel, pathX, Canvas.CenterY(ui, r.Center.Y), pathW, t.TextDim, 11.5f);
                        if (exists) Canvas.Label(ui, "animated", r.Right - 68f, Canvas.CenterY(ui, r.Center.Y), 62f, t.TextDisabled, 10.5f, false, false, 2);
                        dl.PopClip();
                    });
                }
            }
        }
    }

    /// <summary>Path of <paramref name="go"/> relative to <paramref name="root"/> ("" = root itself), or null when not below it.</summary>
    private static string RelativePathUnder(GameObject root, GameObject go)
    {
        if (root == null || go == null) return null;
        if (go == root) return "";
        var parts = new List<string>();
        for (var cur = go; cur != null && cur != root; cur = cur.Parent) parts.Add(cur.Name);
        if (parts.Count == 0) return null;
        var top = go; while (top.Parent != null && top != root) top = top.Parent;
        if (top != root) return null;
        parts.Reverse();
        return string.Join("/", parts);
    }
}

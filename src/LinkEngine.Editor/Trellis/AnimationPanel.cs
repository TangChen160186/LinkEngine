using System.Numerics;
using LinkEngine.Animation;
using LinkEngine.Assets;
using LinkEngine.Core;
using LinkEngine.Runtime;
using LinkEngine.Scene;
using LinkEngine.UI.Foundation;
using LinkEngine.UI.Trellis;

namespace LinkEngine.Editor;

/// <summary>
/// Trellis Unity-style Animation window: preview / record / transport toolbar, clip selector + timecode ruler, animated
/// property list with per-track enable / remove / Add Property, Dope Sheet / Curves timeline and overlay popups for the
/// clip menu, clip settings, keyframe editor and Add Property browser.
/// </summary>
public sealed class AnimationPanel : EditorPanel
{
    private AssetRef CurrentClip { get; set; }
    private AnimationClipData _clip;
    private bool _dirty; private double _dirtyTime;
    private bool _playing; private float _time;
    private bool _preview = true;
    private bool _record;
    private string _previewTargetName = "";
    private readonly Dictionary<(string Path, AnimPropertyKind Kind), AnimValue> _defaults = new();

    // view state
    private int _viewMode; // 0 = Dope Sheet, 1 = Curves

    // selection
    private sealed class KeySelection { public int Track; public object Key; }
    private readonly List<KeySelection> _keySelection = new();
    private int _selectedTrack = -1;

    // dope sheet drag / box select
    private bool _draggingKeys; private float _dragStartRawTime; private int _dragLastDeltaFrames; private bool _dragMoved;
    private readonly Dictionary<object, float> _dragOrig = new();
    private int _dragClickedTrack = -1; private object _dragClickedKey;
    private bool _boxSelecting; private Vector2 _boxStart, _boxCur; private bool _boxMoved, _boxAdditive;
    private bool _scrubbing;

    // curves drag
    private bool _curveDragging; private object _curveDragKey; private int _curveDragTrack = -1; private int _curveDragComp;
    private bool _curveRangeFrozen; private float _curveRangeMin, _curveRangeMax;

    // record snapshot
    private struct TransformSnapshot { public Vector3 Position; public Quaternion Rotation; public Vector3 Scale; }
    private readonly Dictionary<Transform, TransformSnapshot> _seen = new();
    private GameObject _seenRoot;

    // layout / hits
    private const float Row1H = 32f, Row2H = 28f, TabsH = 26f, RowH = 26f, TopPad = 6f;
    private UiRect _size, _contentRect, _tabsRect;
    private float _propW = 260f, _viewH = 300f;
    private readonly Dictionary<string, UiRect> _hits = new(); // sheet-body-local rects
    private UiRect _keyPopupAnchor, _addPropAnchor, _clipAnchor;

    // persistent children
    private readonly Button _bPreview;
    private readonly IconButton _bRecord, _bFirst, _bPrev, _bPlay, _bNext, _bLast, _bTargetPick, _bAddKey;
    private readonly NumericField _frameField;
    private readonly ClipDropdown _clipButton;
    private readonly RulerWidget _ruler;
    private readonly ScrollView _sheetScroll; private readonly SheetBody _sheetBody;
    private readonly Button _tabDope, _tabCurves;

    // overlays
    private OverlayHandle _clipMenuHandle, _clipSettingsHandle, _keyPopupHandle, _addPropHandle;
    private int _keyPopupTrack = -1; private object _keyPopupKey;
    private AssetRef _pendingOpenClip = AssetRef.None;

    public AnimationPanel(EditorApplication app) : base(app)
    {
        Name = "animation.root"; ClipChildren = true;
        _bPreview = new Button("Preview", TogglePreview, ButtonVariant.Primary) { Name = "anim_preview", FontSize = 12.5f };
        _bRecord = new IconButton("record", () => SetRecord(!_record), false) { Name = "anim_record", IconSize = 11.5f, Tint = app.Ui.Theme.Danger };
        _bFirst = new IconButton("frame-first", () => GoToFrame(0), false) { Name = "anim_first_frame", IconSize = 14f };
        _bPrev = new IconButton("frame-prev", () => StepFrame(-1), false) { Name = "anim_prev_frame", IconSize = 14f };
        _bPlay = new IconButton("play", TogglePlay, false) { Name = "anim_play", IconSize = 14f };
        _bNext = new IconButton("frame-next", () => StepFrame(+1), false) { Name = "anim_next_frame", IconSize = 14f };
        _bLast = new IconButton("frame-last", () => GoToFrame(_clip != null ? AnimationClipEditOps.TotalFrames(_clip) : 0), false) { Name = "anim_last_frame", IconSize = 14f };
        _frameField = new NumericField { Name = "anim_frame", Speed = 0.35f, Min = 0f, Max = 100000f, Format = "0" };
        _frameField.BindValue(() => _clip != null ? AnimationClipEditOps.FrameOf(_clip, _time) : 0f, v =>
        {
            if (_clip == null) return;
            int total = AnimationClipEditOps.TotalFrames(_clip);
            int nf = Math.Clamp((int)MathF.Round(v), 0, Math.Max(0, total));
            if (nf != AnimationClipEditOps.FrameOf(_clip, _time)) { _playing = false; _time = AnimationClipEditOps.FrameTime(_clip, nf); }
        });
        _clipButton = new ClipDropdown(this) { Name = "anim_clip_dropdown" };
        _bTargetPick = new IconButton("locate", SetTargetFromSelection, false) { Name = "anim_target_pick", IconSize = 14f };
        _bAddKey = new IconButton("key-add", AddKeyAtPlayhead, false) { Name = "anim_add_key", IconSize = 15f };
        _bAddKey.BindEnabled(() => _clip != null && _clip.Tracks.Count > 0);
        _ruler = new RulerWidget(this) { Name = "anim_ruler" };
        _sheetBody = new SheetBody(this);
        _sheetScroll = new ScrollView(_sheetBody) { Name = "anim_sheet" };
        _tabDope = new Button("Dopesheet", () => SetViewMode(0), ButtonVariant.Primary) { Name = "anim_tab_dopesheet", FontSize = 12f };
        _tabCurves = new Button("Curves", () => SetViewMode(1), ButtonVariant.Default) { Name = "anim_tab_curves", FontSize = 12f };
        AddRange(_bPreview, _bRecord, _bFirst, _bPrev, _bPlay, _bNext, _bLast, _frameField, _clipButton, _bTargetPick, _bAddKey, _ruler, _sheetScroll, _tabDope, _tabCurves);
    }

    // ================================================================ public state
    public bool IsRecording => _record;
    public float PlayheadTime => _time;
    public bool IsPlayingPreview => _playing;
    public bool IsPreviewEnabled => _preview;
    public bool IsCurvesView => _viewMode == 1;
    public int SelectedKeyCount => _keySelection.Count;
    public int SelectedTrackIndex => _selectedTrack;

    public void SetCurvesView(bool curves) => SetViewMode(curves ? 1 : 0);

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

    private void SetViewMode(int mode)
    {
        if (_viewMode == mode) return;
        _viewMode = mode; _boxSelecting = false; _draggingKeys = false; _curveDragging = false; _curveRangeFrozen = false;
        _sheetScroll.ScrollY = 0f; InvalidateLayout();
    }

    public bool HasClip => !CurrentClip.IsEmpty;
    // ================================================================ open / save
    public void OpenFirstAvailable()
    {
        var a = App.Db.MainAssets.FirstOrDefault(x => x.Type == AssetType.AnimationClip && x.Name.Equals("PropAnim", StringComparison.OrdinalIgnoreCase))
             ?? App.Db.MainAssets.FirstOrDefault(x => x.Type == AssetType.AnimationClip);
        if (a != null) OpenClip(new AssetRef(a.Guid));
    }

    public void OpenClip(AssetRef r)
    {
        if (r.IsEmpty) return;
        if (_dirty && !CurrentClip.IsEmpty) Save();
        var clip = App.Db.LoadClip(r); if (clip == null) { St.Hint("Failed to load animation clip"); return; }
        ClosePopups();
        CurrentClip = r; _clip = clip; _dirty = false; _playing = false; _time = 0f;
        _selectedTrack = -1; _keySelection.Clear(); _draggingKeys = false; _dragOrig.Clear(); _dragClickedKey = null; _scrubbing = false;
        _boxSelecting = false; _boxMoved = false; _curveDragging = false; _curveRangeFrozen = false; _curveDragKey = null;
        _record = false; _seen.Clear(); _seenRoot = null;
        _viewMode = 0; _sheetScroll.ScrollY = 0f;
        _keyPopupTrack = -1; _keyPopupKey = null; _pendingOpenClip = AssetRef.None;
        AutoPickTarget(); RefreshDefaults();
        St.Workspace.OpenPanel("animation", "center"); St.Workspace.ActivatePanel("animation");
        St.Hint($"Opened animation clip '{clip.Name}'");
        InvalidateLayout();
    }

    private void ClosePopups()
    {
        _clipMenuHandle?.Close(); _clipMenuHandle = null;
        _clipSettingsHandle?.Close(); _clipSettingsHandle = null;
        _keyPopupHandle?.Close(); _keyPopupHandle = null;
        _addPropHandle?.Close(); _addPropHandle = null;
    }

    private void MarkDirty() { _dirty = true; _dirtyTime = EngineTime.TotalTime; }

    private void Save()
    {
        if (_clip == null || CurrentClip.IsEmpty) return;
        if (string.IsNullOrWhiteSpace(_clip.Name)) _clip.Name = "Animation";
        App.Db.SaveAnimationClip(CurrentClip.Guid, _clip);
        _dirty = false;
        RebuildDependentPreviews();
    }

    private void RebuildDependentPreviews()
    {
        _seen.Clear(); _seenRoot = null;
        var st = St; if (st.Scene == null || st.IsPlaying) return;
        var guid = CurrentClip.Guid; bool any = false;
        foreach (var go in st.Scene.AllObjects())
        {
            var ac = go.GetComponent<AnimatorComponent>(); if (ac == null || ac.PreviewRuntime == null) continue;
            var ctrl = App.Db.LoadController(ac.ControllerRef); if (ctrl == null) continue;
            if (ctrl.Layers.SelectMany(l => l.States).Any(s => AssetRef.Parse(s.Clip).Guid.Equals(guid, StringComparison.OrdinalIgnoreCase))) { ac.PreviewRuntime = null; any = true; }
        }
        if (!any) return;
        ApplyDefaults();
        RuntimeWorld.EnsurePreviewAnimators(st.Scene, App.Db);
    }

    private void AutoPickTarget()
    {
        _previewTargetName = "";
        var scene = St.Scene; if (scene == null) return;
        var guid = CurrentClip.Guid;
        foreach (var go in scene.AllObjects())
        {
            var ac = go.GetComponent<AnimatorComponent>(); if (ac == null) continue;
            var ctrl = App.Db.LoadController(ac.ControllerRef); if (ctrl == null) continue;
            if (ctrl.Layers.SelectMany(l => l.States).Any(s => AssetRef.Parse(s.Clip).Guid.Equals(guid, StringComparison.OrdinalIgnoreCase))) { _previewTargetName = go.Name; return; }
        }
        var sel = St.SelectedObject;
        if (sel != null) _previewTargetName = sel.Name;
        else if (scene.RootObjects.Count > 0) _previewTargetName = scene.RootObjects[0].Name;
    }

    private GameObject ResolvePreviewRoot() => string.IsNullOrEmpty(_previewTargetName) ? null : St.Scene?.FindByName(_previewTargetName);

    private void SetTargetFromSelection()
    {
        var sel = St.SelectedObject;
        if (sel == null) { St.Hint("Select an object in the Hierarchy or Scene view first"); return; }
        _previewTargetName = sel.Name;
        RefreshDefaults(); _seen.Clear(); _seenRoot = null;
        St.Hint($"Animation preview target: {sel.Name}");
    }

    public bool SuppressesAnimatorPreview(GameObject animatorGo)
    {
        if (!_preview || _clip == null || animatorGo == null) return false;
        if (St.IsPlaying) return false;
        if (!St.Workspace.IsPanelOpen("animation")) return false;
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
            WriteTransform(xf, kind.Value, DefaultOf(tr));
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
        var st = St;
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

    public void TickPreview(LinkEngine.Scene.Scene scene, float dt)
    {
        if (!_pendingOpenClip.IsEmpty)
        {
            var next = _pendingOpenClip; _pendingOpenClip = AssetRef.None;
            if (scene != null && St.Workspace.IsPanelOpen("animation")) { OpenClip(next); return; }
        }
        if (_clip == null || scene == null) return;
        if (!St.Workspace.IsPanelOpen("animation")) { _seen.Clear(); _seenRoot = null; return; }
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
        if (_dirty && !Ui.LeftDown && !Ui.IsEditing && EngineTime.TotalTime - _dirtyTime > 0.4) Save();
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
        _draggingKeys = false; MarkDirty(); InvalidateLayout();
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
            if (_keyPopupTrack == t) _keyPopupTrack = -1; else if (_keyPopupTrack > t) _keyPopupTrack--;
            _draggingKeys = false; _boxSelecting = false; _curveDragging = false; MarkDirty();
            InvalidateLayout();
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

    private void TogglePreview()
    {
        _preview = !_preview; _seen.Clear(); _seenRoot = null;
        if (_preview) RefreshDefaults();
        St.Hint(_preview ? "Animation preview ON" : "Animation preview OFF");
    }

    private void TogglePlay()
    {
        _playing = !_playing;
        if (_playing && _clip != null && !_clip.Loop && _time >= _clip.Duration - 1e-4f) _time = 0f;
    }

    // ================================================================ Record mode
    private void SetRecord(bool on)
    {
        if (on && _clip == null) return;
        _record = on;
        _seen.Clear(); _seenRoot = null;
        if (_record) CaptureSeen();
        St.Hint(_record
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
        InvalidateLayout();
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
        InvalidateLayout();
    }

    // ================================================================ time helpers
    private static float TimeToX(float time, float tx0, float tx1, float dur) => tx0 + Math.Clamp(time, 0f, dur) / dur * (tx1 - tx0);
    private static float XToTime(float x, float tx0, float tx1, float dur) => Math.Clamp((x - tx0) / MathF.Max(1f, tx1 - tx0), 0f, 1f) * dur;
    private static float XToTimeRaw(float x, float tx0, float tx1, float dur) => (x - tx0) / MathF.Max(1f, tx1 - tx0) * dur;

    private string FullPathLabel(string path) => string.IsNullOrEmpty(path) ? "(Preview target itself)" : path;

    private string ObjectDisplayName(string path)
    {
        if (string.IsNullOrEmpty(path)) return ResolvePreviewRoot()?.Name ?? "(Self)";
        int i = path.LastIndexOf('/'); return i >= 0 ? path[(i + 1)..] : path;
    }

    private string TrackLabel(AnimPropertyTrackData tr) => $"{ObjectDisplayName(tr.Path ?? "")} : Transform.{AnimationClipEditOps.PropertyLabel(tr.Property)}";

    private static UiColor KindColor(UiTheme t, string property) => property switch
    {
        AnimProperties.LocalPosition => t.Accent,
        AnimProperties.LocalRotation => t.Warning,
        _ => t.Success
    };

    private static UiColor ComponentColor(UiTheme t, int comp) => comp == 0 ? t.Danger : comp == 1 ? t.Success : t.Accent;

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

    private float ComputedPropW(float W) => Math.Clamp(W * 0.32f, 220f, 340f);
    private float ContentHeight()
    {
        if (_clip == null) return 0f;
        if (_viewMode == 0) return MathF.Max(_viewH, TopPad + _clip.Tracks.Count * RowH + 8f + 28f + 14f);
        return MathF.Max(120f, _viewH);
    }

    // ================================================================ layout
    protected override void OnLayout(UiRect s)
    {
        _size = s; float W = s.W, H = s.H;
        bool hasClip = _clip != null;
        foreach (var w in new Widget[] { _bPreview, _bRecord, _bFirst, _bPrev, _bPlay, _bNext, _bLast, _frameField, _clipButton, _bTargetPick, _bAddKey, _ruler, _sheetScroll, _tabDope, _tabCurves }) w.IsVisible = hasClip;
        if (!hasClip) return;
        PruneSelection();
        _time = AnimationClipEditOps.ClampTime(_clip, _time);
        _propW = ComputedPropW(W);
        _contentRect = new UiRect(0, Row1H + Row2H, W, MathF.Max(40f, H - Row1H - Row2H - TabsH));
        _viewH = _contentRect.H;
        _tabsRect = new UiRect(0, H - TabsH, W, TabsH);
        float cy = Row1H * 0.5f;
        Place(_bPreview, 8f, cy - 13f, 76f, 26f);
        Place(_bRecord, 92f, cy - 14f, 28f, 28f);
        Place(_bFirst, 128f, cy - 14f, 28f, 28f);
        Place(_bPrev, 158f, cy - 14f, 28f, 28f);
        Place(_bPlay, 188f, cy - 14f, 28f, 28f);
        Place(_bNext, 218f, cy - 14f, 28f, 28f);
        Place(_bLast, 248f, cy - 14f, 28f, 28f);
        int total = AnimationClipEditOps.TotalFrames(_clip);
        _frameField.Max = Math.Max(0, total);
        Place(_frameField, 282f, cy - 12f, 74f, 24f);
        float iconW = 62f;
        float clipY = Row1H + 3f;
        Place(_clipButton, 1f, clipY, MathF.Max(40f, _propW - iconW - 2f), Row2H - 7f);
        Place(_bTargetPick, _propW - iconW, Row1H + 2f, 28f, Row2H - 4f);
        Place(_bAddKey, _propW - 28f, Row1H + 2f, 28f, Row2H - 4f);
        Place(_ruler, _propW, Row1H, MathF.Max(1f, W - _propW), Row2H);
        Place(_sheetScroll, _contentRect.X, _contentRect.Y, _contentRect.W, _contentRect.H);
        SetSlotQuiet(_sheetBody, _contentRect.W, ContentHeight());
        Place(_tabDope, 8f, _tabsRect.Y + 2f, 88f, TabsH - 2f);
        Place(_tabCurves, 98f, _tabsRect.Y + 2f, 88f, TabsH - 2f);
    }

    private void SetSlotQuiet(Widget child, float w, float h)
    {
        // Body height is derived in MeasureCore; nothing else to do here.
    }

    private void SyncToolbarState()
    {
        _bPreview.Variant = _preview ? ButtonVariant.Primary : ButtonVariant.Default;
        _bRecord.Toggled = _record;
        _bPlay.Toggled = _playing;
        _bPlay.Icon = _playing ? "pause" : "play";
        _tabDope.Variant = _viewMode == 0 ? ButtonVariant.Primary : ButtonVariant.Flat;
        _tabCurves.Variant = _viewMode == 1 ? ButtonVariant.Primary : ButtonVariant.Flat;
    }

    public override void OnTick(float dt) { base.OnTick(dt); SyncToolbarState(); }

    // ================================================================ panel background paint
    protected override void OnPaintPanel(UiPainter p)
    {
        var t = T; float W = _size.W, H = _size.H;
        p.FillRect(Bounds, t.PanelBg);
        if (_clip == null)
        {
            float cy = H * 0.36f;
            p.DrawIcon("animator", Bounds.X + W * 0.5f - 26f, Bounds.Y + cy - 30f, 52f, t.TextDim.WithAlpha(0.6f));
            p.Label("Animation", Bounds.X, CY(Bounds.Y + cy + 34f, t.HeaderFontSize, bold: true), W, t.TextDim, t.HeaderFontSize, true, false, 1);
            p.Label("Create or open a .anim clip to edit its property tracks and keyframes.", Bounds.X, CY(Bounds.Y + cy + 64f, t.SmallFontSize + 1f), W, t.TextDisabled, t.SmallFontSize + 1f, false, false, 1);
            return;
        }
        if (_dirty && !Ui.LeftDown && !Ui.IsEditing && EngineTime.TotalTime - _dirtyTime > 0.4) Save();
        p.FillRect(new UiRect(Bounds.X, Bounds.Y, W, Row1H), t.PanelAlt);
        p.FillRect(new UiRect(Bounds.X, Bounds.Y + Row1H - 1f, W, 1f), t.Border);
        p.FillRect(new UiRect(Bounds.X, Bounds.Y + Row1H, W, Row2H), t.PanelAlt);
        p.FillRect(new UiRect(Bounds.X, Bounds.Y + Row1H + Row2H - 1f, W, 1f), t.Border);
        var tabs = new UiRect(Bounds.X + _tabsRect.X, Bounds.Y + _tabsRect.Y, _tabsRect.W, _tabsRect.H);
        p.FillRect(tabs, t.PanelAlt); p.FillRect(new UiRect(tabs.X, tabs.Y, tabs.W, 1f), t.Border);
        // separators in row1/row2
        p.FillRect(Bounds.X + 86f, Bounds.Y + 5f, 1f, Row1H - 10f, t.Border);
        p.FillRect(Bounds.X + 124f, Bounds.Y + 5f, 1f, Row1H - 10f, t.Border);
        if (_dirty) p.FillRect(Bounds.X + 364f, Bounds.Y + Row1H * 0.5f - 3.2f, 6.4f, 6.4f, t.Warning, 3.2f);
    }

    // ================================================================ ruler widget
    private sealed class RulerWidget : Widget
    {
        private readonly AnimationPanel _p;
        public RulerWidget(AnimationPanel p) { _p = p; }
        protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, c.HeightBounded ? c.MaxHeight : 0f);
        protected override void OnPaint(UiPainter p) => _p.PaintRuler(this, p);
        public override void OnPointerPressed(PointerEvent e) => _p.RulerPressed(this, e);
        public override void OnPointerMove(PointerEvent e) => _p.RulerMoved(this, e);
        public override void OnPointerReleased(PointerEvent e) => _p.RulerReleased(this, e);
    }

    private void RulerTx(out float tx0, out float tx1)
    {
        tx0 = 8f; tx1 = MathF.Max(20f, _ruler.Bounds.W - 12f);
    }

    private void PaintRuler(RulerWidget ruler, UiPainter p)
    {
        var t = T; var r = ruler.Bounds; if (_clip == null) return;
        float dur = MathF.Max(0.0001f, _clip.Duration);
        float tx0, tx1; RulerTx(out tx0, out tx1);
        float XOf(float tm) => TimeToX(tm, tx0, tx1, dur);
        p.PushClip(r);
        float span = MathF.Max(1f, tx1 - tx0);
        float step = NiceTimeStep(dur, span); float minor = step / 5f;
        int minorCount = (int)MathF.Floor(dur / minor + 1e-4f);
        for (int k = 1; k <= minorCount; k++)
        {
            float tm = k * minor; if (tm > dur + 1e-4f) break;
            bool major = MathF.Abs(tm / step - MathF.Round(tm / step)) < 1e-3f;
            float x = r.X + XOf(tm);
            p.FillRect(x, r.Bottom - (major ? 8f : 4f), 1f, major ? 8f : 4f, major ? t.BorderStrong : t.Border);
        }
        p.FillRect(r.X + tx0, r.Bottom - 8f, 1f, 8f, t.BorderStrong);
        int labelCount = (int)MathF.Floor(dur / step + 1e-3f);
        for (int k = 0; k <= labelCount; k++)
        {
            float tm = k * step; if (tm > dur + 1e-3f) break;
            float x = r.X + XOf(tm);
            if (k > 0) p.FillRect(x, r.Bottom - 8f, 1f, 8f, t.BorderStrong);
            string lab = FormatTimeLabel(tm, step);
            float lx = MathF.Min(x + 3f, r.Right - 44f);
            if (lx >= r.X + tx0 - 2f) p.Label(lab, lx, r.Y + 5f, 44f, t.TextDim, 10.8f, false, true);
        }
        UiColor phColor = _record ? t.Danger : t.Text;
        float phx = r.X + XOf(_time);
        if (phx >= r.X + tx0 - 1f && phx <= r.X + tx1 + 1f)
        {
            p.FillRect(phx - 0.75f, r.Y + 1f, 1.5f, r.H - 1f, phColor);
            p.Triangle(new Vector2(phx - 4.5f, r.Y + 1f), new Vector2(phx + 4.5f, r.Y + 1f), new Vector2(phx, r.Y + 7f), phColor);
        }
        p.PopClip();
    }

    private void ScrubTo(RulerWidget ruler, Vector2 screen)
    {
        if (_clip == null) return;
        float tx0, tx1; RulerTx(out tx0, out tx1);
        float x = screen.X - ruler.Bounds.X;
        _time = AnimationClipEditOps.SnapToFrame(_clip, XToTime(x, tx0, tx1, MathF.Max(0.0001f, _clip.Duration)));
    }

    private void RulerPressed(RulerWidget ruler, PointerEvent e)
    {
        if (_clip == null || e.Button != UiMouseButton.Left) return;
        _scrubbing = true; _draggingKeys = false; _boxSelecting = false; _curveDragging = false; _playing = false;
        ScrubTo(ruler, e.Position); ruler.CapturePointer(); e.Handle();
    }

    private void RulerMoved(RulerWidget ruler, PointerEvent e) { if (_scrubbing && Ui.LeftDown && !Ui.HasBlockingOverlay) ScrubTo(ruler, e.Position); }

    private void RulerReleased(RulerWidget ruler, PointerEvent e)
    {
        if (_scrubbing && e.Button == UiMouseButton.Left) { _scrubbing = false; ruler.ReleasePointer(); }
    }

    // ================================================================ clip dropdown widget
    private sealed class ClipDropdown : Widget
    {
        private readonly AnimationPanel _p;
        public ClipDropdown(AnimationPanel p) { _p = p; Focusable = false; }
        protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, c.HeightBounded ? c.MaxHeight : 0f);
        protected override void OnPaint(UiPainter p)
        {
            var t = _p.T; var r = Bounds; float rad = MathF.Max(2f, t.CornerRadius - 2f);
            bool hov = _p.Ui.IsPointerOver(this) && !_p.Ui.HasBlockingOverlay;
            p.FillRect(r, hov ? t.InputBg : t.PanelBg, rad);
            p.StrokeRect(r, hov ? t.BorderStrong : t.Border, 1f, rad);
            if (_p._clip == null) return;
            p.PushClip(r);
            p.Label(_p._clip.Name, r.X + 9f, r.Center.Y - 8f, r.W - 34f, t.Text, 13f);
            p.DrawIcon("chevron-down", r.Right - 22f, r.Center.Y - 6f, 12f, t.TextDim);
            p.PopClip();
        }
        public override void OnClick(PointerEvent e) { if (_p._clip != null) { _p.OpenClipMenu(); e.Handle(); } }
    }

    // ================================================================ clip menu popup
    private void OpenClipMenu()
    {
        _clipMenuHandle?.Close();
        _clipAnchor = new UiRect(_clipButton.Bounds.X, _clipButton.Bounds.Bottom + 2f, MathF.Max(220f, _clipButton.Bounds.W), 26f);
        var popup = new ClipMenuPopup(this);
        const float w = 232f, rowH = 26f;
        var clips = App.Db.MainAssets.Where(a => a.Type == AssetType.AnimationClip).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        int shown = Math.Min(Math.Max(clips.Count, 1), 10);
        float h = shown * rowH + 8f + 9f + 32f + 6f;
        float x = Math.Clamp(_clipAnchor.X, 4f, MathF.Max(4f, Ui.Width - w - 4f));
        float y = _clipAnchor.Y; if (y + h > Ui.Height - 4f) y = MathF.Max(4f, Ui.Height - h - 4f);
        _clipMenuHandle = Ui.Overlay.Show(popup, new OverlayOptions { Kind = OverlayKind.Dismissable, ExplicitRect = new UiRect(x, y, w, h), ClampToViewport = false, Closed = () => { _clipMenuHandle = null; } });
    }

    private sealed class ClipMenuPopup : PopupPanelBase
    {
        private readonly AnimationPanel _p;
        private const float RowH = 26f, W = 232f;
        private List<AssetInfo> _clips = new();
        private float _h;
        private readonly Dictionary<string, (UiRect local, Action act)> _hits = new();
        public ClipMenuPopup(AnimationPanel panel) : base(panel.App)
        {
            _p = panel; Name = "anim_clipmenu";
            _clips = App.Db.MainAssets.Where(a => a.Type == AssetType.AnimationClip).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
            int shown = Math.Min(Math.Max(_clips.Count, 1), 10);
            PanelW = W; PanelH = _h = shown * RowH + 8f + 9f + 32f + 6f;
            ClipChildren = false;
        }
        protected override void OnPaint(UiPainter p)
        {
            base.OnPaint(p);
            var t = T; var pointer = Ui.PointerPosition - new Vector2(Bounds.X, Bounds.Y);
            float listH = PanelH - 9f - 32f - 6f, listRectH = listH - 4f;
            int shown = Math.Min(Math.Max(_clips.Count, 1), 10);
            _hits.Clear();
            p.PushClip(new UiRect(Bounds.X, Bounds.Y, Bounds.W, listRectH + 4f));
            for (int i = 0; i < _clips.Count && i < 10; i++)
            {
                var a = _clips[i]; bool cur = a.Guid.Equals(_p.CurrentClip.Guid, StringComparison.OrdinalIgnoreCase);
                var row = new UiRect(4f, 4f + 2f + i * RowH, W - 8f, RowH);
                bool hov = row.Contains(pointer);
                p.FillRect(new UiRect(Bounds.X + row.X, Bounds.Y + row.Y, row.W, row.H), cur ? t.SelectionSoft : (hov ? t.Hover : UiColor.Transparent), 4f);
                p.DrawIcon("animator", Bounds.X + row.X + 6f, Bounds.Y + row.Y + 6f, 14f, cur ? t.Accent : t.TextDim);
                p.Label(a.Name, Bounds.X + row.X + 26f, Bounds.Y + row.Y + 4f, row.W - 36f, t.Text, 12.5f);
                PublishRegion("clipitem." + i, new UiRect(Bounds.X + row.X, Bounds.Y + row.Y, row.W, row.H));
                string guid = a.Guid;
                _hits["clipitem." + i] = (row, () => { _p._clipMenuHandle?.Close(); _p.OpenClip(new AssetRef(guid)); });
            }
            if (_clips.Count == 0)
            {
                var er = new UiRect(4f, 6f, W - 8f, RowH);
                p.Label("No .anim clips in the project.", Bounds.X + 12f, Bounds.Y + 8f, W - 24f, t.TextDim, 12f);
                _hits["clipitem.0"] = (er, () => { });
            }
            p.PopClip();
            float sy = PanelH - 37f;
            p.FillRect(Bounds.X + 6f, Bounds.Y + sy, W - 12f, 1f, t.Border);
            var sr = new UiRect(4f, sy + 4f, W - 8f, 26f);
            bool shov = sr.Contains(pointer);
            p.FillRect(new UiRect(Bounds.X + sr.X, Bounds.Y + sr.Y, sr.W, sr.H), shov ? t.Hover : UiColor.Transparent, 4f);
            p.DrawIcon("settings", Bounds.X + sr.X + 6f, Bounds.Y + sr.Y + 6f, 14f, t.TextDim);
            p.Label("Clip Settings…", Bounds.X + sr.X + 26f, Bounds.Y + sr.Y + 4f, sr.W - 36f, t.Text, 12.5f);
            PublishRegion("clip_settings", new UiRect(Bounds.X + sr.X, Bounds.Y + sr.Y, sr.W, sr.H));
            _hits["clip_settings"] = (sr, () => { _p._clipMenuHandle?.Close(); _p.OpenClipSettings(); });
        }
        public override void OnClick(PointerEvent e)
        {
            var local = e.Position - new Vector2(Bounds.X, Bounds.Y);
            foreach (var kv in _hits) if (kv.Value.local.Contains(local)) { e.Handle(); kv.Value.act(); return; }
        }
    }

    // ================================================================ clip settings popup
    private void OpenClipSettings()
    {
        _clipSettingsHandle?.Close();
        if (_clip == null) return;
        var popup = new ClipSettingsPopup(this);
        const float w = 304f, h = 286f;
        float x = Math.Clamp(_clipAnchor.X, 4f, MathF.Max(4f, Ui.Width - w - 4f));
        float y = MathF.Max(4f, Math.Min(_clipAnchor.Y, Ui.Height - h - 4f));
        _clipSettingsHandle = Ui.Overlay.Show(popup, new OverlayOptions { Kind = OverlayKind.Dismissable, ExplicitRect = new UiRect(x, y, w, h), ClampToViewport = false, Closed = () => { _clipSettingsHandle = null; } });
    }

    private sealed class ClipSettingsPopup : PopupPanelBase
    {
        private readonly AnimationPanel _p;
        private readonly TextField _name; private readonly NumericField _dur, _fps; private readonly Checkbox _loop; private readonly Dropdown _target;
        private readonly string[] _names;
        public ClipSettingsPopup(AnimationPanel panel) : base(panel.App)
        {
            _p = panel; PanelW = 304f; PanelH = 286f; Name = "anim_clipsettings";
            var clip = panel._clip;
            _name = new TextField { Name = "anim_name", Placeholder = "Clip name" };
            _name.BindText(() => clip.Name, s => { if (s != null && s != clip.Name) { clip.Name = s; _p.MarkDirty(); } });
            _dur = new NumericField { Name = "anim_duration", Speed = 0.01f, Min = 0.01f, Max = 600f, Format = "0.00" };
            _dur.BindValue(() => clip.Duration, v =>
            {
                float nd = MathF.Max(0.01f, v);
                if (MathF.Abs(nd - clip.Duration) > 1e-4f) { clip.Duration = nd; AnimationClipEditOps.ClampKeys(clip); if (_p._time > clip.Duration) _p._time = clip.Duration; _p.MarkDirty(); }
            });
            _loop = new Checkbox("Loop", clip.Loop) { Name = "anim_loop" };
            _loop.BindChecked(() => clip.Loop, v => { if (v != clip.Loop) { clip.Loop = v; _p.MarkDirty(); } });
            _fps = new NumericField { Name = "anim_fps", Speed = 1f, Min = 1f, Max = 120f, Format = "0" };
            _fps.BindValue(() => clip.FrameRate, v => { if (MathF.Abs(v - clip.FrameRate) > 1e-3f) { clip.FrameRate = MathF.Max(1f, v); _p.MarkDirty(); } });
            var names = new List<string> { "(None)" };
            var scene = panel.St.Scene;
            if (scene != null) foreach (var o in scene.AllObjects()) names.Add(o.Name);
            _names = names.ToArray();
            int cur = 0;
            if (!string.IsNullOrEmpty(panel._previewTargetName)) { int i = names.FindIndex(n => n.Equals(panel._previewTargetName, StringComparison.Ordinal)); if (i > 0) cur = i; }
            _target = new Dropdown(_names, cur) { Name = "anim_target" };
            _target.BindSelected(() => cur, i =>
            {
                if (i >= 0 && i < _names.Length)
                {
                    _p._previewTargetName = i <= 0 ? "" : _names[i];
                    _p.RefreshDefaults(); _p._seen.Clear(); _p._seenRoot = null;
                    _p._clipSettingsHandle?.Close();
                }
            });
            AddRange(_name, _dur, _loop, _fps, _target);
        }
        protected override void ArrangeChildren(UiRect c)
        {
            float px = 12f, pw = PanelW - 24f;
            PlaceChild(_name, px + 70f, 38f, pw - 70f, 27f);
            PlaceChild(_dur, px + 70f, 70f, pw - 70f, 27f);
            PlaceChild(_loop, px, 105f, 80f, 24f);
            PlaceChild(_fps, px + pw - 48f, 102f, 48f, 27f);
            PlaceChild(_target, px, 176f, pw, 27f);
        }
        protected override void PaintContent(UiPainter p)
        {
            var t = T; float px = 12f, pw = PanelW - 24f; var clip = _p._clip; if (clip == null) return;
            Label(p, "Clip Settings", px, 10f, pw, t.Text, 14f, true);
            Label(p, "Name", px, 44f, 68f, t.TextDim);
            Label(p, "Duration", px, 76f, 68f, t.TextDim);
            Label(p, "FPS", px + pw - 78f, 108f, 28f, t.TextDim);
            Label(p, "Preview Target", px, 158f, pw, t.TextDim, t.SmallFontSize, true);
            int resolved = 0; var root = _p.ResolvePreviewRoot();
            if (root != null) foreach (var tr in clip.Tracks) if (root.FindTransformByPath(tr.Path ?? "") != null) resolved++;
            string info = root == null ? "No preview target selected" : $"{resolved}/{clip.Tracks.Count} path(s) resolve under '{root.Name}'";
            Label(p, info, px, 208f, pw, root != null && resolved < clip.Tracks.Count ? t.Warning : t.TextDim, t.SmallFontSize);
            Label(p, $"{clip.Tracks.Count} tracks · {AnimationClipEditOps.TotalKeyCount(clip)} keys · {AnimationClipEditOps.TotalFrames(clip)} frames · {clip.FrameRate:0.##} fps", px, 228f, pw, t.TextDisabled, t.SmallFontSize);
        }
    }

    // ================================================================ key popup
    private void OpenKeyPopup(float screenX, float screenY, int track, object keyRef)
    {
        _keyPopupHandle?.Close();
        _keyPopupTrack = track; _keyPopupKey = keyRef;
        var popup = new KeyPopup(this, track, keyRef);
        const float w = 248f, h = 246f;
        float x = Math.Clamp(screenX, 4f, MathF.Max(4f, Ui.Width - w - 4f));
        float y = Math.Clamp(screenY, 4f, MathF.Max(4f, Ui.Height - h - 4f));
        _keyPopupHandle = Ui.Overlay.Show(popup, new OverlayOptions
        {
            Kind = OverlayKind.Dismissable, ExplicitRect = new UiRect(x, y, w, h), ClampToViewport = false, AutoFocus = true,
            Closed = () => { _keyPopupHandle = null; _keyPopupKey = null; _keyPopupTrack = -1; }
        });
    }

    private void CloseKeyPopup()
    {
        _keyPopupHandle?.Close(); _keyPopupHandle = null; _keyPopupKey = null; _keyPopupTrack = -1;
    }

    private sealed class KeyPopup : PopupPanelBase
    {
        private readonly AnimationPanel _p; private readonly int _track; private readonly object _keyRef;
        private readonly NumericField _time; private readonly NumericField _x, _y, _z; private readonly bool _isRot; private readonly Button _del;
        private bool _build;
        public KeyPopup(AnimationPanel panel, int track, object keyRef) : base(panel.App)
        {
            _p = panel; _track = track; _keyRef = keyRef; PanelW = 248f; PanelH = 246f; Name = "anim_keypopup";
            var tr = panel._clip.Tracks[track];
            _isRot = AnimationClipEditOps.IsRotationTrack(tr);
            _time = new NumericField { Name = "key_time", Speed = 0.01f, Min = 0f, Max = panel._clip.Duration, Format = "0.000" };
            _time.BindValue(() => KeyTimeNow(), v =>
            {
                float nt = AnimationClipEditOps.SnapToFrame(_p._clip, Math.Clamp(v, 0f, _p._clip.Duration));
                if (MathF.Abs(nt - KeyTimeNow()) > 1e-4f)
                {
                    AnimationClipEditOps.SetKeyRefTime(_keyRef, nt);
                    AnimationClipEditOps.SortKeys(_p._clip.Tracks[_track]);
                    _p.MarkDirty();
                }
            });
            if (_isRot)
            {
                _x = MakeNumeric("key_rx", "X", T.Danger); _y = MakeNumeric("key_ry", "Y", T.Success); _z = MakeNumeric("key_rz", "Z", T.Accent);
                _x.BindValue(() => Euler().X, v => SetRot(0, v));
                _y.BindValue(() => Euler().Y, v => SetRot(1, v));
                _z.BindValue(() => Euler().Z, v => SetRot(2, v));
            }
            else
            {
                _x = MakeNumeric("key_vx", "X", T.Danger); _y = MakeNumeric("key_vy", "Y", T.Success); _z = MakeNumeric("key_vz", "Z", T.Accent);
                _x.BindValue(() => VecNow().X, v => SetVec(0, v));
                _y.BindValue(() => VecNow().Y, v => SetVec(1, v));
                _z.BindValue(() => VecNow().Z, v => SetVec(2, v));
            }
            _del = new Button("Delete Key", () => { _p.DeleteSelectedKeys(); _p.CloseKeyPopup(); }, ButtonVariant.Default, "trash") { Name = "anim_del_key2" };
            AddRange(_time, _x, _y, _z, _del);
        }
        private NumericField MakeNumeric(string name, string prefix, UiColor color) => new NumericField { Name = name, Speed = 0.01f, Min = -1e6f, Max = 1e6f, Format = "0.###", Prefix = prefix, PrefixColor = color };
        private int IndexNow()
        {
            if (_p._clip == null || _track < 0 || _track >= _p._clip.Tracks.Count) return -1;
            return AnimationClipEditOps.IndexOfKeyRef(_p._clip.Tracks[_track], _keyRef);
        }
        private float KeyTimeNow() { int i = IndexNow(); return i < 0 ? 0f : AnimationClipEditOps.KeyTime(_p._clip.Tracks[_track], i); }
        private AnimValue ValueNow() { int i = IndexNow(); return i < 0 ? default : AnimationClipEditOps.KeyValue(_p._clip.Tracks[_track], i); }
        private Vector3 VecNow() => ValueNow().Vector;
        private Vector3 Euler() => MathUtil.QuaternionToEuler(ValueNow().Rotation);
        private void SetVec(int comp, float nv)
        {
            int idx = IndexNow(); if (idx < 0) return;
            var v = ValueNow().Vector; if (comp == 0) v.X = nv; else if (comp == 1) v.Y = nv; else v.Z = nv;
            AnimationClipEditOps.SetKeyValue(_p._clip.Tracks[_track], idx, new AnimValue { Vector = v }); _p.MarkDirty();
        }
        private void SetRot(int comp, float nv)
        {
            int idx = IndexNow(); if (idx < 0) return;
            var e = Euler(); if (comp == 0) e.X = nv; else if (comp == 1) e.Y = nv; else e.Z = nv;
            AnimationClipEditOps.SetKeyValue(_p._clip.Tracks[_track], idx, new AnimValue { Rotation = MathUtil.EulerToQuaternion(e) }); _p.MarkDirty();
        }
        protected override void ArrangeChildren(UiRect c)
        {
            float px = 12f, pw = PanelW - 24f;
            PlaceChild(_time, px + 56f, 38f, pw - 56f, 26f);
            PlaceChild(_x, px, 96f, pw, 25f);
            PlaceChild(_y, px, 125f, pw, 25f);
            PlaceChild(_z, px, 154f, pw, 25f);
            PlaceChild(_del, px, 196f, pw, 27f);
        }
        protected override void PaintContent(UiPainter p)
        {
            var t = T; float px = 12f, pw = PanelW - 24f; if (_p._clip == null || _track < 0 || _track >= _p._clip.Tracks.Count) return;
            var tr = _p._clip.Tracks[_track]; int ki = IndexNow(); if (ki < 0) return;
            float kt = AnimationClipEditOps.KeyTime(tr, ki);
            Label(p, "Keyframe", px, 10f, pw - 84f, t.Text, 13.5f, true);
            Label(p, $"frame {AnimationClipEditOps.FrameOf(_p._clip, kt)}", px + pw - 84f, 11f, 84f, t.TextDisabled, 11.5f, false, true, 2);
            Label(p, $"{_p.ObjectDisplayName(tr.Path ?? "")} : Transform.{AnimationClipEditOps.PropertyLabel(tr.Property)}", px, 30f, pw, t.TextDim, 11.2f);
            Label(p, "Time (s)", px, 44f, 54f, t.TextDim);
            Label(p, _isRot ? "Rotation (Euler°, XYZ)" : "Value (XYZ)", px, 78f, pw, t.TextDim, t.SmallFontSize);
        }
    }

    // ================================================================ add property popup
    private void OpenAddProperty()
    {
        _addPropHandle?.Close();
        if (_clip == null) return;
        var popup = new AddPropertyPopup(this);
        const float w = 336f, h = 324f;
        float screenX = Bounds.X + 14f, screenY = Bounds.Y + _contentRect.Y + 6f + _clip.Tracks.Count * RowH + 8f + 30f - _sheetScroll.ScrollY;
        float x = Math.Clamp(screenX, 4f, MathF.Max(4f, Ui.Width - w - 4f));
        float y = Math.Clamp(screenY, 4f, MathF.Max(4f, Ui.Height - h - 4f));
        _addPropHandle = Ui.Overlay.Show(popup, new OverlayOptions { Kind = OverlayKind.Dismissable, ExplicitRect = new UiRect(x, y, w, h), ClampToViewport = false, AutoFocus = true, Closed = () => { _addPropHandle = null; } });
    }

    private sealed class AddPropertyPopup : PopupPanelBase
    {
        private readonly AnimationPanel _p; private readonly TextField _search; private readonly AtList _list;
        public AddPropertyPopup(AnimationPanel panel) : base(panel.App)
        {
            _p = panel; PanelW = 336f; PanelH = 324f; Name = "anim_addprop";
            _search = new TextField { Name = "at_search", Placeholder = "Search property or object…" };
            _list = new AtList(this) { Name = "at_list" };
            AddRange(_search, _list);
        }
        protected override void ArrangeChildren(UiRect c)
        {
            PlaceChild(_search, 10f, 34f, PanelW - 20f, 28f);
            PlaceChild(_list, 4f, 70f, PanelW - 8f, MathF.Max(40f, PanelH - 80f));
        }
        protected override void PaintContent(UiPainter p)
        {
            var t = T; p.DrawIcon("plus", Bounds.X + 12f, Bounds.Y + 12f, 14f, t.Accent);
            Label(p, "Add Property", 32f, 10f, PanelW - 44f, t.Text, 14f, true);
        }
        public string Query => (_search.Text ?? "").Trim().ToLowerInvariant();
        private sealed class AtList : Widget
        {
            private readonly AddPropertyPopup _popup;
            public AtList(AddPropertyPopup popup) { _popup = popup; Focusable = true; ClipChildren = true; }
            protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, c.HeightBounded ? c.MaxHeight : 0f);
            protected override void OnPaint(UiPainter p) => _popup.PaintList(this, p);
            public override void OnClick(PointerEvent e) { _popup.ClickList(e.Position - new Vector2(Bounds.X, Bounds.Y)); e.Handle(); }
            public override void OnPointerWheel(WheelEvent e) { _popup.Wheel(e); }
        }
        private float _scroll;
        private const float RowH = 26f;
        private sealed class PropObj { public string Path = ""; public string Name = ""; public int Depth; }
        private static List<PropObj> Collect(GameObject root)
        {
            var list = new List<PropObj>();
            if (root == null) return list;
            list.Add(new PropObj { Path = "", Name = root.Name, Depth = 0 });
            void Walk(GameObject go, string prefix, int depth)
            {
                foreach (var c in go.Children)
                {
                    if (list.Count >= 80) return;
                    string p = string.IsNullOrEmpty(prefix) ? c.Name : prefix + "/" + c.Name;
                    list.Add(new PropObj { Path = p, Name = c.Name, Depth = depth });
                    if (c.Children.Count > 0) Walk(c, p, depth + 1);
                }
            }
            Walk(root, "", 1);
            return list;
        }
        private List<(PropObj obj, AnimPropertyKind kind, string id, string label)> Entries()
        {
            var res = new List<(PropObj, AnimPropertyKind, string, string)>();
            var root = _p.ResolvePreviewRoot(); if (root == null) return res;
            var objs = Collect(root); string q = Query;
            for (int oi = 0; oi < objs.Count; oi++)
            {
                var o = objs[oi]; string pathText = string.IsNullOrEmpty(o.Path) ? root.Name : o.Path;
                for (int pk = 0; pk < 3; pk++)
                {
                    var kind = pk == 0 ? AnimPropertyKind.LocalPosition : pk == 1 ? AnimPropertyKind.LocalRotation : AnimPropertyKind.LocalScale;
                    string propLabel = kind == AnimPropertyKind.LocalPosition ? "Position" : kind == AnimPropertyKind.LocalRotation ? "Rotation" : "Scale";
                    if (q.Length > 0)
                    {
                        string hay = $"{propLabel} {AnimPropertyTarget.KindToProperty(kind)} transform {pathText} {o.Name}".ToLowerInvariant();
                        if (!hay.Contains(q)) continue;
                    }
                    string id = oi == 0 ? (pk == 0 ? "at_pos" : pk == 1 ? "at_rot" : "at_scale") : (pk == 0 ? "at_pos." + oi : pk == 1 ? "at_rot." + oi : "at_scale." + oi);
                    res.Add((o, kind, id, propLabel));
                }
            }
            return res;
        }
        private readonly List<(UiRect local, int objIdx, AnimPropertyKind kind, string id, string label, int trIdx)> _rows = new();
        private void Wheel(WheelEvent e)
        {
            float listH = Bounds.H; float contentH = Entries().Count * RowH + 8f;
            _scroll = Math.Clamp(_scroll - e.DeltaY * 40f, 0f, MathF.Max(0f, contentH - listH)); e.Handle();
        }
        private void PaintList(Widget list, UiPainter p)
        {
            var t = T; float w = list.Bounds.W, h = list.Bounds.H; var bx = list.Bounds.X; var by = list.Bounds.Y;
            var root = _p.ResolvePreviewRoot();
            if (root == null) { p.Label("No preview target. Select a scene object and click the crosshair button next to the clip name.", bx + 8f, by + 10f, w - 16f, t.TextDim, 12f); return; }
            var entries = Entries();
            float contentH = MathF.Max(h, entries.Count * RowH + 8f);
            _scroll = Math.Clamp(_scroll, 0f, MathF.Max(0f, contentH - h));
            var mouseLocal = Ui.PointerPosition - new Vector2(bx, by);
            p.PushClip(list.Bounds);
            _rows.Clear();
            if (entries.Count == 0) p.Label("No matching property.", bx + 12f, by + 6f, w - 24f, t.TextDim, 12f);
            for (int ei = 0; ei < entries.Count; ei++)
            {
                var e = entries[ei]; int trIdx = AnimationClipEditOps.FindTrack(_p._clip, e.obj.Path, e.kind); bool exists = trIdx >= 0;
                var row = new UiRect(2f, 4f + ei * RowH - _scroll, w - 4f, RowH);
                if (row.Bottom < 0 || row.Y > h) continue;
                bool hov = row.Contains(mouseLocal);
                p.FillRect(new UiRect(bx + row.X, by + row.Y, row.W, row.H), hov ? (exists ? t.Hover.WithAlpha(0.45f) : t.Hover) : UiColor.Transparent, 4f);
                UiColor kc = KindColor(t, AnimPropertyTarget.KindToProperty(e.kind));
                float indent = MathF.Min(4, Math.Max(0, e.obj.Depth)) * 8f;
                p.Circle(bx + row.X + 10f, by + row.Center.Y, 3f, exists ? kc.WithAlpha(0.45f) : kc);
                p.Label(e.label, bx + row.X + 20f + indent, cy(by + row.Center.Y, t, 12f, true), 70f, exists ? t.TextDim : t.Text, 12f, true);
                float pathX = bx + row.X + 20f + indent + 74f;
                float pathW = bx + row.Right - pathX - (exists ? 68f : 6f);
                string pathLabel = string.IsNullOrEmpty(e.obj.Path) ? "(self)" : e.obj.Path;
                if (pathW > 20f) p.Label(pathLabel, pathX, cy(by + row.Center.Y, t, 11.5f), pathW, t.TextDim, 11.5f);
                if (exists) p.Label("animated", bx + row.Right - 68f, cy(by + row.Center.Y, t, 10.5f), 62f, t.TextDisabled, 10.5f, false, false, 2);
                PublishRegion(e.id, new UiRect(bx + row.X, by + row.Y, row.W, row.H));
                _rows.Add((row, 0, e.kind, e.id, e.label, trIdx));
            }
            p.PopClip();
        }
        private static float cy(float centerY, UiTheme t, float fs, bool bold = false) => centerY - (t.BaseFontSize * 0f) - fs * 0.62f;
        public override void OnClick(PointerEvent e) { } // clicks land on AtList child
        private void ClickList(Vector2 local)
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                if (!_rows[i].local.Contains(local)) continue;
                var r = _rows[i];
                // resolve path from entry order: rebuild entries to fetch the object path reliably
                var root = _p.ResolvePreviewRoot();
                var entries = Entries();
                // locate matching entry by region id
                foreach (var en in entries)
                {
                    if (en.id != r.id) continue;
                    if (r.trIdx >= 0) _p._selectedTrack = r.trIdx;
                    else _p.AddTrack(en.obj.Path, en.kind);
                    break;
                }
                _p._addPropHandle?.Close();
                return;
            }
        }
    }

    // ================================================================ sheet body (property rows + dope sheet / curves canvas)
    private sealed class SheetBody : Widget
    {
        private readonly AnimationPanel _p;
        public SheetBody(AnimationPanel p) { _p = p; }
        protected override Vector2 MeasureCore(BoxConstraints c) => new(c.WidthBounded ? c.MaxWidth : 0f, _p.ContentHeight());
        protected override void OnPaint(UiPainter p) => _p.PaintSheet(this, p);
        public override void OnPointerPressed(PointerEvent e) => _p.SheetPressed(this, e);
        public override void OnPointerMove(PointerEvent e) => _p.SheetMoved(this, e);
        public override void OnPointerReleased(PointerEvent e) => _p.SheetReleased(this, e);
        public override void OnDoubleClick(PointerEvent e) => _p.SheetDoubleClick(this, e);
        public override void OnPointerWheel(WheelEvent e) => _p.SheetWheel(this, e);
        public override void OnKeyDown(KeyEvent e) => _p.SheetKey(this, e);
    }

    private void Tx(out float tx0, out float tx1) { tx0 = _propW + 8f; tx1 = MathF.Max(tx0 + 40f, _size.W - 12f); }
    private float RowCenterY(float bodyY, int i) => bodyY + TopPad + i * RowH + RowH * 0.5f;

    private void PaintSheet(SheetBody body, UiPainter p)
    {
        var t = T; if (_clip == null) return;
        var b = body.Bounds; float bx = b.X, by = b.Y, W = _size.W, H = b.H;
        float propW = _propW, tx0, tx1; Tx(out tx0, out tx1);
        float dur = MathF.Max(0.0001f, _clip.Duration);
        PublishRegion("anim_sheet", new UiRect(bx, by, b.W, MathF.Max(1f, _viewH)));
        _hits.Clear();
        p.PushClip(b);
        // slabs
        p.FillRect(new UiRect(bx, by, propW, H), t.PanelAlt);
        p.FillRect(new UiRect(bx + propW, by, MathF.Max(1f, W - propW), H), t.PanelBg);
        p.FillRect(new UiRect(bx + propW, by, 1f, H), t.Border);
        var pointer = Ui.PointerPosition; bool blocked = Ui.HasBlockingOverlay || Ui.IsEditing;
        var mouseLocal = pointer - new Vector2(bx, by);

        if (_viewMode == 0)
        {
            // vertical grid
            float span = MathF.Max(1f, tx1 - tx0);
            float step = NiceTimeStep(dur, span); float minor = step / 5f;
            int minorCount = (int)MathF.Floor(dur / minor + 1e-4f);
            for (int k = 1; k <= minorCount; k++)
            {
                float tm = k * minor; if (tm > dur + 1e-4f) break;
                bool major = MathF.Abs(tm / step - MathF.Round(tm / step)) < 1e-3f;
                float gx = bx + TimeToX(tm, tx0, tx1, dur);
                p.FillRect(gx, by, 1f, MathF.Min(H, _viewH), t.Border.WithAlpha(major ? 0.50f : 0.22f));
            }
            // no tracks hint
            if (_clip.Tracks.Count == 0)
                p.Label("No animation properties — click Add Property to add a Transform property.", bx + tx0 + 8f, by + 14f, MathF.Max(60f, tx1 - tx0 - 16f), t.TextDim, 12f);

            // property rows
            for (int i = 0; i < _clip.Tracks.Count; i++)
            {
                var tr = _clip.Tracks[i]; float ry = by + TopPad + i * RowH; bool sel = i == _selectedTrack;
                var rowRect = new UiRect(bx, ry, propW, RowH);
                if (sel) p.FillRect(rowRect, t.Selection.WithAlpha(0.20f), 0f);
                else if (rowRect.Contains(pointer) && !blocked) p.FillRect(rowRect, t.Hover.WithAlpha(0.45f), 0f);
                p.FillRect(new UiRect(bx, ry + RowH - 1f, propW, 1f), t.Border.WithAlpha(0.45f));
                p.FillRect(new UiRect(bx + propW, ry + RowH - 1f, MathF.Max(1f, W - propW), 1f), t.Border.WithAlpha(0.35f));
                UiColor kc = KindColor(t, tr.Property);
                p.DrawIcon("cube", bx + 9f, ry + (RowH - 14f) * 0.5f, 14f, tr.Enabled ? kc : t.TextDisabled);
                p.Label(TrackLabel(tr), bx + 29f, CY(ry + RowH * 0.5f, 12.2f, sel), MathF.Max(30f, propW - 29f - 66f), tr.Enabled ? t.Text : t.TextDisabled, 12.2f, sel);
                PublishRegion("trk_row." + i, rowRect);
                _hits["trk_row." + i] = new UiRect(0, TopPad + i * RowH, propW, RowH);
                // enable checkbox
                var en = new UiRect(propW - 58f, TopPad + i * RowH + 3f, 20f, 20f);
                bool eh = en.Contains(mouseLocal) && !blocked;
                p.FillRect(new UiRect(bx + en.X, by + en.Y, 20f, 20f), eh ? t.Hover : UiColor.Transparent, 4f);
                var cb = new UiRect(en.X + 3f, en.Y + 3f, 14f, 14f);
                p.FillRect(new UiRect(bx + cb.X, by + cb.Y, cb.W, cb.H), tr.Enabled ? t.Accent : t.InputBg, 3f);
                p.StrokeRect(new UiRect(bx + cb.X, by + cb.Y, cb.W, cb.H), tr.Enabled ? t.Accent : t.Border, 1f, 3f);
                if (tr.Enabled) p.DrawIcon("check", bx + cb.X + 1f, by + cb.Y + 1f, 12f, t.InkOn(t.Accent));
                PublishRegion("trk_enabled." + i, new UiRect(bx + en.X, by + en.Y, en.W, en.H));
                _hits["trk_enabled." + i] = en;
                // remove button
                var rm = new UiRect(propW - 28f, TopPad + i * RowH + 3f, 20f, 20f);
                bool rh = rm.Contains(mouseLocal) && !blocked;
                p.FillRect(new UiRect(bx + rm.X, by + rm.Y, 20f, 20f), rh ? t.Hover : UiColor.Transparent, 4f);
                p.DrawIcon("minus", bx + rm.X + 3f, by + rm.Y + 3f, 14f, rh ? t.Text : t.TextDim);
                PublishRegion("trk_remove." + i, new UiRect(bx + rm.X, by + rm.Y, rm.W, rm.H));
                _hits["trk_remove." + i] = rm;
            }
            // add property button
            float addY = TopPad + _clip.Tracks.Count * RowH + 8f;
            var add = new UiRect(14f, addY, MathF.Max(40f, propW - 28f), 28f);
            bool ah = add.Contains(mouseLocal) && !blocked;
            p.FillRect(new UiRect(bx + add.X, by + add.Y, add.W, add.H), ah ? t.ButtonHover : t.ButtonBg, 5f);
            p.StrokeRect(new UiRect(bx + add.X, by + add.Y, add.W, add.H), t.Border, 1f, 5f);
            p.DrawIcon("plus", bx + add.X + 8f, by + add.Center.Y - 7f, 14f, t.TextDim);
            p.Label("Add Property", bx + add.X + 28f, CY(by + add.Center.Y, 12.5f), add.W - 36f, t.Text, 12.5f);
            PublishRegion("anim_add_track", new UiRect(bx + add.X, by + add.Y, add.W, add.H));
            _hits["anim_add_track"] = add;

            // keys
            for (int i = 0; i < _clip.Tracks.Count; i++)
            {
                var tr = _clip.Tracks[i]; float ky = RowCenterY(by, i); int n = AnimationClipEditOps.KeyCount(tr);
                for (int k = 0; k < n; k++)
                {
                    var kr = AnimationClipEditOps.KeyRef(tr, k); bool sel = IsKeySelected(i, kr);
                    float kx = bx + TimeToX(AnimationClipEditOps.KeyTime(tr, k), tx0, tx1, dur);
                    var diamond = new Vector2(kx, ky);
                    if (sel) p.Circle(kx, ky, 8.5f, t.Accent.WithAlpha(0.35f));
                    p.Circle(kx, ky, 5.2f, sel ? t.Text : KindColor(t, tr.Property));
                    PublishRegion("key." + i + "." + k, new UiRect(kx - 7f, ky - 7f, 14f, 14f));
                }
            }
            // box select
            if (_boxSelecting && _boxMoved)
            {
                float x0 = MathF.Min(_boxStart.X, _boxCur.X), x1 = MathF.Max(_boxStart.X, _boxCur.X);
                float y0 = MathF.Min(_boxStart.Y, _boxCur.Y), y1 = MathF.Max(_boxStart.Y, _boxCur.Y);
                p.FillRect(new UiRect(bx + x0, by + y0, x1 - x0, y1 - y0), t.Accent.WithAlpha(0.12f), 0f);
                p.StrokeRect(new UiRect(bx + x0, by + y0, x1 - x0, y1 - y0), t.Accent.WithAlpha(0.8f), 1f, 0f);
            }
            // playhead line
            UiColor phColor = _record ? t.Danger : t.Text;
            float phx = bx + TimeToX(_time, tx0, tx1, dur);
            p.FillRect(phx - 0.75f, by, MathF.Min(1.5f, dur), MathF.Min(H, _viewH), phColor);
        }
        else
        {
            PublishRegion("anim_curves", new UiRect(bx, by, W, MathF.Max(1f, _viewH)));
            DrawCurves(p, body, bx, by, W, H, propW, tx0, tx1, dur);
        }
        p.PopClip();
    }

    private float ValueToY(float val, float chartTop, float chartH, float min, float max) => chartTop + chartH * (1f - (val - min) / MathF.Max(1e-5f, max - min));

    private void DrawCurves(UiPainter p, SheetBody body, float bx, float by, float W, float H, float propW, float tx0, float tx1, float dur)
    {
        var t = T;
        // chart region spans full width (left labels overlay)
        var chart = new UiRect(0, 4f, W, MathF.Max(20f, _viewH - 8f));
        float pxPerSec = MathF.Max(1f, (tx1 - tx0) / dur);
        int pxCount = Math.Max(8, (int)MathF.Min(600, chart.W));
        if (_clip.Tracks.Count == 0 || _clip.Tracks.All(tr => AnimationClipEditOps.KeyCount(tr) == 0))
        {
            p.Label("No animation curves — add a property and keyframes to see curves.", bx + tx0 + 16f, by + 18f, MathF.Max(60f, tx1 - tx0 - 32f), t.TextDim, 12f);
            return;
        }
        // determine value range
        float min = float.MaxValue, max = float.MinValue;
        var samples = new (Vector3 a, Vector3 b, Vector3 c)[pxCount + 1][];
        for (int ti = 0; ti < _clip.Tracks.Count; ti++)
        {
            var tr = _clip.Tracks[ti]; if (!tr.Enabled) continue;
            var def = DefaultOf(tr); var arr = new (Vector3, Vector3, Vector3)[pxCount + 1];
            Quaternion prevRot = def.Rotation, firstRot = def.Rotation;
            for (int i = 0; i <= pxCount; i++)
            {
                float tm = dur * i / pxCount;
                var v = AnimationClipEditOps.Sample(tr, tm, def.Vector, def.Rotation);
                Vector3 e;
                if (AnimationClipEditOps.IsRotationTrack(tr))
                {
                    var q = v.Rotation;
                    if (i == 0) { firstRot = q; prevRot = q; }
                    if (Quaternion.Dot(q, prevRot) < 0f) q = new Quaternion(-q.X, -q.Y, -q.Z, -q.W);
                    prevRot = q;
                    if (Quaternion.Dot(q, firstRot) < 0f) q = new Quaternion(-q.X, -q.Y, -q.Z, -q.W);
                    e = MathUtil.QuaternionToEuler(q);
                }
                else e = v.Vector;
                arr[i] = (e, e, e);
                if (float.IsFinite(e.X)) { min = MathF.Min(min, MathF.Min(e.X, MathF.Min(e.Y, e.Z))); max = MathF.Max(max, MathF.Max(e.X, MathF.Max(e.Y, e.Z))); }
            }
            samples[ti] = arr;
        }
        if (!float.IsFinite(min) || !float.IsFinite(max)) { min = -1f; max = 1f; }
        if (MathF.Abs(max - min) < 1e-3f) { min -= 1f; max += 1f; }
        float padV = (max - min) * 0.12f; min -= padV; max += padV;
        float chartTop = by + chart.Y, chartH = chart.H;
        float ToY(float val) => ValueToY(val, chartTop, chartH, min, max);
        // horizontal zero line + grid
        float zeroY = ToY(0f);
        if (zeroY >= chartTop && zeroY <= chartTop + chartH) p.FillRect(bx + tx0, zeroY, MathF.Max(1f, tx1 - tx0), 1f, t.Border.WithAlpha(0.7f));
        for (int gi = 0; gi <= 4; gi++)
        {
            float gy = chartTop + chartH * gi / 4f;
            p.FillRect(bx + tx0, gy, MathF.Max(1f, tx1 - tx0), 1f, t.Border.WithAlpha(0.25f));
            float gv = max - (max - min) * gi / 4f;
            p.Label(gv.ToString("0.##"), bx + 8f, gy - 7f, propW - 12f, t.TextDim, 10.5f, false, true, 2);
        }
        for (int i = 0; i < _clip.Tracks.Count; i++)
        {
            var tr = _clip.Tracks[i]; if (!tr.Enabled || samples[i] == null) continue;
            bool selTrack = i == _selectedTrack; int n = AnimationClipEditOps.KeyCount(tr);
            for (int comp = 0; comp < 3; comp++)
            {
                UiColor col = ComponentColor(t, comp); if (!selTrack) col = col.WithAlpha(0.32f);
                float th = selTrack ? 1.8f : 1.0f;
                float prevX = 0f, prevY = 0f; bool hasPrev = false;
                for (int si = 0; si <= pxCount; si++)
                {
                    var c = comp == 0 ? samples[i][si].a : comp == 1 ? samples[i][si].b : samples[i][si].c;
                    float val = comp == 0 ? c.X : comp == 1 ? c.Y : c.Z;
                    if (!float.IsFinite(val)) { hasPrev = false; continue; }
                    float tm = dur * si / pxCount;
                    float x = bx + TimeToX(tm, tx0, tx1, dur), y = ToY(val);
                    if (hasPrev) p.Line(prevX, prevY, x, y, col, th);
                    prevX = x; prevY = y; hasPrev = true;
                }
            }
            for (int k = 0; k < n; k++)
            {
                var kr = AnimationClipEditOps.KeyRef(tr, k); bool selKey = IsKeySelected(i, kr);
                var val = AnimationClipEditOps.KeyValue(tr, k);
                Vector3 v3 = AnimationClipEditOps.IsRotationTrack(tr) ? MathUtil.QuaternionToEuler(val.Rotation) : val.Vector;
                float kx = bx + TimeToX(AnimationClipEditOps.KeyTime(tr, k), tx0, tx1, dur);
                for (int comp = 0; comp < 3; comp++)
                {
                    float kval = comp == 0 ? v3.X : comp == 1 ? v3.Y : v3.Z;
                    float py = ToY(kval);
                    if (selKey) p.Circle(kx, py, 5.2f, t.Text);
                    p.Circle(kx, py, selKey ? 3.4f : 2.6f, ComponentColor(t, comp));
                    if (comp == 0) PublishRegion("key." + i + "." + k, new UiRect(kx - 7f, py - 7f, 14f, 14f));
                }
            }
        }
        UiColor phColor = _record ? t.Danger : t.Text;
        float phx = bx + TimeToX(_time, tx0, tx1, dur);
        p.FillRect(phx - 0.75f, chartTop, 1.5f, chartH, phColor);
    }

    // ================================================================ sheet input
    private bool HitKeyAt(Vector2 local, float bx, float by, out int hitTrack, out int hitKey, out object hitRef)
    {
        hitTrack = -1; hitKey = -1; hitRef = null; float best = 64f;
        if (_clip == null) return false;
        float dur = MathF.Max(0.0001f, _clip.Duration); float tx0, tx1; Tx(out tx0, out tx1);
        for (int i = 0; i < _clip.Tracks.Count; i++)
        {
            float ky = RowCenterY(by, i);
            if (MathF.Abs((by + local.Y) - ky) > RowH * 0.5f) continue;
            var tr = _clip.Tracks[i]; int n = AnimationClipEditOps.KeyCount(tr);
            for (int k = 0; k < n; k++)
            {
                float kxw = bx + TimeToX(AnimationClipEditOps.KeyTime(tr, k), tx0, tx1, dur);
                float dx = (bx + local.X) - kxw; float dy = (by + local.Y) - ky; float d2 = dx * dx + dy * dy;
                if (MathF.Abs(dx) <= 7f && d2 < best) { best = d2; hitTrack = i; hitKey = k; hitRef = AnimationClipEditOps.KeyRef(tr, k); }
            }
        }
        return hitTrack >= 0;
    }

    private int RowAtY(float worldY, float by)
    {
        if (_clip == null) return -1;
        int i = (int)MathF.Floor((worldY - (by + TopPad)) / RowH);
        return i >= 0 && i < _clip.Tracks.Count ? i : -1;
    }

    private Vector2 BodyLocal(SheetBody body, Vector2 screen) => screen - new Vector2(body.Bounds.X, body.Bounds.Y);

    private void SheetPressed(SheetBody body, PointerEvent e)
    {
        if (_clip == null || e.Button != UiMouseButton.Left || Ui.IsEditing) return;
        var local = BodyLocal(body, e.Position);
        float bx = body.Bounds.X, by = body.Bounds.Y; float propW = _propW; float tx0, tx1; Tx(out tx0, out tx1);
        float dur = MathF.Max(0.0001f, _clip.Duration); float fps = AnimationClipEditOps.Fps(_clip);

        if (_viewMode == 1)
        {
            // curves: select keys by click
            if (HitKeyAt(local, bx, by, out int ct, out _, out object cref)) { SelectKeyOnly(ct, cref); }
            e.Handle(); return;
        }
        // left controls
        if (local.X < propW)
        {
            var add = new UiRect(14f, TopPad + _clip.Tracks.Count * RowH + 8f, MathF.Max(40f, propW - 28f), 28f);
            if (add.Contains(local)) { OpenAddProperty(); _sheetBody.CapturePointer(); e.Handled = true; e.Handle(); return; }
            for (int i = 0; i < _clip.Tracks.Count; i++)
            {
                float ry = TopPad + i * RowH;
                if (local.Y < ry || local.Y >= ry + RowH) continue;
                if (local.X >= propW - 62f && local.X <= propW - 34f)
                {
                    var tr = _clip.Tracks[i]; tr.Enabled = !tr.Enabled; MarkDirty(); e.Handle(); return;
                }
                if (local.X >= propW - 30f)
                {
                    DeleteTrackAt(i); e.Handle(); return;
                }
                _selectedTrack = i; if (!e.HasCtrl) _keySelection.Clear(); _curveDragging = false; e.Handle(); return;
            }
            e.Handle(); return;
        }
        // timeline area
        var mouseW = e.Position;
        bool inTime = local.X >= tx0 - 4f && local.X <= tx1 + 4f;
        if (!inTime) return;
        if (HitKeyAt(local, bx, by, out int hitTrack, out _, out object hitRef))
        {
            if (e.HasCtrl)
            {
                if (IsKeySelected(hitTrack, hitRef)) RemoveKeySelection(hitTrack, hitRef); else AddKeySelection(hitTrack, hitRef);
                _selectedTrack = hitTrack;
            }
            else
            {
                if (!IsKeySelected(hitTrack, hitRef)) SelectKeyOnly(hitTrack, hitRef);
                _selectedTrack = hitTrack;
                _draggingKeys = true; _dragStartRawTime = XToTimeRaw(local.X, tx0, tx1, dur); _dragLastDeltaFrames = 0; _dragMoved = false;
                _dragClickedTrack = hitTrack; _dragClickedKey = hitRef;
                _dragOrig.Clear();
                foreach (var s in _keySelection) _dragOrig[s.Key] = AnimationClipEditOps.KeyRefTime(s.Key);
                _scrubbing = false; _boxSelecting = false;
                body.CapturePointer();
            }
            e.Handle(); return;
        }
        float playX = TimeToX(_time, tx0, tx1, dur);
        if (MathF.Abs(local.X - playX) <= 5f && local.X >= tx0 - 6f && local.X <= tx1 + 6f)
        {
            _scrubbing = true; _time = AnimationClipEditOps.SnapToFrame(_clip, XToTime(local.X, tx0, tx1, dur)); body.CapturePointer();
        }
        else
        {
            _boxSelecting = true; _boxStart = local; _boxCur = local; _boxMoved = false; _boxAdditive = e.HasCtrl;
            if (!_boxAdditive) _keySelection.Clear();
            int rowIdx = RowAtY(by + local.Y, by); if (rowIdx >= 0) _selectedTrack = rowIdx;
            body.CapturePointer();
        }
        e.Handle();
    }

    private void SheetDoubleClick(SheetBody body, PointerEvent e)
    {
        if (_clip == null || _viewMode != 0 || Ui.IsEditing) return;
        var local = BodyLocal(body, e.Position); var bx = body.Bounds.X; var by = body.Bounds.Y;
        float dur = MathF.Max(0.0001f, _clip.Duration); float tx0, tx1; Tx(out tx0, out tx1);
        if (HitKeyAt(local, bx, by, out int dti, out _, out object dref))
        {
            SelectKeyOnly(dti, dref);
            var tr = _clip.Tracks[dti]; int ki = AnimationClipEditOps.IndexOfKeyRef(tr, dref);
            float kx = bx + TimeToX(AnimationClipEditOps.KeyTime(tr, Math.Max(0, ki)), tx0, tx1, dur);
            OpenKeyPopup(kx - 8f, RowCenterY(by, dti) + 10f, dti, dref);
            e.Handle(); return;
        }
        if (local.X >= tx0 - 4f && local.X <= tx1 + 4f)
        {
            int row = RowAtY(by + local.Y, by);
            if (row >= 0) { AddKeyAtTrack(row, AnimationClipEditOps.SnapToFrame(_clip, XToTime(local.X, tx0, tx1, dur))); e.Handle(); }
        }
    }

    private void SheetMoved(SheetBody body, PointerEvent e)
    {
        if (_clip == null) return;
        var local = BodyLocal(body, e.Position); float bx = body.Bounds.X, by = body.Bounds.Y;
        float dur = MathF.Max(0.0001f, _clip.Duration); float fps = AnimationClipEditOps.Fps(_clip);
        float tx0, tx1; Tx(out tx0, out tx1);
        if (_draggingKeys)
        {
            if (!Ui.LeftDown) { _draggingKeys = false; _dragOrig.Clear(); _dragClickedKey = null; body.ReleasePointer(); return; }
            float curRaw = XToTimeRaw(local.X, tx0, tx1, dur);
            int deltaFrames = (int)MathF.Round((curRaw - _dragStartRawTime) * fps);
            if (deltaFrames != _dragLastDeltaFrames)
            {
                var touched = new HashSet<int>();
                foreach (var s in _keySelection)
                {
                    if (s.Track < 0 || s.Track >= _clip.Tracks.Count) continue;
                    if (!_dragOrig.TryGetValue(s.Key, out float orig)) continue;
                    float nt = AnimationClipEditOps.SnapToFrame(_clip, orig + deltaFrames / fps);
                    nt = Math.Clamp(nt, 0f, _clip.Duration);
                    AnimationClipEditOps.SetKeyRefTime(s.Key, nt);
                    touched.Add(s.Track);
                }
                foreach (var ti in touched) AnimationClipEditOps.SortKeys(_clip.Tracks[ti]);
                if (touched.Count > 0) MarkDirty();
                if (deltaFrames != 0) _dragMoved = true;
                _dragLastDeltaFrames = deltaFrames;
            }
        }
        else if (_boxSelecting && Ui.LeftDown)
        {
            _boxCur = local;
            if (MathF.Abs(local.X - _boxStart.X) > 3f || MathF.Abs(local.Y - _boxStart.Y) > 3f) _boxMoved = true;
        }
        else if (_scrubbing && Ui.LeftDown)
        {
            _time = AnimationClipEditOps.SnapToFrame(_clip, XToTime(local.X, tx0, tx1, dur));
        }
    }

    private void SheetReleased(SheetBody body, PointerEvent e)
    {
        if (_clip == null || e.Button != UiMouseButton.Left) return;
        var local = BodyLocal(body, e.Position); float bx = body.Bounds.X, by = body.Bounds.Y;
        float dur = MathF.Max(0.0001f, _clip.Duration); float tx0, tx1; Tx(out tx0, out tx1);
        if (_draggingKeys)
        {
            if (!_dragMoved && _keySelection.Count > 1 && _dragClickedKey != null) SelectKeyOnly(_dragClickedTrack, _dragClickedKey);
            _draggingKeys = false; _dragOrig.Clear(); _dragClickedKey = null; body.ReleasePointer();
            _time = AnimationClipEditOps.ClampTime(_clip, _time);
            return;
        }
        if (_boxSelecting)
        {
            _boxCur = local;
            if (_boxMoved)
            {
                float b0 = MathF.Min(_boxStart.X, _boxCur.X), b1 = MathF.Max(_boxStart.X, _boxCur.X);
                float c0 = MathF.Min(_boxStart.Y, _boxCur.Y), c1 = MathF.Max(_boxStart.Y, _boxCur.Y);
                for (int i = 0; i < _clip.Tracks.Count; i++)
                {
                    float ky = TopPad + i * RowH + RowH * 0.5f;
                    if (ky < c0 - 2f || ky > c1 + 2f) continue;
                    var tr = _clip.Tracks[i]; int n = AnimationClipEditOps.KeyCount(tr);
                    for (int k = 0; k < n; k++)
                    {
                        float kx = TimeToX(AnimationClipEditOps.KeyTime(tr, k), tx0, tx1, dur);
                        if (kx < b0 - 4f || kx > b1 + 4f) continue;
                        var kr = AnimationClipEditOps.KeyRef(tr, k);
                        if (!IsKeySelected(i, kr)) { _keySelection.Add(new KeySelection { Track = i, Key = kr }); if (_selectedTrack < 0) _selectedTrack = i; }
                    }
                }
            }
            _boxSelecting = false; body.ReleasePointer();
            return;
        }
        if (_scrubbing) { _scrubbing = false; body.ReleasePointer(); }
        _time = AnimationClipEditOps.ClampTime(_clip, _time);
    }

    private void SheetWheel(SheetBody body, WheelEvent e)
    {
        // ScrollView parent handles wheel bubbling: let it bubble by not handling here.
    }

    private void SheetKey(SheetBody body, KeyEvent e)
    {
        if (_clip == null || _viewMode != 0) return;
        if (e.Key == UiKey.Delete && _keySelection.Count > 0) { DeleteSelectedKeys(); e.Handle(); }
        else if ((e.Key == UiKey.Delete || e.Key == UiKey.Backspace) && _keySelection.Count == 0 && _selectedTrack >= 0) { DeleteTrackAt(_selectedTrack); e.Handle(); }
    }

    // ================================================================ relative path helper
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

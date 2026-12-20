using System.Numerics;
using LinkEngine.Core;
using LinkEngine.UI;

namespace LinkEngine.Editor.Automation;

/// <summary>
/// Frame-driven interaction helper for automation scripts. Every action is scheduled on the shared <see cref="FrameScript"/>
/// and dispatched through <see cref="InputRouter"/>, so it exercises the same hit-testing, focus and callback path as a
/// real user. Widgets are addressed by their layout id (see <see cref="EditorApplication.TryGetRect"/>) — no pixel
/// coordinates are hard-coded in tests.
/// </summary>
public sealed class UiRobot
{
    private readonly EditorApplication _app;
    private readonly FrameScript _script;
    private readonly TestReporter _report;

    public UiRobot(EditorApplication app, FrameScript script, TestReporter report, int startFrame = 12)
    {
        _app = app; _script = script; _report = report; Frame = startFrame;
    }

    /// <summary>Frame cursor: the frame the next scheduled action will run on.</summary>
    public int Frame { get; private set; }

    public bool TryRect(string id, out RectF rect) => _app.TryGetRect(id, out rect);

    /// <summary>Schedules an arbitrary action <paramref name="delay"/> frames ahead of the cursor.</summary>
    public UiRobot At(int delay, string caseName, Action action)
    {
        Frame += Math.Max(0, delay);
        _script.At(Frame, caseName, action);
        return this;
    }

    /// <summary>Moves the pointer to the centre of <paramref name="id"/> after <paramref name="delay"/> frames.</summary>
    public UiRobot MoveTo(string id, int delay = 2)
    {
        Frame += delay;
        _script.At(Frame, "move:" + id, () =>
        {
            if (_app.TryGetRect(id, out var r)) _app.Input.SetMouse(r.Center);
        });
        return this;
    }

    /// <summary>Schedules a check that runs <paramref name="delay"/> frames ahead; failures are reported under <paramref name="caseName"/>.</summary>
    public UiRobot Check(string caseName, Func<bool> verify, int delay = 1)
    {
        Frame += Math.Max(0, delay);
        _script.At(Frame, caseName, () => _report.Check(caseName, verify != null && verify()));
        return this;
    }

    /// <summary>Schedules a named action one frame ahead (state snapshots, custom probes).</summary>
    public UiRobot Do(string caseName, Action action)
    {
        Frame += 1;
        _script.At(Frame, caseName, action);
        return this;
    }

    /// <summary>Asserts immediately (used from inside scheduled steps).</summary>
    public bool Assert(string caseName, bool condition, string detail = null) => _report.Check(caseName, condition, detail);

    /// <summary>
    /// Full click on the centre of a widget: pointer move, then press and release on separate frames (the path a real
    /// user click takes), then the verification on the settle frame.
    /// </summary>
    public UiRobot Click(string id, string caseName, Func<bool> verify = null, int settle = 5)
    {
        bool missing = false;
        int f0 = Frame + 2;
        _script.At(f0, caseName, () =>
        {
            if (!_app.TryGetRect(id, out var r)) { missing = true; _report.Fail(caseName, $"widget '{id}' was not laid out"); return; }
            _app.Input.SetMouse(r.Center);
        });
        _script.At(f0 + 2, caseName, () => { if (!missing) _app.Input.MouseDown(MouseButton.Left); });
        _script.At(f0 + 4, caseName, () => { if (!missing) _app.Input.MouseUp(MouseButton.Left); });
        _script.At(f0 + 4 + Math.Max(1, settle), caseName, () => { if (!missing && verify != null) _report.Check(caseName, verify()); });
        Frame = f0 + 4 + Math.Max(1, settle) + 1;
        return this;
    }

    /// <summary>Press and release inside a single frame (fast click). Guards the same-frame edge case of the click state machine.</summary>
    public UiRobot QuickClick(string id, string caseName, Func<bool> verify = null, int settle = 5)
    {
        bool missing = false;
        int f0 = Frame + 2;
        _script.At(f0, caseName, () =>
        {
            if (!_app.TryGetRect(id, out var r)) { missing = true; _report.Fail(caseName, $"widget '{id}' was not laid out"); return; }
            _app.Input.SetMouse(r.Center);
        });
        _script.At(f0 + 2, caseName, () => { if (!missing) { _app.Input.MouseDown(MouseButton.Left); _app.Input.MouseUp(MouseButton.Left); } });
        _script.At(f0 + 2 + Math.Max(1, settle), caseName, () => { if (!missing && verify != null) _report.Check(caseName, verify()); });
        Frame = f0 + 2 + Math.Max(1, settle) + 1;
        return this;
    }

    /// <summary>Clicks a specific point inside a widget (for sub-targets such as the foldout arrow of a hierarchy row).</summary>
    public UiRobot ClickOn(string anchorId, Func<RectF, Vector2> pick, string caseName, Func<bool> verify = null, int settle = 4)
    {
        bool missing = false;
        int f0 = Frame + 2;
        _script.At(f0, caseName, () =>
        {
            if (!_app.TryGetRect(anchorId, out var r)) { missing = true; _report.Fail(caseName, $"widget '{anchorId}' was not laid out"); return; }
            _app.Input.SetMouse(pick(r));
        });
        _script.At(f0 + 2, caseName, () => { if (!missing) _app.Input.MouseDown(MouseButton.Left); });
        _script.At(f0 + 4, caseName, () => { if (!missing) _app.Input.MouseUp(MouseButton.Left); });
        if (verify != null) _script.At(f0 + 4 + Math.Max(1, settle), caseName, () => { if (!missing) _report.Check(caseName, verify()); });
        Frame = f0 + 4 + Math.Max(1, settle) + 1;
        return this;
    }

    /// <summary>Clicks a widget while holding a modifier key (Ctrl-click / Shift-click) down for the whole press+release.</summary>
    public UiRobot ClickWithModifier(Key modifier, string id, string caseName, Func<bool> verify = null, int settle = 4)
    {
        bool missing = false;
        int f0 = Frame + 2;
        _script.At(f0, caseName, () =>
        {
            if (!_app.TryGetRect(id, out var r)) { missing = true; _report.Fail(caseName, $"widget '{id}' was not laid out"); return; }
            _app.Input.SetMouse(r.Center);
        });
        _script.At(f0 + 1, caseName, () => { if (!missing) _app.Input.KeyDown(modifier); });
        _script.At(f0 + 3, caseName, () => { if (!missing) _app.Input.MouseDown(MouseButton.Left); });
        _script.At(f0 + 5, caseName, () => { if (!missing) _app.Input.MouseUp(MouseButton.Left); });
        _script.At(f0 + 7, caseName, () => { if (!missing) _app.Input.KeyUp(modifier); });
        if (verify != null) _script.At(f0 + 7 + Math.Max(1, settle), caseName, () => { if (!missing) _report.Check(caseName, verify()); });
        Frame = f0 + 7 + Math.Max(1, settle) + 1;
        return this;
    }

    /// <summary>Ctrl-click (toggle membership in the selection).</summary>
    public UiRobot CtrlClick(string id, string caseName, Func<bool> verify = null, int settle = 4) => ClickWithModifier(Key.LeftControl, id, caseName, verify, settle);

    /// <summary>Advances the frame cursor without scheduling anything (e.g. to leave the double-click window).</summary>
    public UiRobot Wait(int frames) { Frame += Math.Max(0, frames); return this; }

    /// <summary>Presses inside <paramref name="fromId"/>, drags to a point inside <paramref name="toId"/> and releases there.</summary>
    public UiRobot DragTo(string fromId, Func<RectF, Vector2> fromPick, string toId, Func<RectF, Vector2> toPick, string caseName, Func<bool> verify = null, int steps = 6, int settle = 4)
    {
        bool missing = false;
        int f0 = Frame + 2;
        Vector2 origin = default, target = default;
        _script.At(f0, caseName, () =>
        {
            if (!_app.TryGetRect(fromId, out var a) || !_app.TryGetRect(toId, out var b)) { missing = true; _report.Fail(caseName, $"widget '{fromId}' or '{toId}' was not laid out"); return; }
            origin = fromPick(a); target = toPick(b);
            _app.Input.SetMouse(origin);
        });
        _script.At(f0 + 1, caseName, () => { if (!missing) _app.Input.MouseDown(MouseButton.Left); });
        for (int i = 1; i <= steps; i++)
        {
            int step = i; float t = step / (float)steps;
            _script.At(f0 + 1 + step, caseName, () => { if (!missing) _app.Input.SetMouse(origin + (target - origin) * t); });
        }
        _script.At(f0 + 2 + steps, caseName, () => { if (!missing) _app.Input.MouseUp(MouseButton.Left); });
        int end = f0 + 2 + steps + Math.Max(1, settle);
        if (verify != null) _script.At(end, caseName, () => { if (!missing) _report.Check(caseName, verify()); });
        Frame = end + 1;
        return this;
    }

    /// <summary>Clicks a computed screen point (e.g. a projected 3D object) resolved at run time; null aborts the case.</summary>
    public UiRobot ClickAt(Func<Vector2?> pointAt, string caseName, Func<bool> verify = null, int settle = 4)
    {
        bool missing = false;
        int f0 = Frame + 2;
        _script.At(f0, caseName, () =>
        {
            var p = pointAt();
            if (p == null) { missing = true; _report.Fail(caseName, "point provider returned null"); return; }
            _app.Input.SetMouse(p.Value);
        });
        _script.At(f0 + 2, caseName, () => { if (!missing) _app.Input.MouseDown(MouseButton.Left); });
        _script.At(f0 + 4, caseName, () => { if (!missing) _app.Input.MouseUp(MouseButton.Left); });
        if (verify != null) _script.At(f0 + 4 + Math.Max(1, settle), caseName, () => { if (!missing) _report.Check(caseName, verify()); });
        Frame = f0 + 4 + Math.Max(1, settle) + 1;
        return this;
    }

    /// <summary>Drags between two computed screen points resolved when the drag starts.</summary>
    public UiRobot DragPoints(Func<Vector2?> fromAt, Func<Vector2?> toAt, string caseName, Func<bool> verify = null, int steps = 8, int settle = 4)
    {
        bool missing = false;
        int f0 = Frame + 2;
        Vector2 origin = default, target = default;
        _script.At(f0, caseName, () =>
        {
            var a = fromAt(); var b = toAt();
            if (a == null || b == null) { missing = true; _report.Fail(caseName, "point provider returned null"); return; }
            origin = a.Value; target = b.Value;
            _app.Input.SetMouse(origin);
        });
        _script.At(f0 + 2, caseName, () => { if (!missing) _app.Input.MouseDown(MouseButton.Left); });
        for (int i = 1; i <= steps; i++)
        {
            int step = i; float t = step / (float)steps;
            _script.At(f0 + 2 + step, caseName, () => { if (!missing) _app.Input.SetMouse(origin + (target - origin) * t); });
        }
        _script.At(f0 + 3 + steps, caseName, () => { if (!missing) _app.Input.MouseUp(MouseButton.Left); });
        int end = f0 + 3 + steps + Math.Max(1, settle);
        if (verify != null) _script.At(end, caseName, () => { if (!missing) _report.Check(caseName, verify()); });
        Frame = end + 1;
        return this;
    }

    /// <summary>Right-clicks the centre of a widget (opens context menus).</summary>
    public UiRobot RightClick(string id, string caseName, Func<bool> verify = null, int settle = 4)
    {
        bool missing = false;
        int f0 = Frame + 2;
        _script.At(f0, caseName, () =>
        {
            if (!_app.TryGetRect(id, out var r)) { missing = true; _report.Fail(caseName, $"widget '{id}' was not laid out"); return; }
            _app.Input.SetMouse(r.Center);
        });
        _script.At(f0 + 2, caseName, () => { if (!missing) _app.Input.MouseDown(MouseButton.Right); });
        _script.At(f0 + 3, caseName, () => { if (!missing) _app.Input.MouseUp(MouseButton.Right); });
        if (verify != null) _script.At(f0 + 3 + Math.Max(1, settle), caseName, () => { if (!missing) _report.Check(caseName, verify()); });
        Frame = f0 + 3 + Math.Max(1, settle) + 1;
        return this;
    }

    /// <summary>Moves the pointer over a widget and sends wheel events (one per frame, like a real wheel).</summary>
    public UiRobot Scroll(string id, float dy, int repeat = 1)
    {
        int f0 = Frame + 2;
        _script.At(f0, "scroll:" + id, () => { if (_app.TryGetRect(id, out var r)) _app.Input.SetMouse(r.Center); });
        for (int i = 0; i < repeat; i++) _script.At(f0 + 1 + i, "scroll:" + id, () => _app.Input.Scroll(dy));
        Frame = f0 + 1 + repeat + 3;
        return this;
    }

    /// <summary>Hovers a widget without pressing, then verifies.</summary>
    public UiRobot Hover(string id, string caseName, Func<bool> verify, int settle = 3)
    {
        bool missing = false;
        int f0 = Frame + 2;
        _script.At(f0, caseName, () =>
        {
            if (!_app.TryGetRect(id, out var r)) { missing = true; _report.Fail(caseName, $"widget '{id}' was not laid out"); return; }
            _app.Input.SetMouse(r.Center);
        });
        _script.At(f0 + settle, caseName, () => { if (!missing) _report.Check(caseName, verify()); });
        Frame = f0 + settle + 1;
        return this;
    }

    /// <summary>Drags from a point by (dx, dy) over several frames, then releases.</summary>
    public UiRobot DragFrom(Vector2 from, float dx, float dy, string caseName, Func<bool> verify = null, int steps = 6, int settle = 4)
    {
        int f0 = Frame + 2;
        _script.At(f0, caseName, () => _app.Input.SetMouse(from));
        _script.At(f0 + 2, caseName, () => _app.Input.MouseDown(MouseButton.Left));
        for (int i = 1; i <= steps; i++)
        {
            int step = i;
            _script.At(f0 + 2 + step, caseName, () => _app.Input.SetMouse(from + new Vector2(dx * step / (float)steps, dy * step / (float)steps)));
        }
        _script.At(f0 + 3 + steps, caseName, () => _app.Input.MouseUp(MouseButton.Left));
        int end = f0 + 3 + steps + Math.Max(1, settle);
        if (verify != null) _script.At(end, caseName, () => _report.Check(caseName, verify()));
        Frame = end + 1;
        return this;
    }

    /// <summary>Clicks the centre of a registered widget and drags by (dx, dy); the pointer is moved to the widget first.</summary>
    public UiRobot Drag(string id, float dx, float dy, string caseName, Func<bool> verify = null, int steps = 6, int settle = 4)
    {
        bool missing = false;
        int f0 = Frame + 2;
        Vector2 origin = default;
        _script.At(f0, caseName, () =>
        {
            if (!_app.TryGetRect(id, out var r)) { missing = true; _report.Fail(caseName, $"widget '{id}' was not laid out"); return; }
            origin = new Vector2(r.X + MathF.Min(r.W * 0.5f, 12f), r.Center.Y);
            _app.Input.SetMouse(origin);
        });
        _script.At(f0 + 1, caseName, () => { if (!missing) _app.Input.MouseDown(MouseButton.Left); });
        for (int i = 1; i <= steps; i++)
        {
            int step = i;
            _script.At(f0 + 1 + step, caseName, () => { if (!missing) _app.Input.SetMouse(origin + new Vector2(dx * step / (float)steps, dy * step / (float)steps)); });
        }
        _script.At(f0 + 2 + steps, caseName, () => { if (!missing) _app.Input.MouseUp(MouseButton.Left); });
        int end = f0 + 2 + steps + Math.Max(1, settle);
        if (verify != null) _script.At(end, caseName, () => { if (!missing) _report.Check(caseName, verify()); });
        Frame = end + 1;
        return this;
    }

    /// <summary>Drags from a point derived from a widget rect (e.g. its right edge + 2px for a splitter).</summary>
    public UiRobot DragAnchor(string anchorId, Func<RectF, Vector2> pick, float dx, float dy, string caseName, Func<bool> verify = null, int steps = 6, int settle = 4)
    {
        bool missing = false;
        int f0 = Frame + 2;
        Vector2 origin = default;
        _script.At(f0, caseName, () =>
        {
            if (!_app.TryGetRect(anchorId, out var r)) { missing = true; _report.Fail(caseName, $"widget '{anchorId}' was not laid out"); return; }
            origin = pick(r);
            _app.Input.SetMouse(origin);
        });
        _script.At(f0 + 1, caseName, () => { if (!missing) _app.Input.MouseDown(MouseButton.Left); });
        for (int i = 1; i <= steps; i++)
        {
            int step = i;
            _script.At(f0 + 1 + step, caseName, () => { if (!missing) _app.Input.SetMouse(origin + new Vector2(dx * step / (float)steps, dy * step / (float)steps)); });
        }
        _script.At(f0 + 2 + steps, caseName, () => { if (!missing) _app.Input.MouseUp(MouseButton.Left); });
        int end = f0 + 2 + steps + Math.Max(1, settle);
        if (verify != null) _script.At(end, caseName, () => { if (!missing) _report.Check(caseName, verify()); });
        Frame = end + 1;
        return this;
    }

    /// <summary>Holds a key for <paramref name="frames"/> frames, then releases it.</summary>
    public UiRobot KeyHold(Key key, int frames, string caseName = "key")
    {
        int f0 = Frame + 1;
        _script.At(f0, caseName, () => _app.Input.KeyDown(key));
        _script.At(f0 + Math.Max(1, frames), caseName, () => _app.Input.KeyUp(key));
        Frame = f0 + Math.Max(1, frames) + 1;
        return this;
    }

    /// <summary>Taps a key (down, 2 frames, up).</summary>
    public UiRobot KeyTap(Key key, string caseName = "key")
    {
        int f0 = Frame + 1;
        _script.At(f0, caseName, () => _app.Input.KeyDown(key));
        _script.At(f0 + 2, caseName, () => _app.Input.KeyUp(key));
        Frame = f0 + 3;
        return this;
    }

    /// <summary>Holds a modifier and taps a key (e.g. Ctrl+A to select all in a focused text field).</summary>
    public UiRobot Chord(Key modifier, Key key)
    {
        int f0 = Frame + 1;
        _script.At(f0, "chord", () => _app.Input.KeyDown(modifier));
        _script.At(f0 + 1, "chord", () => _app.Input.KeyDown(key));
        _script.At(f0 + 2, "chord", () => _app.Input.KeyUp(key));
        _script.At(f0 + 3, "chord", () => _app.Input.KeyUp(modifier));
        Frame = f0 + 5;
        return this;
    }

    /// <summary>Types text into the focused text field on the next frame.</summary>
    public UiRobot Type(string text)
    {
        int f0 = Frame + 1;
        _script.At(f0, "type", () => _app.Input.Text(text));
        Frame = f0 + 1;
        return this;
    }

    /// <summary>Schedules closing the application a few frames after the cursor.</summary>
    public UiRobot Finish(int delay = 3)
    {
        Frame += delay;
        _script.At(Frame, "finish", () => _app.Close());
        return this;
    }
}

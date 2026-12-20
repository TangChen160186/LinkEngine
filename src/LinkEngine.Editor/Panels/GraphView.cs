using System.Numerics;
using LinkEngine.Core;
using LinkEngine.UI;

namespace LinkEngine.Editor;

/// <summary>Shared pan/zoom canvas helper for node graph editors. Pan with Space+LMB, Alt+LMB, RMB-drag or MMB; zoom with wheel.</summary>
public sealed class GraphView
{
    public Vector2 Pan { get; set; } = new(40, 40); // screen position of graph origin (canvas-local)
    public float Zoom { get; set; } = 1f;
    public bool IsPanning { get; private set; }
    private Vector2 _panStartMouse, _panStartPan;
    private bool _rmbPending; private Vector2 _rmbDownPos;
    private bool _panWithLeft, _panWithRight, _panWithMiddle;
    public Vector2 Mouse { get; private set; } // canvas-local mouse
    public bool ContextMenuRequested { get; private set; }
    public Vector2 ContextMenuGraphPos { get; private set; }

    public Vector2 ScreenToGraph(Vector2 canvasLocal) => (canvasLocal - Pan) / Zoom;
    public Vector2 GraphToScreen(Vector2 graph) => Pan + graph * Zoom;

    public void Reset() { Pan = new Vector2(40, 40); Zoom = 1f; IsPanning = false; _rmbPending = false; }

    public void Fit(RectF canvas, float minX, float minY, float maxX, float maxY, float pad = 50f)
    {
        float gw = MathF.Max(100f, maxX - minX), gh = MathF.Max(60f, maxY - minY);
        Zoom = Math.Clamp(MathF.Min((canvas.W - pad * 2) / gw, (canvas.H - pad * 2) / gh), 0.25f, 1.25f);
        Pan = new Vector2(canvas.W * 0.5f - (minX + maxX) * 0.5f * Zoom, canvas.H * 0.5f - (minY + maxY) * 0.5f * Zoom);
    }

    /// <summary>Call at the start of canvas drawing. Coordinates are canvas-local. Returns true when panning consumed the mouse.</summary>
    public bool HandleInput(UiContext ui, RectF canvas, bool hovered)
    {
        ContextMenuRequested = false;
        var input = ui.Input; Mouse = input.Mouse - canvas.TopLeft;
        // wheel zoom around the cursor (works with trackpads and mice, no modifier needed)
        if (hovered && input.Scroll.Y != 0 && !ui.IsEditing && !ui.HasPopup)
        {
            var before = ScreenToGraph(Mouse);
            Zoom = Math.Clamp(Zoom * MathF.Pow(1.12f, input.Scroll.Y), 0.25f, 2.4f);
            Pan = Mouse - before * Zoom;
        }
        if (!IsPanning && !ui.HasPopup && !ui.IsEditing && hovered && !_rmbPending)
        {
            bool space = input.KeyDown(Key.Space);
            if (input.LeftPressed && (space || input.Alt)) { StartPan(input.Mouse, 0); }
            else if (input.RightPressed && !input.Alt) { _rmbPending = true; _rmbDownPos = input.Mouse; _panStartPan = Pan; _panStartMouse = input.Mouse; }
            else if (input.MiddlePressed) { StartPan(input.Mouse, 2); }
        }
        if (_rmbPending)
        {
            if (!input.RightDown) { if ((input.Mouse - _rmbDownPos).Length() < 5f) { ContextMenuRequested = true; ContextMenuGraphPos = ScreenToGraph(input.Mouse - canvas.TopLeft); } _rmbPending = false; }
            else if ((input.Mouse - _rmbDownPos).Length() > 5f) { IsPanning = true; _panWithRight = true; _rmbPending = false; }
        }
        if (IsPanning)
        {
            bool stillDown = (_panWithLeft && input.LeftDown) || (_panWithRight && input.RightDown) || (_panWithMiddle && input.MiddleDown);
            if (stillDown) Pan = _panStartPan + (input.Mouse - _panStartMouse);
            else { IsPanning = false; _panWithLeft = _panWithRight = _panWithMiddle = false; }
        }
        return IsPanning || _rmbPending;
    }

    private void StartPan(Vector2 mouse, int button) { IsPanning = true; _panWithLeft = button == 0; _panWithMiddle = button == 2; _rmbPending = false; _panStartMouse = mouse; _panStartPan = Pan; }
}

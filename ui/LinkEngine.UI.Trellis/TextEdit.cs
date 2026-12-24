namespace LinkEngine.UI.Trellis;

/// <summary>
/// Single-line text editing model shared by text/numeric controls: text, caret + selection anchor, undo stack,
/// word/line navigation and range replacement. Rendering stays in the widget; this class owns the editing semantics.
/// </summary>
public sealed class TextEdit
{
    private readonly List<(string text, int caret, int anchor)> _undo = new();
    private const int MaxUndo = 128;

    public string Text { get; private set; } = "";
    public int Caret { get; private set; }
    public int Anchor { get; private set; }

    public bool HasSelection => Caret != Anchor;
    public int SelStart => Math.Min(Caret, Anchor);
    public int SelEnd => Math.Max(Caret, Anchor);
    public string SelectedText => HasSelection ? Text[SelStart..SelEnd] : "";

    public void BeginEdit(string text)
    {
        Text = text ?? ""; Caret = Anchor = Text.Length; _undo.Clear();
    }

    public void SetText(string text) { Text = text ?? ""; Clamp(); }

    public void SetSelection(int anchor, int caret) { Anchor = Math.Clamp(anchor, 0, Text.Length); Caret = Math.Clamp(caret, 0, Text.Length); }

    public void SelectAll() { Anchor = 0; Caret = Text.Length; }

    public void SetCaret(int index, bool extendSelection)
    {
        index = Math.Clamp(index, 0, Text.Length);
        Caret = index;
        if (!extendSelection) Anchor = index;
    }

    private void Clamp() { if (Caret > Text.Length) Caret = Text.Length; if (Anchor > Text.Length) Anchor = Text.Length; }

    private void RecordUndo()
    {
        _undo.Add((Text, Caret, Anchor));
        if (_undo.Count > MaxUndo) _undo.RemoveAt(0);
    }

    public void Replace(int start, int length, string replacement)
    {
        start = Math.Clamp(start, 0, Text.Length);
        length = Math.Clamp(length, 0, Text.Length - start);
        replacement ??= "";
        RecordUndo();
        Text = Text[..start] + replacement + Text[(start + length)..];
        Caret = Anchor = start + replacement.Length;
    }

    public void Insert(string text) => Replace(SelStart, SelEnd - SelStart, text ?? "");

    public bool Backspace()
    {
        if (HasSelection) { Replace(SelStart, SelEnd - SelStart, ""); return true; }
        if (Caret <= 0) return false;
        Replace(Caret - 1, 1, ""); return true;
    }

    public bool Delete()
    {
        if (HasSelection) { Replace(SelStart, SelEnd - SelStart, ""); return true; }
        if (Caret >= Text.Length) return false;
        Replace(Caret, 1, ""); return true;
    }

    public bool DeleteWordBackward()
    {
        if (HasSelection) { Replace(SelStart, SelEnd - SelStart, ""); return true; }
        if (Caret <= 0) return false;
        int start = PreviousWord(Caret);
        Replace(start, Caret - start, ""); return true;
    }

    public static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    public int PreviousWord(int index)
    {
        index = Math.Clamp(index, 0, Text.Length);
        while (index > 0 && !IsWordChar(Text[index - 1])) index--;
        while (index > 0 && IsWordChar(Text[index - 1])) index--;
        return index;
    }

    public int NextWord(int index)
    {
        index = Math.Clamp(index, 0, Text.Length);
        if (index < Text.Length && IsWordChar(Text[index])) while (index < Text.Length && IsWordChar(Text[index])) index++;
        while (index < Text.Length && !IsWordChar(Text[index])) index++;
        return index;
    }

    /// <summary>Moves the caret one step (or one word when <paramref name="byWord"/>). A plain Left/Right collapses a selection to its edge.</summary>
    public void Move(int direction, bool extendSelection, bool byWord = false)
    {
        if (!extendSelection && HasSelection && !byWord)
        {
            SetCaret(direction < 0 ? SelStart : SelEnd, false);
            return;
        }
        int pos = Caret;
        if (byWord) pos = direction < 0 ? PreviousWord(pos) : NextWord(pos);
        else pos = Math.Clamp(pos + direction, 0, Text.Length);
        SetCaret(pos, extendSelection);
    }

    public void MoveTo(int index, bool extendSelection) => SetCaret(index, extendSelection);

    public bool Undo()
    {
        if (_undo.Count == 0) return false;
        var last = _undo[^1]; _undo.RemoveAt(_undo.Count - 1);
        Text = last.text; Caret = Math.Clamp(last.caret, 0, Text.Length); Anchor = Math.Clamp(last.anchor, 0, Text.Length);
        return true;
    }
}

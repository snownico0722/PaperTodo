using System.Windows.Input;

namespace PaperTodo;

internal sealed partial class MarkdownSemanticPresentation
{
    // Restrict local redraws to a completed AvalonEdit text-entry transaction or the
    // note's own Backspace command. A matching Document.Change by itself is NOT proof:
    // Undo/Redo, IME and non-input callers can still restore the caret on another line.
    private readonly record struct LineInput(int Line, int Offset, int Length, string? Inserted)
    {
        public int Delta => Inserted?.Length ?? -1;
        public int ChangeOffset => Offset + Math.Min(0, Delta);
        public int FinalCaret => Offset + Delta;
    }

    private LineInput? _lineInput, _pendingLineEdit;
    private bool _lineInputCompleted;

    private void BeginTyping(object sender, TextCompositionEventArgs e)
    {
        _lineInput = null;
        if (!e.Handled && e.Text.Length > 0 && !e.Text.AsSpan().ContainsAny('\r', '\n', '\t') &&
            e.TextComposition.GetType() == typeof(TextComposition) &&
            e.TextComposition.AutoComplete == TextCompositionAutoComplete.On &&
            string.IsNullOrEmpty(e.TextComposition.CompositionText) &&
            string.IsNullOrEmpty(e.SystemText) && string.IsNullOrEmpty(e.ControlText))
            BeginLineInput(e.Text);
    }

    private void EndTyping(object sender, TextCompositionEventArgs e) => EndLineInput(e.Text.Length);

    private void NoteBackspace(bool starting)
    {
        if (starting) BeginLineInput(null);
        else EndLineInput(-1);
    }

    private bool CanUseLocalView => !_disposed && FullRevealEnabled && !_revealGestureFrozen &&
        !_transientFindReveal.Active && !_localRedrawQueued &&
        // Both snapshots must still prove that every affected delimiter is on this row.
        (_fadeTimer?.IsEnabled != true || _lastRevealCaretLine == CaretReveal.CaretLineZeroBased) &&
        !_editor.IsReadOnly && _editor.SelectionLength == 0 && !_editor.TextArea.OverstrikeMode;

    private void BeginLineInput(string? inserted)
    {
        _lineInput = null;
        if (_redrawQueued || !CanUseLocalView || _editor.Document is not { } doc ||
            doc.IsInUpdate || !doc.UndoStack.AcceptChanges ||
            doc.TextLength < MarkdownSemanticDocument.FullParseThresholdChars) return;

        int caret = _editor.CaretOffset;
        var line = doc.GetLineByOffset(caret);
        int index = line.LineNumber - 1;
        if (CaretReveal != new MarkdownCaretReveal(caret, index) ||
            _collapseTable == null || _collapseTable.Caret != CaretReveal ||
            caret - (inserted == null ? 1 : 0) <= line.Offset || caret > line.EndOffset) return;
        // Keep ASCII Markdown prefixes and indentation out, but allow prose such as “你好” or 《书名》.
        char first = doc.GetCharAt(line.Offset);
        if (!char.IsLetterOrDigit(first) && (char.IsAscii(first) || !char.IsPunctuation(first))) return;
        _lineInput = new LineInput(index, caret, doc.TextLength, inserted);
    }

    // Even unchanged multiline syntax may reveal or hide a remote delimiter when
    // the caret crosses its boundary. Check both snapshots before limiting redraw.
    private static bool HasOnlyLocalInlines(MarkdownSemanticSnapshot snapshot, int index)
    {
        if ((uint)index >= (uint)snapshot.LineCount || snapshot.GetLine(index) != default)
            return false;
        int start = snapshot.LineStarts[index];
        int next = index + 1 < snapshot.LineCount ? snapshot.LineStarts[index + 1] : int.MaxValue;
        foreach (var span in snapshot.SpansForLine(index))
            if (span.Start < start || span.End >= next) return false;
        foreach (var link in snapshot.LinksForLine(index))
            if (link.Start < start || link.End >= next) return false;
        return true;
    }

    // Called synchronously by TextChanged, before final caret publication.
    private bool TryQueueLineInput(MarkdownSourceChange? change)
    {
        var input = _lineInput;
        _lineInput = null;
        if (_redrawQueued || input is not { } edit || !CanUseLocalView ||
            change is not { CoversActualEdit: true, SingleLineOffset: int at } update || at != edit.ChangeOffset ||
            !HasOnlyLocalInlines(update.OldSnapshot, edit.Line) || !HasOnlyLocalInlines(update.NewSnapshot, edit.Line) ||
            !update.NewSnapshot.OtherLinesUnchanged(update.OldSnapshot, update.Window, edit.Line))
            return false;

        var doc = _editor.Document;
        var line = doc.GetLineByOffset(at);
        if (line.LineNumber - 1 != edit.Line || doc.TextLength != edit.Length + edit.Delta ||
            !doc.UndoStack.AcceptChanges)
            return false;
        if (edit.Inserted is { } text)
        {
            if (text.Length > doc.TextLength - at) return false;
            for (var i = 0; i < text.Length; i++)
                if (doc.GetCharAt(at + i) != text[i]) return false;
        }

        _lineInputCompleted = false;
        _pendingLineEdit = edit;
        ScheduleRedraw(line.Offset, line.Length);
        return true;
    }

    private bool AtExpectedCaret(LineInput e) =>
        CanUseLocalView && _editor.Document is { IsInUpdate: false } doc &&
        doc.TextLength == e.Length + e.Delta && _editor.CaretOffset == e.FinalCaret &&
        CaretReveal == new MarkdownCaretReveal(e.FinalCaret, e.Line) &&
        _collapseTable != null && _collapseTable.Caret == CaretReveal;

    // TextEntered/Backspace return follows EndUpdate and caret publication. Render priority
    // is only the second check. A skipped event or a nested dispatcher forces a full redraw.
    private void EndLineInput(int delta)
    {
        _lineInput = null;
        if (_pendingLineEdit is { } edit && delta == edit.Delta && !_redrawAllQueued)
            _lineInputCompleted = AtExpectedCaret(edit);
    }

    private bool MustExpandLineRedraw()
    {
        var pending = _pendingLineEdit;
        _pendingLineEdit = null;
        return pending is { } edit && (!_lineInputCompleted || !AtExpectedCaret(edit));
    }
}

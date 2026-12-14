using System.Windows.Input;

namespace PaperTodo;

internal sealed partial class MarkdownSemanticPresentation
{
    // Restrict this experiment to a completed AvalonEdit text-entry transaction or the
    // note's own Backspace command. A matching Document.Change by itself is NOT proof:
    // Undo/Redo, IME and non-input callers can still restore the caret on another line.
    private readonly record struct PlainInput(int Line, int Offset, int Length, char Value, int Delta)
    {
        public int ChangeOffset => Offset + Math.Min(0, Delta);
        public int FinalCaret => Offset + Delta;
    }

    private PlainInput? _intent, _candidate;
    private bool _commandCompleted;
    internal int SafeLocalHits { get; private set; }

    private void BeginTyping(object sender, TextCompositionEventArgs e)
    {
        _intent = null;
        if (!e.Handled && e.Text.Length == 1 && e.TextComposition.GetType() == typeof(TextComposition) &&
            e.TextComposition.AutoComplete == TextCompositionAutoComplete.On &&
            string.IsNullOrEmpty(e.TextComposition.CompositionText) &&
            string.IsNullOrEmpty(e.SystemText) && string.IsNullOrEmpty(e.ControlText))
            BeginPlainInput(1, e.Text[0]);
    }

    private void EndTyping(object sender, TextCompositionEventArgs e) => EndPlainInput(1);

    private void NoteBackspace(bool starting)
    {
        if (starting) BeginPlainInput(-1, default);
        else EndPlainInput(-1);
    }

    private bool CanUseLocalView => !_disposed && FullRevealEnabled && !_revealGestureFrozen &&
        !_transientFindReveal.Active && !_localRedrawQueued && _fadeTimer?.IsEnabled != true &&
        !_editor.IsReadOnly && _editor.SelectionLength == 0 && !_editor.TextArea.OverstrikeMode;

    private void BeginPlainInput(int delta, char value)
    {
        _intent = null;
        if (_redrawQueued || !CanUseLocalView || _editor.Document is not { } doc ||
            doc.IsInUpdate || !doc.UndoStack.AcceptChanges ||
            doc.TextLength < MarkdownSemanticDocument.FullParseThresholdChars) return;

        int caret = _editor.CaretOffset;
        var line = doc.GetLineByOffset(caret);
        int index = line.LineNumber - 1;
        if (CaretReveal != new MarkdownCaretReveal(caret, index) ||
            _collapseTable == null || _collapseTable.Caret != CaretReveal ||
            caret + Math.Min(delta, 0) <= line.Offset || caret > line.EndOffset ||
            !char.IsLetterOrDigit(doc.GetCharAt(line.Offset))) return;
        if (delta < 0) value = doc.GetCharAt(caret - 1);
        if (!char.IsLetterOrDigit(value)) return;
        _intent = new PlainInput(index, caret, doc.TextLength, value, delta);
    }

    private static bool PlainLine(MarkdownSemanticSnapshot snapshot, int index) =>
        (uint)index < (uint)snapshot.LineCount && snapshot.GetLine(index) == default &&
        snapshot.SpansForLine(index).IsEmpty && snapshot.LinksForLine(index).IsEmpty;

    // Called synchronously by TextChanged, before final caret publication.
    private bool TryQueuePlainInput(MarkdownSourceChange? change)
    {
        var input = _intent;
        _intent = null;
        if (_redrawQueued || input is not { } edit || !CanUseLocalView ||
            change is not { CoversActualEdit: true, SingleLineOffset: int at } update || at != edit.ChangeOffset ||
            !PlainLine(update.OldSnapshot, edit.Line) || !PlainLine(update.NewSnapshot, edit.Line) ||
            !update.NewSnapshot.OtherLinesUnchanged(update.OldSnapshot, update.Window, edit.Line))
            return false;

        var doc = _editor.Document;
        var line = doc.GetLineByOffset(at);
        if (line.LineNumber - 1 != edit.Line || doc.TextLength != edit.Length + edit.Delta ||
            !doc.UndoStack.AcceptChanges || (edit.Delta > 0 && doc.GetCharAt(at) != edit.Value))
            return false;

        _commandCompleted = false;
        _candidate = edit;
        ScheduleRedraw(line.Offset, line.Length);
        return true;
    }

    private bool AtExpectedCaret(PlainInput e) =>
        CanUseLocalView && _editor.Document is { IsInUpdate: false } doc &&
        doc.TextLength == e.Length + e.Delta && _editor.CaretOffset == e.FinalCaret &&
        CaretReveal == new MarkdownCaretReveal(e.FinalCaret, e.Line) &&
        _collapseTable != null && _collapseTable.Caret == CaretReveal;

    // TextEntered/Backspace return follows EndUpdate and caret publication. Render priority
    // is only the second check. A skipped event or a nested dispatcher forces a full redraw.
    private void EndPlainInput(int delta)
    {
        _intent = null;
        if (_candidate is { } edit && delta == edit.Delta && !_redrawAllQueued)
            _commandCompleted = AtExpectedCaret(edit);
    }

    private bool NeedsFullView()
    {
        var pending = _candidate;
        _candidate = null;
        if (pending is not { } edit) return false;
        if (_redrawAllQueued || !_commandCompleted || !AtExpectedCaret(edit)) return true;
        SafeLocalHits++;
        return false;
    }
}

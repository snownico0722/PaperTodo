using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Document;
using PaperTodo;

internal static partial class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (ClipboardImageChecks.TryRunClipboardMode(args, out var clipboardResult))
            return clipboardResult;

        new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (args is ["--benchmark-demand"])
        {
            RunOffDemandBenchmark();
            return 0;
        }
        if (args is ["--benchmark"] or ["--benchmark-notes"])
        {
            RunMarkdownBenchmark(args[0] == "--benchmark");
            return 0;
        }
        var failures = 0;
        ClipboardImageChecks.Run(Check);
        Check("Selection stays straight across blank lines and rounded on text", CheckNoteSelection);
        Check("Line spacing changes wrapped note lines in both modes", CheckNoteLineSpacing);
        Check("All note spacing levels render the installed regular and bold files", CheckCustomFontSpacing);
        Check("Pasting into an existing over-limit note permits corrections and deletions", () =>
        {
            using var editor = new Editor("abcdef");
            var box = editor.Box;
            // AvalonEdit raises Pasting on its TextArea. The control template attaches it
            // to MarkdownTextBox, where both production paste handlers are registered.
            var window = new Window { Content = box, Width = 320, Height = 160,
                ShowInTaskbar = false, ShowActivated = false };
            try
            {
                window.Show();
                window.UpdateLayout();
                Require(box.IsAncestorOf(box.TextArea), "native paste routes through the Markdown editor");
                var rejections = 0;
                box.PasteRejected += () => rejections++;
                box.MaxLength = 3;
                Clipboard.SetText("x");
                box.Select(0, 1);
                box.Paste();
                Equal("xbcdef", box.PersistentText, "equal-length correction survives");
                box.Select(1, 2);
                box.Paste();
                Equal("xxdef", box.PersistentText, "shortening can leave the note above the cap");
                box.Select(1, 0);
                box.Paste();
                Equal("xxdef", box.PersistentText, "growth stays blocked after shortening");
                Equal(1, rejections, "only the growing paste raises the rejection notice");
                box.Select(0, 2);
                box.WrapSelection("**", "**");
                Equal("xxdef", box.PersistentText, "formatting cannot grow the same note");

                box.MaxLength = 9;
                box.Text = "ab\r\ncd";
                box.Select(2, 0);
                Clipboard.SetText("x\ny");
                box.Paste();
                Equal("ab\r\ncd", box.PersistentText, "paste length includes the document's actual newline");
                Equal(2, rejections, "the normalized paste is rejected before it exceeds the limit");
            }
            finally { window.Close(); }
        });
        Check("Off defers semantics and repeated mode switches preserve editing state", CheckRenderModes);
        Check("Off list Enter agrees with full Markdig at the document tail", CheckOffListTail);
        Check("Off link hit testing respects token, mode and remote code boundaries", CheckOffLinkDemand);
        Check("Off still resolves literal links, excluding code", () =>
        {
            const string plain = "ordinary HTTP text";
            const string url = "hTtPs://example.com/test";
            using var editor = new Editor(plain + "\n\n`" + url + "`");
            var box = editor.Box;
            box.SetMarkdownRenderMode(MarkdownRenderModes.Off);
            Pump();
            FirstLineWidth(box);
            bool Hit(int offset)
            {
                var segment = new TextSegment { StartOffset = offset, Length = 2 };
                var rect = ICSharpCode.AvalonEdit.Rendering.BackgroundGeometryBuilder
                    .GetRectsForSegment(box.TextArea.TextView, segment, true).First();
                return box.TryGetOpenableLinkFromTextViewPoint(
                    new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2), out _);
            }
            Require(!Hit(10) && !editor.HasSnapshot, "ordinary HTTP text does not request semantics");
            box.Document.Replace(0, plain.Length, url);
            Pump();
            FirstLineWidth(box);
            Require(Hit(10), "a mixed-case literal URL opens after editing the same line");
            Require(!Hit(url.Length + 13), "inline code remains inert");
        });
        Check("Long first and last lines preserve script and image rules", () =>
        {
            var box = new MarkdownTextBox();
            foreach (var row in new[] { "", new string('a', 12000), "  ", "  !PoWeRf  ", "\t!pwsh",
                         "!unknown", "text !p", "\u3000![image](i:123)", "![image](i:123)", "![" })
            {
                box.Text = row;
                var first = box.Document.GetLineByNumber(1);
                Equal(ScriptExecutionService.IsMarker(row),
                    ScriptExecutionService.IsMarker(box.GetMarkerLine(first, "!")), "first-line marker");
                var anchor = MarkdownImageReferences.TryParseReferenceLine(row, out _);
                Equal(anchor ? row + Environment.NewLine : row, box.Text, "structural delimiter");
            }
        });
        Check("Image presence hints retain the semantic image rules", () =>
        {
            foreach (var (text, expected) in new[]
            {
                ("", false), ("ordinary note", false), ("api: a false positive", false),
                ("~~~\n![image](i:123)\n~~~", false), ("![image](i:123)", true),
                ("  ![image](i: 123)\n", true)
            })
                Equal(expected, MarkdownTextBox.HasInternalImageReference(text), "internal image: " + text);
        });
        Check("Full plain typing, Backspace and late caret movement keep visible rows current", CheckPlainTyping);
        Check("Full local typing preserves inline layout, selections and undo", CheckFullInlineTyping);
        Check("Repeated fence rows stay synchronized after deletion and undo", CheckRepeatedFences);
        Check("Full edit refreshes the other end of a multiline span", () => CheckFullEditRedraw(false));
        Check("Full undo clears a reveal beyond the edit window", () => CheckFullEditRedraw(true));
        Check("Large edits retain correct layout across queued changes", () =>
        {
            var source = "**title**\n\n" + string.Concat(Enumerable.Repeat("plain paragraph\n\n", 700));
            using var editor = new Editor(source);
            var box = editor.Box;
            box.SetPreviewMode(true);
            Pump();
            var width = FirstLineWidth(box);
            box.Document.Insert(3, "longer");
            Pump();
            Require(FirstLineWidth(box) > width, "local edit changes width");
            box.Document.Remove(3, 6);
            box.Document.Insert(0, "prefix ");
            box.Document.Remove(0, 7);
            Pump();
            Near(width, FirstLineWidth(box), "coalesced edits restore width");
            Equal(source, box.Text, "source round trip");
        });
        Check("Full mode preserves quote source and undo history", () =>
        {
            foreach (var source in new[] { "- > a\n  > b", "1. > a\n   > b", "> a\nb", "> a\n> > b\nlazy" })
            {
                foreach (var fullBeforeSemantics in new[] { false, true })
                {
                    using var editor = new Editor(source, fullBeforeSemantics);
                    Pump();
                    Equal(source, editor.Box.Text, "loading Full keeps source");
                    editor.Box.SetPreviewMode(true);
                    editor.Box.SetMarkdownRenderMode(MarkdownRenderModes.Basic);
                    editor.Box.SetMarkdownRenderMode(MarkdownRenderModes.Full);
                    editor.Box.SetPreviewMode(false);
                    Pump();
                    Equal(source, editor.Box.Text, "presentation changes keep source");
                    Require(!editor.Box.CanUndo, "presentation must not add an undo operation");
                }
            }
        });

        Check("Multiline quote insertion has one undo and redo", () =>
        {
            using var editor = new Editor("");
            const string source = "> a\nb";
            editor.Box.TextArea.PerformTextInput(source);
            Pump();
            Equal(source, editor.Box.Text, "inserted Markdown stays exact");
            editor.Box.Undo();
            Pump();
            Equal("", editor.Box.Text, "one undo removes the insertion");
            Require(!editor.Box.CanUndo, "no extra normalization undo operation");
            editor.Box.Redo();
            Pump();
            Equal(source, editor.Box.Text, "redo restores the exact insertion");
        });

        Check("Explicit Enter still continues a quote in one undo group", () =>
        {
            using var editor = new Editor("> a\n> b");
            editor.Box.CaretOffset = editor.Box.Text.Length;
            Require(editor.Box.TryHandleSemanticEnter(), "Enter handled");
            Pump();
            Equal("> a\n> b" + Environment.NewLine + "> ", editor.Box.Text, "Enter continues quote");
            Equal(editor.Box.Text.Length, editor.Box.CaretOffset, "caret follows prefix");
            editor.Box.Undo();
            Pump();
            Equal("> a\n> b", editor.Box.Text, "one undo removes the newline and prefix");
        });

        Check("Rendered task checkbox toggles source with independent undo steps", () =>
        {
            const string source = "- [ ] todo\n\nplain";
            using var editor = new Editor(source);
            var box = editor.Box;
            box.SetPreviewMode(true);
            Pump();
            var point = TaskCheckBoxCenter(box);

            Require(box.TryToggleRenderedTaskCheckBoxAtPoint(point), "unchecked rendered task activates");
            Pump();
            Equal("- [x] todo\n\nplain", box.Text, "first click checks the Markdown marker");

            Require(box.TryToggleRenderedTaskCheckBoxAtPoint(point), "checked rendered task activates");
            Pump();
            Equal(source, box.Text, "second click unchecks the Markdown marker");

            box.Undo();
            Pump();
            Equal("- [x] todo\n\nplain", box.Text, "one undo restores the previous checked state");
            box.Undo();
            Pump();
            Equal(source, box.Text, "second undo restores the original unchecked state");
            Require(!box.CanUndo, "rendered task clicks add no extra undo operations");
        });

        Check("Rendered task checkbox only activates while the Full marker is rendered", () =>
        {
            const string source = "- [ ] todo\n\nplain";
            using var editor = new Editor(source);
            var box = editor.Box;
            box.SetPreviewMode(true);
            Pump();
            var point = TaskCheckBoxCenter(box);

            box.SetMarkdownRenderMode(MarkdownRenderModes.Basic);
            Pump();
            Require(!box.TryToggleRenderedTaskCheckBoxAtPoint(point), "Basic mode has no rendered task interaction");
            Equal(source, box.Text, "Basic mode leaves source untouched");

            box.SetMarkdownRenderMode(MarkdownRenderModes.Full);
            box.SetPreviewMode(false);
            box.CaretOffset = source.IndexOf("todo", StringComparison.Ordinal);
            Pump();
            Require(!box.TryToggleRenderedTaskCheckBoxAtPoint(point), "revealed Full task marker stays normal source text");
            Equal(source, box.Text, "revealed marker leaves source untouched");

            box.SetPreviewMode(true);
            Pump();
            Require(box.TryToggleRenderedTaskCheckBoxAtPoint(point), "Full preview renders an activatable task checkbox");
            Pump();
            Equal("- [x] todo\n\nplain", box.Text, "Full preview activation updates the source");
        });

        Check("Rendered task markers keep every source caret boundary reachable", () =>
        {
            using var editor = new Editor("- [x] task");
            editor.Box.SetPreviewMode(true);
            Pump();
            FirstLineWidth(editor.Box);
            var visual = editor.Box.TextArea.TextView.GetOrConstructVisualLine(editor.Box.Document.GetLineByNumber(1));
            var column = -1;
            foreach (var direction in new[] { LogicalDirection.Forward, LogicalDirection.Backward })
            {
                // Start the reverse walk just beyond the prefix end found by the forward walk.
                if (direction == LogicalDirection.Backward) column++;
                var expected = direction == LogicalDirection.Forward
                    ? Enumerable.Range(0, 7) : Enumerable.Range(0, 7).Reverse();
                foreach (var offset in expected)
                {
                    column = visual.GetNextCaretPosition(column, direction, CaretPositioningMode.Normal, allowVirtualSpace: false);
                    Require(column >= 0, $"{direction} caret reaches source offset {offset}");
                    Equal(offset, visual.GetRelativeOffset(column), $"{direction} task marker caret boundary");
                }
            }
        });

        Check("WPF collapse restores link and emphasis widths after editing", () =>
        {
            foreach (var syntax in new[] {
                "[b](https://example.com/a\\*b)",
                "[b](https://example.com \"a\\*b\")",
                "**abc**"
            })
            {
                var source = syntax + "\n\nplain";
                using var editor = new Editor(source);
                var box = editor.Box;
                box.SetPreviewMode(true);
                Pump();
                var initialWidth = FirstLineWidth(box);
                box.BeginCaretRevealGesture();
                box.SetPreviewMode(false);
                box.CaretOffset = 1;
                Near(initialWidth, FirstLineWidth(box), "entry gesture freezes layout");
                box.EndCaretRevealGesture();
                Pump();
                var revealedWidth = FirstLineWidth(box);
                Require(revealedWidth > initialWidth, $"editing {syntax} reveals syntax: {initialWidth:F2} -> {revealedWidth:F2}, caret {box.CaretOffset}");
                box.CaretOffset = source.Length;
                Pump();
                Near(initialWidth, FirstLineWidth(box), "leaving restores initial width");
                box.SetMarkdownRenderMode(MarkdownRenderModes.Basic);
                Pump();
                Require(FirstLineWidth(box) > initialWidth, "Basic shows source syntax");
                box.SetMarkdownRenderMode(MarkdownRenderModes.Full);
                Pump();
                Near(initialWidth, FirstLineWidth(box), "returning to Full restores width");
                Equal(source, box.Text, "rendering preserves source");
            }
        });

        Check("Link-owned escape follows the revealed link brush", () =>
        {
            const string source = "[b](https://example.com/a\\*b)\n\nplain";
            using var editor = new Editor(source);
            var escape = source.IndexOf('\\');
            editor.Box.CaretOffset = 1;
            Pump();
            Require(
                ForegroundAlphaAtOffset(editor.Box, escape) > 0,
                "destination backslash is visible when any part of the link is being edited");
        });

        Check("Find reveals hidden link source only while the match needs it", () =>
        {
            const string source = "[label](https://needle.example) tail";
            using var editor = new Editor(source);
            editor.Box.SetPreviewMode(true);
            Pump();
            var initialWidth = FirstLineWidth(editor.Box);
            editor.Presentation.SetTransientFindReveal(source.IndexOf("label", StringComparison.Ordinal), "label".Length);
            Pump();
            Near(initialWidth, FirstLineWidth(editor.Box), "visible link text does not expand hidden syntax");
            editor.Presentation.SetTransientFindReveal(source.IndexOf("needle", StringComparison.Ordinal), "needle".Length);
            Pump();
            Require(FirstLineWidth(editor.Box) > initialWidth, "hidden link destination expands for its find match");
            editor.Presentation.SetTransientFindReveal(null, 0);
            Pump();
            Near(initialWidth, FirstLineWidth(editor.Box), "clearing find reveal restores normal Full preview layout");
        });

        Check("Quote marker after a list marker hides and reveals with the quote", () =>
        {
            const string source = "- > item";
            using var editor = new Editor(source);
            var quote = source.IndexOf('>');
            editor.Box.SetPreviewMode(true);
            Pump();
            Equal((byte)0, ForegroundAlphaAtOffset(editor.Box, quote), "list-contained quote marker hides in preview");
            editor.Box.SetPreviewMode(false);
            editor.Box.CaretOffset = source.Length;
            Pump();
            Require(ForegroundAlphaAtOffset(editor.Box, quote) > 0, "list-contained quote marker reveals on its active line");
        });

        Check("Rebasing a mixed note leaves the previous collapse table intact", () =>
        {
            const string prefix = "> - [x] **task**\n> lazy\n\n";
            var source = prefix + string.Concat(Enumerable.Repeat("plain\n\n", 1300)) +
                "[link](https://example.org) and *tail*";
            var before = MarkdownSemanticSnapshot.Parse(source);
            var original = MarkdownCollapseTable.Build(before, source, MarkdownCaretReveal.None);
            var saved = original.Runs.ToArray();
            var changed = source.Insert(3000, "**new**");
            Require(MarkdownSemanticSnapshot.TryParseIncrementalLocal(source, before, changed,
                out var next, out var window), "mixed incremental parse");
            var rebased = original.Rebase(next, changed, window, MarkdownCaretReveal.None)!;
            WalkCaret(changed, next, rebased, changed.Length - 35, changed.Length);
            Require(saved.SequenceEqual(original.Runs), "new caret does not change old runs");
            WalkCaret(source, before, original, 0, prefix.Length);
        });
        Check("Link escapes have nonoverlapping collapse runs in both caret directions", () =>
        {
            foreach (var syntax in new[] {
                "[b](https://example.com/a\\*b)",
                "[b](https://example.com \"a\\*b\")",
                "[a\\*b](https://example.com)",
                "[b](https://example.com/a\\*b\n \"title\")",
                "[b][a\\*b]\n\n[a\\*b]: https://example.com",
                "<https://example.com/a\\*b>"
            })
            {
                var source = syntax + "\n\nplain";
                var snapshot = MarkdownSemanticSnapshot.Parse(source);
                var table = MarkdownCollapseTable.Build(snapshot, source, MarkdownCaretReveal.None);
                WalkCaret(source, snapshot, table, 0, source.Length);
            }
        });

        Check("Link label escapes retain their independent collapse cell", () =>
        {
            const string source = "[a\\*b](https://example.com)";
            var snapshot = MarkdownSemanticSnapshot.Parse(source);
            var escape = source.IndexOf('\\');
            var runs = MarkdownSemanticCollapseLayout.ComputeCollapsedRuns(snapshot, source, MarkdownCaretReveal.None);
            Require(runs.Any(run => run.Start == escape && run.End == escape + 1), "label escape remains collapsed");
            runs = MarkdownSemanticCollapseLayout.ComputeCollapsedRuns(snapshot, source, new MarkdownCaretReveal(escape + 1, 0));
            Require(!runs.Any(run => run.Start == escape), "editing label escape reveals its backslash");
        });

        Check("Local rebase keeps link escape ownership after edits", () =>
        {
            var prefix = string.Concat(Enumerable.Repeat("ordinary paragraph\n\n", 100));
            const string syntax = "[b](https://example.com/a\\*b)";
            var source = prefix + syntax + "\n\n" + prefix;
            var snapshot = MarkdownSemanticSnapshot.Parse(source);
            var table = MarkdownCollapseTable.Build(snapshot, source, MarkdownCaretReveal.None);
            var changed = source.Insert(prefix.Length + syntax.IndexOf("/a", StringComparison.Ordinal) + 2, "x");
            Require(MarkdownSemanticSnapshot.TryParseIncrementalLocal(source, snapshot, changed, out var next, out var window), "local parse succeeds");
            table = table.Rebase(next, changed, window, MarkdownCaretReveal.None);
            Require(table != null, "local rebase succeeds");
            WalkCaret(changed, next, table!, prefix.Length - 1, prefix.Length + syntax.Length + 3);
        });

        Console.WriteLine($"Markdown editing checks: {failures} failure(s).");
        return failures == 0 ? 0 : 1;

        void Check(string name, Action test)
        {
            try { test(); Console.WriteLine($"PASS {name}"); }
            catch (Exception ex) { failures++; Console.WriteLine($"FAIL {name}: {ex.Message}"); }
        }
    }

    private static void WalkCaret(string source, MarkdownSemanticSnapshot snapshot, MarkdownCollapseTable table, int start, int end)
    {
        AssertRuns(MarkdownCaretReveal.None);
        for (var offset = start; offset <= end; offset++) MoveTo(offset);
        for (var offset = end; offset >= start; offset--) MoveTo(offset);
        table.SyncTo(MarkdownCaretReveal.None);
        AssertRuns(MarkdownCaretReveal.None);

        void MoveTo(int offset)
        {
            var caret = new MarkdownCaretReveal(offset, MarkdownSemanticCollapseLayout.FindLine(snapshot.LineStarts, offset));
            table.SyncTo(caret);
            AssertRuns(caret);
        }

        void AssertRuns(MarkdownCaretReveal caret)
        {
            var expected = MarkdownSemanticCollapseLayout.ComputeCollapsedRuns(snapshot, source, caret);
            Require(expected.SequenceEqual(table.Runs), $"incremental runs match full calculation at {caret.CaretOffset}");
            for (var index = 1; index < expected.Count; index++)
                Require(expected[index - 1].End <= expected[index].Start, $"collapse cells do not overlap at {caret.CaretOffset}");
        }
    }

    private static void CheckFullEditRedraw(bool undo)
    {
        var prefix = undo ? "0123456789" + new string('a', 540) + "\n\n**foo**\n\n" : "X**foo\nbar**\n\n";
        var source = prefix + string.Concat(Enumerable.Repeat("plain paragraph\n\n", 700));
        using var editor = new Editor(source);
        var box = editor.Box;
        var view = box.TextArea.TextView;
        var window = new Window { Content = box, Width = 800, Height = 600, ShowActivated = false, ShowInTaskbar = false };
        double Width()
        {
            Pump();
            window.UpdateLayout();
            view.EnsureVisualLines();
            var line = view.VisualLines.Single(v => v.FirstDocumentLine.LineNumber == (undo ? 3 : 2));
            return line.TextLines.Sum(t => t.WidthIncludingTrailingWhitespace);
        }

        try
        {
            window.Show();
            box.CaretOffset = 0;
            var before = Width();
            if (undo)
            {
                box.Document.Remove(0, 10);
                box.CaretOffset = box.Document.GetLineByNumber(3).Offset + 2;
                before = Width();
                Require(box.Undo(), "undo deletion");
            }
            else
            {
                box.Document.Remove(0, 1);
            }

            var actual = Width();
            view.Redraw(DispatcherPriority.Render);
            var expected = Width();
            Require(Math.Abs(before - expected) > 0.01, "the unedited row must change");
            Near(expected, actual, "unedited row matches a fresh layout");
            Equal(undo ? source : source[1..], box.Text, "layout preserves source");
        }
        finally { window.Close(); }
    }

    private static void CheckRenderModes()
    {
        var box = new MarkdownTextBox { Text = "- item" };
        box.SetMarkdownRenderMode(MarkdownRenderModes.Off);
        var view = box.TextArea.TextView;
        (int, int, int) Components() =>
            (view.LineTransformers.Count, view.BackgroundRenderers.Count, view.ElementGenerators.Count);
        var plain = Components();
        using var doc = new MarkdownSemanticDocument(box.Document, trackChanges: false);
        var changes = 0;
        doc.SnapshotChanged += _ => changes++;
        box.SetSemanticDocument(doc);
        using var presentation = new MarkdownSemanticPresentation(box, doc);
        Equal(plain, Components(), "Off has no additional visual components");
        box.CaretOffset = box.Document.TextLength;
        Require(box.TryHandleSemanticEnter(), "list Enter in Off");
        Equal("- item" + Environment.NewLine + "- ", box.Text, "Off keeps list continuation");
        box.Undo();
        Equal("- item", box.Text, "Off list undo");
        box.Document.Insert(0, "# ");
        Equal(0, changes, "Off edits do not publish");
        box.Select(2, 3);
        var caret = box.CaretOffset;
        for (var i = 0; i < 4; i++)
        {
            box.SetMarkdownRenderMode(MarkdownRenderModes.Basic);
            Require(doc.TryGetCurrent(out var current) && current.GetLine(0).HeadingLevel == 1,
                "resume with current heading");
            var basic = Components();
            box.SetMarkdownRenderMode(MarkdownRenderModes.Full);
            Require(Components().Item3 > basic.Item3, "Full adds inline layout");
            box.SetMarkdownRenderMode(MarkdownRenderModes.Basic);
            Equal(basic, Components(), "Full generators released");
            box.SetMarkdownRenderMode(MarkdownRenderModes.Off);
            Equal(plain, Components(), "Off releases style and image generators");
        }
        Pump();
        Equal(caret, box.CaretOffset, "caret after switching");
        Equal("- i", box.SelectedText, "selection after switching");
        box.SetMarkdownRenderMode(MarkdownRenderModes.Full);
        box.Undo();
        Equal("- item", box.Text, "undo survives switching");
        Equal(1, changes, "single synchronous publication on resume");
        box.Redo();
        Equal("# - item", box.Text, "redo survives switching");
        Equal(2, changes, "single publication after redo");
    }

    private static void CheckNoteSelection()
    {
        const string source = "可选\r\n\r\n\r\n正文";
        using var editor = new Editor(source);
        var box = editor.Box;
        var view = box.TextArea.TextView;
        var window = new Window { Content = box, Width = 320, Height = 280, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            box.Select(1, source.Length - 1);
            Pump();
            window.UpdateLayout();
            Equal(source[1..], box.SelectedText, "selection includes each line break");
            Equal(4, view.VisualLines.Count, "both text lines and both blank lines are visible");
            var layer = view.Layers.OfType<NoteSelectionLayer>().Single();
            var fills = VisualTreeHelper.GetDrawing(layer)?.Children.OfType<GeometryDrawing>()
                .Where(d => d.Brush != null).Select(d => d.Geometry).ToArray() ?? [];
            foreach (var line in view.VisualLines)
            {
                var y = line.VisualTop - view.ScrollOffset.Y;
                if (line.FirstDocumentLine.Length != 0)
                {
                    var inside = new Point(line.TextLines[0].Width * 0.75, y + line.Height / 2);
                    Require(fills.Any(g => g.MayHaveCurves() && g.FillContains(inside)),
                        "text retains rounded selection");
                    continue;
                }
                foreach (var fraction in new[] { 0.1, 0.5, 0.9 })
                {
                    var row = y + line.Height * fraction;
                    Require(fills.Any(g => g.FillContains(new Point(0.5, row))) &&
                        !fills.Any(g => g.FillContains(new Point(3, row))), "blank line has a straight thin highlight");
                }
            }

            box.TextArea.ClearSelection();
            Pump();
            window.UpdateLayout();
            Require(VisualTreeHelper.GetDrawing(layer) is null or { Bounds.IsEmpty: true },
                "clearing the selection removes both the text and blank line highlights");
        }
        finally { window.Close(); }
    }

    private static void CheckNoteLineSpacing()
    {
        var source = string.Concat(Enumerable.Repeat("纸片中的中文与 English 会自动换行。", 10));
        using var editor = new Editor(source);
        var box = editor.Box;
        var window = new Window
        {
            Content = box, Width = 240, Height = 600,
            ShowActivated = false, ShowInTaskbar = false
        };
        try
        {
            window.Show();
            Pump();
            foreach (var preview in new[] { false, true })
            {
                box.SetPreviewMode(preview);
                var medium = Measure("medium");
                var small = Measure("small");
                var large = Measure("large");
                Require(small.height < medium.height && medium.height < large.height,
                    $"wrapped line heights (preview={preview}): {small.height}, {medium.height}, {large.height}");
                Equal(medium.characters, small.characters, "compact spacing preserves wrapping");
                Equal(medium.characters, large.characters, "large spacing preserves wrapping");
                Near(medium.height, Measure("medium").height, "return to original line metrics");
            }
            Equal(source, box.Text, "spacing preserves source");
            Require(!box.CanUndo, "spacing preserves undo history");
        }
        finally
        {
            window.Close();
            NoteTypography.Configure(VisualTextSizes.Medium, false);
        }

        (double height, int characters) Measure(string spacing)
        {
            NoteTypography.Configure(VisualTextSizes.Medium, false, spacing);
            box.RefreshTypography();
            Pump();
            window.UpdateLayout();
            var view = box.TextArea.TextView;
            view.EnsureVisualLines();
            var family = (FontFamily)view.GetValue(System.Windows.Controls.TextBlock.FontFamilyProperty);
            Require(family.Equals(box.FontFamily), "the loaded text view inherits the note font");
            var lines = view.GetOrConstructVisualLine(box.Document.GetLineByNumber(1)).TextLines;
            Require(lines.Count >= 3, "fixture must wrap onto multiple lines");
            Console.WriteLine($"  {spacing}: font metrics {family.LineSpacing:F3} em, visual line {lines[1].Height:F3} DIP");
            return (lines[1].Height, lines[1].Length);
        }
    }

    private static void CheckCustomFontSpacing()
    {
        var folder = Directory.CreateTempSubdirectory("PaperTodo fonts, #").FullName;
        var fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        var regular = Path.Combine(folder, "papertodo.ttf");
        var bold = Path.Combine(folder, "papertodo_bold.ttf");
        try
        {
            File.Copy(Path.Combine(fonts, "arial.ttf"), regular);
            File.Copy(Path.Combine(fonts, "timesbd.ttf"), bold);
            // Exercise the production file discovery without touching the user's program folder.
            const string baseKey = "APP_CONTEXT_BASE_DIRECTORY";
            var previousBase = AppContext.GetData(baseKey);
            try
            {
                AppContext.SetData(baseKey, folder + Path.DirectorySeparatorChar);
                AppTypography.Configure(null, customFontEnhancedBold: true);
            }
            finally { AppContext.SetData(baseKey, previousBase); }
            Require(AppTypography.HasCustomFont && AppTypography.HasCustomBoldFont, "both fixture faces loaded");

            using var editor = new Editor("PaperTodo");
            var box = editor.Box;
            var window = new Window { Content = box, Width = 240, Height = 180, ShowActivated = false, ShowInTaskbar = false };
            try
            {
                window.Show();
                foreach (var isBold in new[] { false, true })
                foreach (var spacing in new[] { "medium", "small", "large" })
                {
                    NoteTypography.Configure(VisualTextSizes.Medium, isBold, spacing);
                    box.RefreshTypography();
                    Pump();
                    window.UpdateLayout();
                    var view = box.TextArea.TextView;
                    view.EnsureVisualLines();
                    var line = view.GetOrConstructVisualLine(box.Document.GetLineByNumber(1)).TextLines[0];
                    var paths = line.GetIndexedGlyphRuns().Select(run => run.GlyphRun.GlyphTypeface.FontUri.LocalPath).ToArray();
                    var expected = isBold ? bold : regular;
                    Require(paths.Length > 0 && paths.All(path => string.Equals(path, expected, StringComparison.OrdinalIgnoreCase)),
                        $"{spacing}: expected glyphs from {expected}, got {string.Join(", ", paths)}");
                }
            }
            finally { window.Close(); }
        }
        finally
        {
            AppTypography.Configure(null);
            NoteTypography.Configure(VisualTextSizes.Medium, false);
            Directory.Delete(folder, recursive: true);
        }
    }

    private static Point TaskCheckBoxCenter(MarkdownTextBox box)
    {
        box.ApplyTemplate();
        box.Measure(new Size(800, 600));
        box.Arrange(new Rect(0, 0, 800, 600));
        box.UpdateLayout();
        var view = box.TextArea.TextView;
        view.Measure(new Size(800, 600));
        view.Arrange(new Rect(0, 0, 800, 600));
        view.EnsureVisualLines();

        var snapshot = MarkdownSemanticSnapshot.Parse(box.Text);
        var tasks = snapshot.Spans
            .Where(span => span.Kind == MarkdownSemanticSpanKind.TaskListMarker)
            .ToArray();
        Equal(1, tasks.Length, "task checkbox test fixture marker count");
        var task = tasks[0];
        var line = box.Document.GetLineByOffset(task.Start);
        Require(
            MarkdownTaskCheckBoxGeometry.TryGetRect(view, line, task, out var rect),
            "task checkbox geometry resolves");
        return new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
    }

    private static byte ForegroundAlphaAtOffset(MarkdownTextBox box, int offset)
    {
        box.ApplyTemplate();
        box.Measure(new Size(800, 600));
        box.Arrange(new Rect(0, 0, 800, 600));
        box.UpdateLayout();
        var view = box.TextArea.TextView;
        view.Measure(new Size(800, 600));
        view.Arrange(new Rect(0, 0, 800, 600));
        view.EnsureVisualLines();
        var documentLine = box.Document.GetLineByOffset(offset);
        var visual = view.GetOrConstructVisualLine(documentLine);
        var relative = offset - visual.FirstDocumentLine.Offset;
        foreach (var element in visual.Elements)
        {
            if (element.RelativeTextOffset <= relative &&
                relative < element.RelativeTextOffset + element.DocumentLength)
            {
                return element.TextRunProperties.ForegroundBrush is SolidColorBrush solid
                    ? solid.Color.A
                    : byte.MaxValue;
            }
        }

        throw new InvalidOperationException($"no visual element owns source offset {offset}");
    }

    private static double FirstLineWidth(MarkdownTextBox box)
    {
        box.ApplyTemplate();
        box.Measure(new Size(800, 600));
        box.Arrange(new Rect(0, 0, 800, 600));
        box.UpdateLayout();
        var view = box.TextArea.TextView;
        view.Measure(new Size(800, 600));
        view.Arrange(new Rect(0, 0, 800, 600));
        view.EnsureVisualLines();
        var line = view.GetOrConstructVisualLine(box.Document.GetLineByNumber(1));
        return line.TextLines.Sum(text => text.WidthIncludingTrailingWhitespace);
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Equal<T>(T expected, T actual, string message) =>
        Require(EqualityComparer<T>.Default.Equals(expected, actual), $"{message}: expected {expected}, actual {actual}");

    private static void Near(double expected, double actual, string message) =>
        Require(Math.Abs(expected - actual) < 0.01, $"{message}: expected {expected:F2}, actual {actual:F2}");

    private sealed class Editor : IDisposable
    {
        public MarkdownTextBox Box { get; }
        private readonly MarkdownSemanticDocument _document;
        private readonly MarkdownSemanticPresentation _presentation;
        public MarkdownSemanticPresentation Presentation => _presentation;
        public bool HasSnapshot => _document.HasCurrentSnapshot;

        public Editor(string source, bool fullBeforeSemantics = false)
        {
            Box = new MarkdownTextBox { Text = source };
            Box.Document.UndoStack.ClearAll();
            Box.SetMarkdownEditAnimationEnabled(false);
            if (fullBeforeSemantics) Box.SetMarkdownRenderMode(MarkdownRenderModes.Full);
            _document = new MarkdownSemanticDocument(Box.Document);
            Box.SetSemanticDocument(_document);
            _presentation = new MarkdownSemanticPresentation(Box, _document);
            if (!fullBeforeSemantics) Box.SetMarkdownRenderMode(MarkdownRenderModes.Full);
        }

        public void Dispose()
        {
            _presentation.Dispose();
            Box.SetSemanticDocument(null);
            _document.Dispose();
        }
    }
}

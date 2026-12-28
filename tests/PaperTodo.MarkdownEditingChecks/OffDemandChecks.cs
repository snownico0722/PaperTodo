using System.Windows;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using PaperTodo;

internal static partial class Program
{
    private static void CheckOffListTail()
    {
        static (string Text, int Caret) Enter(string source, bool prime)
        {
            var box = new MarkdownTextBox { Text = source };
            box.SetMarkdownRenderMode(MarkdownRenderModes.Off);
            using var semantics = new MarkdownSemanticDocument(box.Document, trackChanges: false);
            box.SetSemanticDocument(semantics);
            box.CaretOffset = source.Length;
            if (prime) Require(semantics.TryGetCurrent(out _), "full semantic oracle");
            Require(box.TryHandleSemanticEnter(), "list Enter");
            var result = (box.Text, box.CaretOffset);
            Require(box.Undo() && box.Text == source, "list undo");
            box.SetSemanticDocument(null);
            return result;
        }

        var allItems = string.Concat(Enumerable.Repeat("- item\r\n", 1100)) + "- last";
        Equal(Enter(allItems, true), Enter(allItems, false), "flat list up to document start");

        var lead = string.Concat(Enumerable.Repeat("plain **text**\n\n", 550));
        foreach (var tail in new[]
        {
            "- first\n- 第二项", "- x\r\n- y", "- a\r- b", "- x\n- y z",
            "- outer\n  - inner", "    - code", "> - quote", "- ", "- [ ] task",
            "- item\n\n    - nested", "~~~\n\n- inside", "<pre>\n\n- raw", "1. ordered",
            "- " + new string('a', 513), "- a\n  wrapped\n- item",
            "- a\r\n- 第二项\n- third", "```\n\n- first\n- second", "- x\n\t- y\n- last"
        })
        {
            var source = lead + tail;
            Equal(Enter(source, true), Enter(source, false), "same as full parse: " + tail);
        }
    }

    private static void CheckOffLinkDemand()
    {
        const string url = "hTtPs://example.com/test";
        var body = string.Concat(Enumerable.Repeat("paragraph\n\n", 900));
        using var editor = new Editor(url + "\n\n" + body);
        var box = editor.Box;
        box.SetMarkdownRenderMode(MarkdownRenderModes.Off);

        var window = new Window
        {
            Content = box, Width = 800, Height = 600, ShowActivated = false, ShowInTaskbar = false
        };

        string Hit(int offset)
        {
            Pump();
            window.UpdateLayout();
            var view = box.TextArea.TextView;
            view.EnsureVisualLines();
            var segment = new TextSegment { StartOffset = offset, Length = 2 };
            var rect = BackgroundGeometryBuilder.GetRectsForSegment(view, segment, true).First();
            var p = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
            Require(box.TryGetCharacterIndexFromPoint(view.TranslatePoint(p, box), out var index) &&
                index >= offset && index <= offset + 2, $"target {offset} mapped to {index}");
            var hover = box.TryGetOpenableLinkFromTextViewPointFast(p, out var fromHover);
            var click = box.TryGetOpenableLinkFromTextViewPoint(p, out var fromClick);
            Require(hover == click && fromHover == fromClick, "hover and click agree");
            return hover ? fromHover : "";
        }

        try
        {
            window.Show();
            Require(Hit(10).EndsWith("/test") && !editor.HasSnapshot, "isolated first URL");
            box.Document.Replace(url.Length - 1, 1, "x");
            Require(Hit(10).EndsWith("/tesx"), "no previous URL after editing");
            box.SetMarkdownRenderMode(MarkdownRenderModes.Basic);
            box.SetMarkdownRenderMode(MarkdownRenderModes.Off);
            Require(Hit(10).EndsWith("/tesx"), "mode switch");
            box.Text = "ordinary word " + url + "\n\n" + body;
            Require(Hit(3) == "" && !editor.HasSnapshot, "another word is not a URL");
            var sameLine = Hit(24);
            Require(sameLine.EndsWith("/test"), $"actual link on the same line: {sameLine}, full={editor.HasSnapshot}");

            // Repeated misses on a wrapped line with a distant scheme must not mask
            // edits to that same DocumentLine (including undo/redo).
            box.Text = "ordinary word " + new string('h', 4500) + " " + url + "\n\n" + body;
            for (var i = 0; i < 3; i++)
                Require(Hit(3) == "" && !editor.HasSnapshot, "long row, another word");
            box.Document.Remove(box.Document.GetLineByNumber(1).EndOffset - url.Length, url.Length);
            Require(Hit(3) == "" && !editor.HasSnapshot, "last scheme removed");
            box.Document.Insert(0, url + " ");
            Require(Hit(10).EndsWith("/test"), "scheme inserted on cached row");
            Require(box.Undo() && Hit(3) == "", "undo invalidates positive hint");
            Require(box.Redo() && Hit(10).EndsWith("/test"), "redo invalidates negative hint");

            var prefix = "`link " + url + "\n" + string.Concat(Enumerable.Repeat("same paragraph\n", 400));
            box.Text = prefix + "x\n\n" + body;
            Require(Hit(15).EndsWith("/test"), "unpaired backtick");
            box.Document.Replace(prefix.Length, 1, "`");
            Equal("", Hit(15), "a remote closing backtick hides the link");
            Require(box.Undo(), "undo remote change");
            box.CaretOffset = 0;
            box.ScrollToLine(1);
            Require(Hit(15).EndsWith("/test"), "link restored after undo");
        }
        finally { window.Close(); }
    }
}

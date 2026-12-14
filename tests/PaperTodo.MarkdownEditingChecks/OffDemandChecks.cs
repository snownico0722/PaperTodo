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

        var lead = string.Concat(Enumerable.Repeat("plain **text**\n\n", 550));
        foreach (var tail in new[]
        {
            "- first\n- 第二项", "- x\r\n- y", "- a\r- b", "- x\n- y z",
            "- outer\n  - inner", "    - code", "> - quote", "- ", "- [ ] task",
            "- item\n\n    - nested", "~~~\n\n- inside", "<pre>\n\n- raw", "1. ordered",
            "- " + new string('a', 513), "- a\n  wrapped\n- item"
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

        string Hit(int offset)
        {
            Pump();
            FirstLineWidth(box);
            var view = box.TextArea.TextView;
            var segment = new TextSegment { StartOffset = offset, Length = 2 };
            var rect = BackgroundGeometryBuilder.GetRectsForSegment(view, segment, true).First();
            var p = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
            var hover = box.TryGetOpenableLinkFromTextViewPointFast(p, out var fromHover);
            var click = box.TryGetOpenableLinkFromTextViewPoint(p, out var fromClick);
            Require(hover == click && fromHover == fromClick, "hover and click agree");
            return hover ? fromHover : "";
        }

        Require(Hit(10).EndsWith("/test") && !editor.HasSnapshot, "isolated first URL");
        box.Document.Replace(url.Length - 1, 1, "x");
        Require(Hit(10).EndsWith("/tesx"), "no previous URL after editing");
        box.SetMarkdownRenderMode(MarkdownRenderModes.Basic);
        box.SetMarkdownRenderMode(MarkdownRenderModes.Off);
        Require(Hit(10).EndsWith("/tesx"), "mode switch");
        box.Text = "ordinary word " + url + "\n\n" + body;
        Require(Hit(3) == "" && !editor.HasSnapshot, "another word is not a URL");
        Require(Hit(24).EndsWith("/test"), "actual link on the same line");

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
}

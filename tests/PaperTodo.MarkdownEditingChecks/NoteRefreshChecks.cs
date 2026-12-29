using System.Windows;
using System.Windows.Threading;
using PaperTodo;

internal static partial class Program
{
    private static void CheckPlainTyping()
    {
        var source = "ordinary text\n\n**bold**\n\n" + string.Concat(Enumerable.Repeat("paragraph\n\n", 900));
        WithVisibleNote(source, MarkdownRenderModes.Full, (box, verify) =>
        {
            box.CaretOffset = 5;
            Pump();
            box.TextArea.PerformTextInput("测");
            Equal(source.Insert(5, "测"), box.Text, "plain insertion");
            verify("insert");
            Require(box.TryHandleSemanticBackspace(), "Backspace");
            Equal(source, box.Text, "Backspace round trip");
            verify("Backspace");

            // PositionChanged may arrive after TextChanged. The remote strong span
            // must reflect the final caret even when the edit looked purely local.
            box.TextArea.PerformTextInput("a");
            box.CaretOffset = box.Document.GetLineByNumber(3).Offset + 3;
            verify("caret moved before redraw");
            box.CaretOffset = 5;
            Pump();
            box.TextArea.PerformTextInput("a");
            box.TextArea.PerformTextInput("b");
            verify("two edits in one frame");
            box.TextArea.PerformTextInput("文字");
            verify("multiple characters");
        });
    }

    private static void CheckFullInlineTyping()
    {
        const string prefix = "ordinary text\n\nsee **bold** with [link](https://example.com)\n\n“你好”\n\n";
        var source = prefix + string.Concat(Enumerable.Repeat("paragraph\n\n", 900));
        WithVisibleNote(source, MarkdownRenderModes.Full, (box, verify) =>
        {
            void Insert(int position, string value)
            {
                box.CaretOffset = position;
                Pump();
                box.TextArea.PerformTextInput(value);
                Equal(source.Insert(position, value), box.Text, "single-line text");
                Equal(position + value.Length, box.CaretOffset, "single-line caret");
                verify("input " + value);
                Require(box.Undo(), "undo input");
                Equal(source, box.Text, "input undo");
                verify("undo " + value);
            }

            Insert(5, "中文输入");
            Insert(5, "，");
            Insert(5, " ");
            Insert(5, "**new**");
            Insert(prefix.IndexOf("bold", StringComparison.Ordinal) + 2, "词");
            Insert(prefix.IndexOf("link", StringComparison.Ordinal) + 2, "词");
            Insert(prefix.IndexOf(" with", StringComparison.Ordinal), "，");
            Insert(prefix.IndexOf(')') + 1, " ");
            Insert(prefix.IndexOf('“') + 2, "们");
            box.Select(2, 4);
            box.TextArea.PerformTextInput("替换");
            Equal(source.Remove(2, 4).Insert(2, "替换"), box.Text, "replace selection");
            verify("replace selection");
        });

        const string opening = "see *italic";
        var animated = opening + "\n\n" + source;
        WithVisibleNote(animated, MarkdownRenderModes.Full, (box, verify) =>
        {
            box.SetMarkdownEditAnimationEnabled(true);
            box.CaretOffset = opening.Length;
            Pump();
            box.TextArea.PerformTextInput("*");
            Pump();
            // The fade changes color, not geometry. Test the boundary without waiting for a frame.
            double Width() => box.TextArea.TextView.GetOrConstructVisualLine(box.Document.GetLineByNumber(1))
                .TextLines.Sum(t => t.WidthIncludingTrailingWhitespace);
            var revealed = Width();
            box.TextArea.PerformTextInput(" ");
            Pump();
            Require(Width() < revealed, "leaving emphasis collapses the markers");
            Require(box.TryHandleSemanticBackspace(), "Backspace into emphasis");
            Pump();
            Near(revealed, Width(), "Backspace reveals both markers again");
            Equal(animated.Insert(opening.Length, "*"), box.Text, "animated round trip");
            box.CaretOffset = 0;
            verify("leave animated emphasis");
        });

        var crossing = "opening **bold\nends** tail\n\n" + source;
        WithVisibleNote(crossing, MarkdownRenderModes.Full, (box, verify) =>
        {
            box.CaretOffset = crossing.IndexOf(" tail", StringComparison.Ordinal);
            Pump();
            box.TextArea.PerformTextInput("，");
            verify("leaving a multiline span with an unchanged opening delimiter");
            Require(box.TryHandleSemanticBackspace(), "multiline boundary Backspace");
            Equal(crossing, box.Text, "multiline boundary round trip");
            verify("returning to a multiline span");
        });
    }

    private static void CheckRepeatedFences()
    {
        // Deleting a repeated prefix can move the canonical diff to EOF. Element styles
        // on the reused visible rows still have to change from code to bold, and back.
        const string block = "~~~\n**a**\n\n";
        var source = string.Concat(Enumerable.Repeat(block, 1000));
        foreach (var mode in new[] { MarkdownRenderModes.Basic, MarkdownRenderModes.Full })
        {
            WithVisibleNote(source, mode, (box, verify) =>
            {
                box.Document.Remove(0, block.Length);
                verify("delete repeated fence");
                Require(box.Undo(), "undo repeated fence deletion");
                Equal(source, box.Text, "undo restores all repeated blocks");
                verify("undo repeated fence");
            });
        }
    }

    private static void WithVisibleNote(
        string source, string mode, Action<MarkdownTextBox, Action<string>> exercise)
    {
        using var editor = new Editor(source);
        var box = editor.Box;
        box.SetMarkdownRenderMode(mode);
        var view = box.TextArea.TextView;
        var window = new Window
        {
            Content = box, Width = 800, Height = 600, ShowActivated = false, ShowInTaskbar = false
        };

        string[] State()
        {
            Pump();
            window.UpdateLayout();
            view.EnsureVisualLines();
            Require(view.VisualLines.Count >= 3, "layout needs multiple visible lines");
            return view.VisualLines.Select(line =>
            {
                var widths = line.TextLines.Select(t => t.WidthIncludingTrailingWhitespace.ToString("F3"));
                var elements = line.Elements.Select(element =>
                {
                    var props = element.TextRunProperties;
                    var face = props.Typeface;
                    return $"{element.GetType().Name}:{element.RelativeTextOffset}/{element.DocumentLength}/" +
                        $"{element.VisualLength}/{face?.FontFamily.Source}/{face?.Weight}/{face?.Style}/" +
                        $"{props.FontRenderingEmSize:F3}/{props.ForegroundBrush}";
                });
                return $"{line.FirstDocumentLine.Offset}:{string.Join(",", widths)}:{string.Join(";", elements)}";
            }).ToArray();
        }

        void Verify(string step)
        {
            var observed = State();
            view.Redraw(DispatcherPriority.Render);
            var first = State();
            view.Redraw(DispatcherPriority.Render);
            var second = State();
            Require(first.SequenceEqual(second), $"{mode} unstable reference layout at {step}");
            Require(observed.SequenceEqual(first), $"{mode} stale layout at {step}");
        }

        try
        {
            window.Show();
            box.CaretOffset = 0;
            State();
            exercise(box, Verify);
        }
        finally { window.Close(); }
    }
}

using System.Windows;
using System.Windows.Threading;
using PaperTodo;

internal static partial class Program
{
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

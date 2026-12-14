using System.Diagnostics;
using System.Windows;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using PaperTodo;

internal static partial class Program
{
    // Opt-in only. Measure the real editor through WPF layout, not desktop presentation.
    private static void RunMarkdownBenchmark()
    {
        const string paragraph = "这是一段用于长文编辑的正文，每一轮都在相同位置插入和删除同一个字。\n\n" +
            "## Heading\n\n有 **粗体**、*斜体*、[链接](https://example.org) 和 `code`。\n\n";
        var window = new Window { Width = 800, Height = 600, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            foreach (var mode in new[] { MarkdownRenderModes.Off, MarkdownRenderModes.Basic, MarkdownRenderModes.Full })
            {
                Run(mode, 8000, 12, report: false); // warm up
                foreach (var size in new[] { 1000, 8000, 50000, 100000, 300000, 1000000 })
                    Run(mode, size, 100, report: true);
            }
        }
        finally { window.Close(); }

        void Run(string mode, int size, int samples, bool report)
        {
            Require(samples > 0 && samples % 2 == 0, "benchmark needs insertion/deletion pairs");
            var text = string.Concat(Enumerable.Repeat(paragraph, size / paragraph.Length + 1))[..size];
            var start = Stopwatch.GetTimestamp();
            var box = new MarkdownTextBox { Text = text, WordWrap = true };
            box.SetMarkdownEditAnimationEnabled(false);
            box.SetMarkdownRenderMode(mode);
            using var semantics = new MarkdownSemanticDocument(box.Document, mode != MarkdownRenderModes.Off);
            box.SetSemanticDocument(semantics);
            using var presentation = new MarkdownSemanticPresentation(box, semantics);
            var view = box.TextArea.TextView;
            var counter = new LineCounter();
            view.LineTransformers.Add(counter);
            void Layout()
            {
                Pump();
                window.UpdateLayout();
                view.EnsureVisualLines();
            }
            window.Content = box;
            Layout();
            var open = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var visible = view.VisualLines.Count;
            Require(visible >= 5, "benchmark needs a populated viewport");
            var publications = 0;
            semantics.SnapshotChanged += _ => publications++;
            var times = new double[samples];
            long bytes = 0;
            const int position = 7;
            box.CaretOffset = position;
            Layout();
            counter.Lines = 0;
            for (var i = 0; i < samples; i++)
            {
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                start = Stopwatch.GetTimestamp();
                if (i % 2 == 0) box.TextArea.PerformTextInput("测");
                else box.Document.Remove(position, 1);
                Layout();
                times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                bytes += GC.GetAllocatedBytesForCurrentThread() - allocated;
            }
            Equal(text, box.Text, "edit round trip");
            var lines = counter.Lines;
            var edits = publications;
            start = Stopwatch.GetTimestamp();
            for (var i = 0; i < 20; i++)
            {
                box.CaretOffset = position + i % 2;
                Layout();
            }
            var caret = Stopwatch.GetElapsedTime(start).TotalMilliseconds / 20;
            start = Stopwatch.GetTimestamp();
            box.SetMarkdownRenderMode(mode == MarkdownRenderModes.Full ? MarkdownRenderModes.Off : MarkdownRenderModes.Full);
            Layout();
            box.SetMarkdownRenderMode(mode);
            Layout();
            var toggle = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Array.Sort(times);
            double Quantile(double p) => times[(int)Math.Ceiling(samples * p) - 1];
            if (report)
                Console.WriteLine(FormattableString.Invariant(
                    $"MDPERF {mode} {size} open={open:F3} p50={Quantile(0.50):F3} p95={Quantile(0.95):F3} p99={Quantile(0.99):F3} bytes={bytes / samples} publications={edits} visible={visible} lines={lines} caret={caret:F3} toggle={toggle:F3}"));
            view.LineTransformers.Remove(counter);
            window.Content = null;
            box.SetSemanticDocument(null);
        }
    }

    private sealed class LineCounter : DocumentColorizingTransformer
    {
        public int Lines;
        protected override void ColorizeLine(DocumentLine line) => Lines++;
    }
}

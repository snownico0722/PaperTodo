using System.Diagnostics;
using System.Windows;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;
using PaperTodo;

internal static partial class Program
{
    // First interaction after an edit. Re-layout and cache invalidation are outside the timer.
    private static void RunOffDemandBenchmark()
    {
        const string url = "https://example.org/notes";
        const string paragraph = "长笔记里的 **强调** 和 [链接](https://example.org) 内容。\n\n";
        var window = new Window { Width = 800, Height = 600, ShowActivated = false, ShowInTaskbar = false };
        window.Show();
        try
        {
            foreach (var size in new[] { 10000, 100000 })
            {
                var body = string.Concat(Enumerable.Repeat(paragraph, size / paragraph.Length));
                Run("url", url + "\n\n" + body, 10);
                Run("list", body + "- first\n- 第二项", -1);
            }
            Run("hover", "ordinary word " + new string('h', 4500) + " " + url, 3);
        }
        finally { window.Close(); }

        void Run(string name, string source, int offset)
        {
            var box = new MarkdownTextBox { Text = source, WordWrap = true };
            box.SetMarkdownRenderMode(MarkdownRenderModes.Off);
            using var semantics = new MarkdownSemanticDocument(box.Document, false);
            box.SetSemanticDocument(semantics);
            using var presentation = new MarkdownSemanticPresentation(box, semantics);
            window.Content = box;
            var view = box.TextArea.TextView;
            var times = new double[name == "hover" ? 500 : 50];
            long bytes = 0;
            Point point = default;
            for (int i = -5; i < times.Length; i++)
            {
                if (name == "list") box.CaretOffset = box.Document.TextLength;
                if (name == "url")
                    box.Document.Replace(source.Length - 3, 1, (i & 1) == 0 ? "甲" : "乙");
                if (name != "hover" || i == -5)
                {
                    Pump();
                    window.UpdateLayout();
                    view.EnsureVisualLines();
                    if (offset >= 0)
                    {
                        var segment = new TextSegment { StartOffset = offset, Length = 2 };
                        var rect = BackgroundGeometryBuilder.GetRectsForSegment(view, segment, true).First();
                        point = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
                    }
                }

                var allocated = GC.GetAllocatedBytesForCurrentThread();
                var start = Stopwatch.GetTimestamp();
                var ok = name == "list" ? box.TryHandleSemanticEnter() :
                    box.TryGetOpenableLinkFromTextViewPointFast(point, out _) == (name == "url");
                var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (i >= 0)
                {
                    times[i] = ms;
                    bytes += GC.GetAllocatedBytesForCurrentThread() - allocated;
                }
                Require(ok, name + " demand");
                if (name == "list")
                {
                    // Reading Text after Undo would prime the next sample's full-document cache.
                    Require(box.Document.GetText(source.Length, box.Document.TextLength - source.Length) ==
                        Environment.NewLine + "- ", "list marker");
                    Require(box.Undo() && box.Document.TextLength == source.Length, "list restore");
                }
            }
            if (name == "list") Equal(source, box.Text, "list round trip");
            Array.Sort(times);
            Console.WriteLine(FormattableString.Invariant(
                $"MDDEMAND {name} {source.Length} n={times.Length} p50={times[times.Length/2-1]:F5} p95={times[(int)Math.Ceiling(times.Length*0.95)-1]:F5} bytes={bytes/times.Length}"));
            window.Content = null;
            box.SetSemanticDocument(null);
        }
    }
}

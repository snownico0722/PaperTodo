using System.Runtime.CompilerServices;
using System.Text;
using ICSharpCode.AvalonEdit.Document;

namespace PaperTodo;

internal static class SynchronousDocumentChecks
{
    [ModuleInitializer]
    internal static void Run()
    {
        CheckPublicationIsSynchronous();
        CheckBatchedChangePublishesFinalSemantics();
        CheckSynchronousFullFallback();
        CheckChangeRanges();
        CheckSingleLineRedraw();
    }

    private static void CheckPublicationIsSynchronous()
    {
        var document = new TextDocument("title\nplain");
        using var semantics = new MarkdownSemanticDocument(document);
        var publications = 0;
        semantics.SnapshotChanged += _ => publications++;

        document.Insert(0, "# ");

        if (publications != 1 ||
            !semantics.TryGetCurrent(out var snapshot) ||
            snapshot.GetLine(0).HeadingLevel != 1)
        {
            throw new InvalidOperationException(
                "FAIL synchronous semantic publication was not current when TextDocument.Insert returned.");
        }

        Console.WriteLine("PASS synchronous semantic publication before document mutation returns");
    }

    private static void CheckBatchedChangePublishesFinalSemantics()
    {
        var document = new TextDocument("item");
        using var semantics = new MarkdownSemanticDocument(document);
        var publications = 0;
        semantics.SnapshotChanged += _ => publications++;

        document.BeginUpdate();
        try
        {
            document.Insert(0, "- ");
            document.Insert(document.TextLength, " **bold**");
        }
        finally
        {
            document.EndUpdate();
        }

        if (publications != 1 || !semantics.TryGetCurrent(out var snapshot))
        {
            throw new InvalidOperationException(
                $"FAIL batched synchronous semantic publication count={publications}.");
        }

        MarkdownEditBehavior.AssertEquivalent(
            MarkdownSemanticSnapshot.Parse(document.Text),
            snapshot,
            "batched synchronous semantics");
        Console.WriteLine("PASS batched synchronous semantic publication matches final source");
    }

    private static void CheckSynchronousFullFallback()
    {
        var source =
            "[shared]: https://example.com/a\n\n" +
            BuildOrdinary98k() +
            "\n[far link][shared]\n";
        var editAt = source.IndexOf("example.com/a", StringComparison.Ordinal) +
            "example.com/".Length;
        if (editAt < "example.com/".Length)
        {
            throw new InvalidOperationException("FAIL synchronous full-fallback fixture probe missing.");
        }

        var document = new TextDocument(source);
        using var semantics = new MarkdownSemanticDocument(document);
        var publications = 0;
        semantics.SnapshotChanged += _ => publications++;

        document.Insert(editAt, "z");

        if (publications != 1 || !semantics.TryGetCurrent(out var snapshot))
        {
            throw new InvalidOperationException(
                $"FAIL synchronous full-fallback publication count={publications}.");
        }

        MarkdownEditBehavior.AssertEquivalent(
            MarkdownSemanticSnapshot.Parse(document.Text),
            snapshot,
            "synchronous full fallback");
        Console.WriteLine("PASS synchronous full fallback publishes exact semantics before return");
    }

    private static void CheckSingleLineRedraw()
    {
        var document = new TextDocument("Heading\n===\n\n**body**\n\n" + BuildOrdinary98k());
        using var semantics = new MarkdownSemanticDocument(document);
        MarkdownSourceChange? latest = null;
        semantics.SnapshotChanged += change => latest = change;
        bool OtherLinesUnchanged()
        {
            if (latest is not { SingleLineOffset: int offset } change)
                throw new InvalidOperationException("Expected a single-line incremental edit");
            var line = document.GetLineByOffset(offset);
            return change.NewSnapshot.OtherLinesUnchanged(change.OldSnapshot, change.Window, line.LineNumber - 1);
        }

        document.Insert(document.GetLineByNumber(4).Offset + 3, "x");
        if (!OtherLinesUnchanged())
            throw new InvalidOperationException("Inline edit should keep the following lines");
        document.Insert(document.GetLineByNumber(2).Offset, "x");
        if (OtherLinesUnchanged())
            throw new InvalidOperationException("Removing the Setext marker must invalidate the heading above it");
        document.Insert(0, "\n");
        if (latest is { SingleLineOffset: not null })
            throw new InvalidOperationException("Newline edits cannot use a single-line redraw");
        Console.WriteLine("PASS local redraw distinguishes unchanged neighbors and a Setext change");
    }

    private static void CheckChangeRanges()
    {
        var source = string.Concat(Enumerable.Repeat("plain paragraph\n\n", 600)) + "**aaaa**";
        var document = new TextDocument(source);
        using var semantics = new MarkdownSemanticDocument(document);
        void AssertCurrent(string label)
        {
            if (!semantics.TryGetCurrent(out var current))
                throw new InvalidOperationException(label);
            MarkdownEditBehavior.AssertEquivalent(MarkdownSemanticSnapshot.Parse(document.Text), current, label);
        }

        document.Insert(source.Length - 4, "a");
        AssertCurrent("repeated suffix");
        document.Replace(0, 5, "plain title");
        AssertCurrent("replacement with equal prefix");
        using (document.RunUpdate())
        {
            document.Insert(0, "# ");
            document.Remove(document.TextLength - 2, 2);
        }
        AssertCurrent("distant batch");
        document.UndoStack.Undo();
        AssertCurrent("batch undo");
        document.UndoStack.Redo();
        AssertCurrent("batch redo");
        Console.WriteLine("PASS single and compound edit windows preserve semantic line indexes");
    }

    private static string BuildOrdinary98k()
    {
        var builder = new StringBuilder(100_000);
        var index = 0;
        while (builder.Length < 98_000)
        {
            builder.Append("Plain paragraph ").Append(index)
                .Append(" contains ordinary editable words and enough neutral content for profiling.\n\n");
            if ((index++ % 17) == 0)
            {
                builder.Append("A **bold** token and https://example.com/path nearby.\n\n");
            }
        }
        return builder.ToString();
    }
}

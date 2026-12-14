using System;
using System.Windows;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace PaperTodo;

public sealed partial class MarkdownTextBox
{
    public bool TryGetOpenableLinkFromTextViewPoint(Point point, out string url) =>
        TryGetOpenableLinkFromTextViewPointCore(point, out url);

    public bool TryGetOpenableLinkFromTextViewPointFast(Point point, out string url) =>
        TryGetOpenableLinkFromTextViewPointCore(point, out url);

    private bool TryGetOpenableLinkFromTextViewPointCore(
        Point point,
        out string url)
    {
        url = "";
        if (Document == null || _semanticDocument == null)
        {
            return false;
        }

        try
        {
            EnsureVisualLines();
            var textView = TextArea.TextView;
            if (!textView.VisualLinesValid)
            {
                return false;
            }

            var editorPoint = textView.TranslatePoint(point, this);
            if (!TryGetCharacterIndexFromPoint(editorPoint, out var characterIndex))
            {
                return false;
            }

            var offset = Math.Clamp(characterIndex, 0, Document.TextLength);
            var off = MarkdownRenderMode == MarkdownRenderModes.Off;
            if (off && !_semanticDocument.HasCurrentSnapshot &&
                !MayContainHttpLink(Document.GetLineByOffset(offset)))
                return false;

            MarkdownSemanticLink link;
            if (off && (Off499Probe.Mode is 'C' or 'D') && !_semanticDocument.HasCurrentSnapshot)
            {
                var line = Document.GetLineByOffset(offset);
                if (OutsideToken(line, offset))
                {
                    Off499Probe.Reject++;
                    return false;
                }
                if (_semanticDocument.TryProjection(line, false, out var one))
                {
                    if (!TryResolveLinkAtVisualOffset(one, offset - line.Offset, out var local)) return false;
                    link = MarkdownSemanticSnapshot.ShiftLink(local, line.Offset);
                }
                else if (!TryGetCurrentSemanticSnapshot(out var full) ||
                         !TryResolveLinkAtVisualOffset(full, offset, out link)) return false;
            }
            else if (!TryGetCurrentSemanticSnapshot(out var snapshot) ||
                     !TryResolveLinkAtVisualOffset(snapshot, offset, out link)) return false;
            if (off && !IsLiteralBareHttpLink(link))
            {
                return false;
            }

            if (!IsLinkSegmentHit(point, link.Start, link.Length) ||
                !TryNormalizeMarkdownUrl(link.Url, out var normalizedUrl))
            {
                return false;
            }

            url = normalizedUrl;
            return true;
        }
        catch
        {
            return false;
        }
    }

    // Bare links stop at whitespace. Include offset-1 as well as offset; never
    // conclude "absent" if more than 128 characters would have to be scanned.
    private bool OutsideToken(DocumentLine line, int offset)
    {
        var i = offset;
        var floor = Math.Max(line.Offset, offset - 128);
        for (; i >= floor; --i)
        {
            if (i < offset && char.IsWhiteSpace(Document.GetCharAt(i))) return true;
            if (HasHttpSchemeAt(Document, i, line.EndOffset)) return false;
        }
        return floor == line.Offset;
    }

    private static readonly char[] HttpInitials = ['h', 'H'];
    private DocumentLine? _lastLineWithoutHttpScheme;

    // A negative hint only, cleared on every edit. The string overload of AvalonEdit's
    // IndexOf copies the entire line. Scan the rope instead and leave context to Markdig.
    private bool MayContainHttpLink(DocumentLine line)
    {
        if (ReferenceEquals(line, _lastLineWithoutHttpScheme)) return false;

        var end = line.EndOffset;
        for (var i = line.Offset; i < end; i++)
        {
            i = Document.IndexOfAny(HttpInitials, i, end - i);
            if (i < 0) break;
            if (HasHttpSchemeAt(Document, i, end)) return true;
        }

        _lastLineWithoutHttpScheme = line;
        return false;
    }

    private static bool HasHttpSchemeAt(TextDocument document, int start, int end)
    {
        if (end - start < 7 ||
            document.GetCharAt(start) is not ('h' or 'H') ||
            document.GetCharAt(start + 1) is not ('t' or 'T') ||
            document.GetCharAt(start + 2) is not ('t' or 'T') ||
            document.GetCharAt(start + 3) is not ('p' or 'P'))
            return false;

        var colon = start + 4;
        if (document.GetCharAt(colon) is 's' or 'S') colon++;
        return colon + 2 < end && document.GetCharAt(colon) == ':' &&
            document.GetCharAt(colon + 1) == '/' && document.GetCharAt(colon + 2) == '/';
    }

    private static bool TryResolveLinkAtVisualOffset(
        MarkdownSemanticSnapshot snapshot,
        int offset,
        out MarkdownSemanticLink link)
    {
        if (snapshot.TryGetLinkAtOffset(offset, out link))
        {
            return true;
        }

        return offset > 0 && snapshot.TryGetLinkAtOffset(offset - 1, out link);
    }

    private bool IsLiteralBareHttpLink(MarkdownSemanticLink link)
    {
        if (!link.IsAuto || link.Length <= 0 || Document == null ||
            link.Start < 0 || link.End > Document.TextLength)
        {
            return false;
        }

        return HasHttpSchemeAt(Document, link.Start, link.End);
    }

    private bool IsLinkSegmentHit(Point point, int startOffset, int length)
    {
        if (length <= 0)
        {
            return false;
        }

        var textView = TextArea.TextView;
        var segment = new TextSegment
        {
            StartOffset = startOffset,
            Length = length
        };

        foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(
                     textView,
                     segment,
                     true))
        {
            var hitRect = new Rect(
                rect.X - 2,
                rect.Y - 2,
                rect.Width + 4,
                rect.Height + 4);
            if (hitRect.Contains(point))
            {
                return true;
            }
        }

        return false;
    }
}

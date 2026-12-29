using System;
using System.Buffers;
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
            MarkdownSemanticSnapshot? snapshot = null;
            if (off && !_semanticDocument.HasCurrentSnapshot)
            {
                var line = Document.GetLineByOffset(offset);
                if (!MayContainHttpLink(line) || !MayHitBareHttpToken(line, offset))
                    return false;

                snapshot = IsolatedOpeningUrl(line);
            }

            if ((snapshot == null && !TryGetCurrentSemanticSnapshot(out snapshot)) ||
                !TryResolveLinkAtVisualOffset(snapshot, offset, out var link) ||
                (off && !IsLiteralBareHttpLink(link)))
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

    private static readonly SearchValues<char> SimpleUrlCharacters =
        SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789:/.-");
    private MarkdownSemanticSnapshot? _offOpeningUrl;

    // At BOF there is no preceding container or offset translation. A completely
    // blank next row ends the paragraph, and these characters cannot open code,
    // HTML, escapes, a link label or a reference. Demand one exact Markdig-derived
    // bare link; retain only this small first-row result until text or mode changes.
    private MarkdownSemanticSnapshot? IsolatedOpeningUrl(DocumentLine line)
    {
        if (line.Offset != 0 || line.Length is < 8 or > 512 ||
            line.NextLine is not { Length: 0 } ||
            Document.TextLength < MarkdownSemanticDocument.FullParseThresholdChars)
            return null;
        if (_offOpeningUrl != null) return _offOpeningUrl;
        if (!HasHttpSchemeAt(Document, 0, line.EndOffset)) return null;

        var source = Document.GetText(line);
        if (source.AsSpan().ContainsAnyExcept(SimpleUrlCharacters)) return null;
        var single = MarkdownSemanticSnapshot.Parse(source);
        if (single.Links.Count != 1) return null;
        var link = single.Links[0];
        if (!link.IsAuto || link.Start != 0 || link.Length != source.Length)
            return null;
        return _offOpeningUrl = single;
    }

    private static readonly char[] HttpInitials = ['h', 'H'];
    private DocumentLine? _httpSchemeLine;
    private bool _lineHasHttpScheme;

    // Only a hint, cleared on every edit. The string overload of AvalonEdit's
    // IndexOf copies the entire line. Scan the rope instead and leave context to Markdig.
    private bool MayContainHttpLink(DocumentLine line)
    {
        if (!ReferenceEquals(line, _httpSchemeLine))
        {
            _lineHasHttpScheme = ContainsHttpScheme(line);
            _httpSchemeLine = line;
        }
        return _lineHasHttpScheme;
    }

    private bool ContainsHttpScheme(DocumentLine line)
    {
        var end = line.EndOffset;
        for (var i = line.Offset; i < end; i++)
        {
            i = Document.IndexOfAny(HttpInitials, i, end - i);
            if (i < 0) break;
            if (HasHttpSchemeAt(Document, i, end)) return true;
        }

        return false;
    }

    // CollectBareHttpLinks stops at whitespace. Include offset and offset - 1,
    // just like TryResolveLinkAtVisualOffset. A long token is unknown, not a miss.
    private bool MayHitBareHttpToken(DocumentLine line, int offset)
    {
        const int lookBehind = 128;
        var first = Math.Max(line.Offset, offset - lookBehind);
        for (var i = offset; i >= first; i--)
        {
            if (i < offset && char.IsWhiteSpace(Document.GetCharAt(i))) return false;
            if (HasHttpSchemeAt(Document, i, line.EndOffset)) return true;
        }
        return first > line.Offset;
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

using System.Buffers;
using System.Diagnostics;
using ICSharpCode.AvalonEdit.Document;

namespace PaperTodo;

/// <summary>
/// 一次文本编辑引起的语义变化。仅当本次走了局部增量解析（≥阈值且未被引用/围栏等拒收）才产出；
/// desc==null 表示整篇解析 / 不可局部 rebase，折叠表应回退全量重建。
/// </summary>
internal readonly record struct MarkdownSourceChange(
    MarkdownSemanticSnapshot OldSnapshot,
    MarkdownSemanticSnapshot NewSnapshot,
    MarkdownSemanticIncrementalWindow Window,
    int? SingleLineOffset)
{
    // A canonical diff can move to an identical occurrence at the other end of a
    // repeated block. Its splice window then cannot describe which rows AvalonEdit reused.
    internal bool CoversActualEdit { get; init; }
}

/// <summary>
/// Same-thread semantic cache. Rendered modes start with a full Markdig snapshot.
/// Off invalidates on edit and parses only on a semantic request. Edits below 8K characters
/// are also parsed in full; larger notes use the lightweight local reparse path and synchronously
/// fall back to a full parse only for the few global reference-definition cases it declines.
/// There is no worker, semaphore, pending queue, stale generation or concurrent publication path.
/// </summary>
internal sealed partial class MarkdownSemanticDocument : IDisposable
{
    internal const int FullParseThresholdChars = 8_000;

    private readonly TextDocument _document;
    private MarkdownSemanticSnapshot? _snapshot;
    private string _snapshotSource = string.Empty;
    private bool _tracking;
    private (int Offset, int RemovalLength)? _singleChange;
    private bool _batch;
    private bool _disposed;

    public MarkdownSemanticDocument(TextDocument document, bool trackChanges = true)
    {
        _document = document ?? throw new ArgumentNullException(nameof(document));
        _document.TextChanged += OnDocumentTextChanged;
        SetTracking(trackChanges);
    }

    internal void SetTracking(bool enabled)
    {
        if (_disposed || _tracking == enabled) return;
        ProbeClear();
        _tracking = enabled;
        if (enabled)
        {
            _snapshotSource = _document.Text;
            _snapshot ??= MarkdownSemanticSnapshot.Parse(_snapshotSource);
            _document.Changed += RememberChange;
        }
        else
        {
            _document.Changed -= RememberChange;
            _singleChange = null;
            _batch = false;
            _snapshot = null;
            _snapshotSource = string.Empty;
        }
    }

    /// <summary>
    /// Raised synchronously after semantics for the completed TextDocument change are published.
    /// Consumers may still defer visual invalidation to their normal WPF render priority.
    /// 参数为 null 表示该次未能局部解析（见 <see cref="MarkdownSourceChange"/>）。
    /// </summary>
    public event Action<MarkdownSourceChange?>? SnapshotChanged;

    internal bool HasCurrentSnapshot => !_disposed && _snapshot != null;

    public bool TryGetCurrent(out MarkdownSemanticSnapshot snapshot)
    {
        if (!_disposed)
        {
            snapshot = _tracking ? (_snapshot ??= MarkdownSemanticSnapshot.Parse(_document.Text)) : ProbeLoad();
            return true;
        }

        snapshot = null!;
        return false;
    }

    // Only one primitive change is in snapshot coordinates. For a batch keep the
    // existing final-text diff rather than composing undo/IME offsets.
    private void RememberChange(object? sender, DocumentChangeEventArgs change)
    {
        _batch |= _singleChange != null;
        _singleChange = (change.Offset, change.RemovalLength);
    }

    private void OnDocumentTextChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (!_tracking)
        {
            ProbeOnEdit();
            _snapshot = null;
            return;
        }

        var edit = _batch ? null : _singleChange;
        _batch = false;
        _singleChange = null;
        var previous = _snapshot!;
        var source = _document.Text;
        MarkdownSemanticSnapshot next;
        MarkdownSourceChange? change = null;
        if (source.Length < FullParseThresholdChars)
        {
            next = MarkdownSemanticSnapshot.Parse(source);
        }
        else if (MarkdownSemanticSnapshot.TryParseIncrementalLocal(
                     _snapshotSource,
                     previous,
                     source,
                     out var incremental,
                     out var window,
                     edit))
        {
            next = incremental;
            int? singleLineOffset = null;
            if (edit is { } single && previous.LineCount == next.LineCount &&
                !_snapshotSource.AsSpan(single.Offset, single.RemovalLength).ContainsAny('\r', '\n') &&
                !source.AsSpan(single.Offset, single.RemovalLength + source.Length - _snapshotSource.Length).ContainsAny('\r', '\n'))
            {
                singleLineOffset = single.Offset;
            }
            change = new MarkdownSourceChange(previous, incremental, window, singleLineOffset)
            {
                CoversActualEdit = edit is { } raw &&
                    window.OldStart <= raw.Offset && raw.Offset + raw.RemovalLength <= window.OldEnd &&
                    window.NewStart <= raw.Offset &&
                    raw.Offset + raw.RemovalLength + (source.Length - _snapshotSource.Length) <= window.NewEnd
            };
        }
        else
        {
            next = MarkdownSemanticSnapshot.Parse(source);
        }

        _snapshotSource = source;
        _snapshot = next;
        SnapshotChanged?.Invoke(change);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        ProbeClear();
        _disposed = true;
        _document.Changed -= RememberChange;
        _singleChange = null;
        _document.TextChanged -= OnDocumentTextChanged;
        _snapshotSource = string.Empty;
        _snapshot = MarkdownSemanticSnapshot.Empty;
        SnapshotChanged = null;
    }
}

// EXPERIMENT ONLY. A is the PR path with counters; B deliberately stress-tests arbitrary
// dirty snapshots; C tries a restricted single-line projection, never a global snapshot.
internal static class Off499Probe
{
    internal static char Mode = 'A';
    internal static int Full, Local, Cached, Project, Window, Reject, Fallback, ProjectCached;
    internal static double Materialize, Parse, Ast, Splice, Scan;
    internal static void Reset()
    {
        Full = Local = Cached = Project = Window = Reject = Fallback = ProjectCached = 0;
        Materialize = Parse = Ast = Splice = Scan = 0;
    }
    internal static long Start() => Stopwatch.GetTimestamp();
    internal static double Elapsed(long t) => Stopwatch.GetElapsedTime(t).TotalMilliseconds;
    internal static string Read(TextDocument doc)
    {
        var t = Start();
        var text = doc.Text;
        Materialize += Elapsed(t);
        return text;
    }
}

internal sealed partial class MarkdownSemanticDocument
{
    private string? _probeText;
    private MarkdownSemanticSnapshot? _probeOld;
    private int _probeChanges;
    private int _probeLine = -1;
    private bool _probeList;
    private MarkdownSemanticSnapshot? _projection;
    internal int RetainedChars => _probeText?.Length ?? 0;
    internal MarkdownSemanticSnapshot? ProbeResult => _snapshot;
    internal MarkdownSemanticSnapshot? Projection => _projection;
    private void ProbeClear()
    {
        _probeLine = -1;
        _projection = null;
        _probeOld = null;
        _probeText = null;
        _probeChanges = 0;
    }

    private void ProbeOnEdit()
    {
        _projection = null;
        _probeLine = -1;
        if (Off499Probe.Mode != 'B' || _probeText == null ||
            ++_probeChanges > 32 || Math.Abs(_document.TextLength - _probeText.Length) > 512)
        {
            ProbeClear();
            return;
        }
        _probeOld ??= _snapshot;
    }

    private MarkdownSemanticSnapshot ProbeLoad()
    {
        if (_snapshot != null)
        {
            Off499Probe.Cached++;
            return _snapshot;
        }
        var source = Off499Probe.Read(_document);
        var t = Off499Probe.Start();
        if (Off499Probe.Mode == 'B' && _probeOld != null && _probeText != null &&
            source.Length >= FullParseThresholdChars &&
            MarkdownSemanticSnapshot.TryParseIncrementalLocal(_probeText, _probeOld, source,
                out var next, out var window))
        {
            _snapshot = next;
            Off499Probe.Window += window.NewEnd - window.NewStart;
            Off499Probe.Local++;
        }
        else
        {
            if (_probeOld != null) Off499Probe.Fallback++;
            _snapshot = MarkdownSemanticSnapshot.Parse(source);
            Off499Probe.Full++;
        }
        Off499Probe.Parse += Off499Probe.Elapsed(t);
        ProbeClear();
        if (Off499Probe.Mode == 'B' && source.Length is >= FullParseThresholdChars and <= 100000)
            _probeText = source;
        return _snapshot;
    }

    // Deliberately small, reject complex Markdown anywhere. Use Markdig + the regular
    // list plan / URL rules, not a second parser. Never use this snapshot on another line.
    private static readonly SearchValues<char> Risk = SearchValues.Create(
        "\x60~<>\\[]*_#|=!\t\u0000");
    // D: ordinary markup elsewhere is not automatically a blocker. Keep strict
    // checks on this line, exclude cross-line code/html/quote hazards globally.
    // Require a directly preceding blank boundary for the short flat list.
    private static readonly SearchValues<char> GlobalRisk = SearchValues.Create(
        "\x60~<>\\!\t\u0000");
    private static bool PlainTail(DocumentLine line, string text)
    {
        int left=96;
        for(var row=line;row != null;row=row.PreviousLine)
        {
            if(row.Length==0) return true;
            if(--left<0 || row.Length is <3 or >512) return false;
            var value=text.AsSpan(row.Offset,row.Length);
            if(!value.StartsWith("- ") || !char.IsLetterOrDigit(value[2]) || value.ContainsAny(Risk))
                return false;
        }
        return true;
    }
    internal bool TryProjection(DocumentLine line, bool list, out MarkdownSemanticSnapshot projection)
    {
        projection = null!;
        if (_disposed || _tracking || _snapshot != null || Off499Probe.Mode is not ('C' or 'D') ||
            _document.TextLength < FullParseThresholdChars || line.Length is < 3 or > 512)
            return false;
        if (_probeList == list && _probeLine == line.Offset && _projection != null)
        {
            Off499Probe.ProjectCached++;
            projection = _projection;
            return true;
        }

        var text = Off499Probe.Read(_document);
        var t = Off499Probe.Start();
        var span = text.AsSpan(line.Offset, line.Length);
        bool possible = list
            ? line.EndOffset == text.Length && span.StartsWith("- ") && char.IsLetterOrDigit(span[2])
            : !char.IsWhiteSpace(span[0]) && (line.PreviousLine?.Length ?? 0) == 0 &&
              (line.NextLine?.Length ?? 0) == 0;
        if(possible && text.AsSpan().ContainsAny(Risk))
        {
            possible=Off499Probe.Mode=='D' && !span.ContainsAny(Risk) &&
                (list ? !text.AsSpan().ContainsAny(GlobalRisk) && PlainTail(line,text)
                      : line.Offset==0);
        }
        Off499Probe.Scan += Off499Probe.Elapsed(t);
        if (!possible) return false;

        t = Off499Probe.Start();
        var one = MarkdownSemanticSnapshot.Parse(span.ToString());
        Off499Probe.Parse += Off499Probe.Elapsed(t);
        _projection = projection = one;
        _probeLine = line.Offset;
        _probeList = list;
        Off499Probe.Project++;
        Off499Probe.Window += span.Length;
        return true;
    }
}

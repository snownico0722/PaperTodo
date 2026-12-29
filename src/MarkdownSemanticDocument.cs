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
internal sealed class MarkdownSemanticDocument : IDisposable
{
    internal static int FullParseThresholdChars => InjectionParameters.MarkdownFullParseThreshold.Value;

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
            snapshot = _snapshot ??= MarkdownSemanticSnapshot.Parse(_document.Text);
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

        _disposed = true;
        _document.Changed -= RememberChange;
        _singleChange = null;
        _document.TextChanged -= OnDocumentTextChanged;
        _snapshotSource = string.Empty;
        _snapshot = MarkdownSemanticSnapshot.Empty;
        SnapshotChanged = null;
    }
}

using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace PaperTodo;

public sealed partial class StateStore
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerOptions.Strict)
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = StateJsonReadPolicy.CommentHandling,
        AllowTrailingCommas = StateJsonReadPolicy.AllowTrailingCommas,
        // Tolerate unknown properties so configs written by older / experimental builds (e.g.
        // retired deepCapsuleDock* fields) still load instead of crashing on startup. The Strict
        // preset otherwise sets Disallow, which makes any removed/renamed field fatal.
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Skip
    };

    private static readonly JsonSerializerOptions CoreFileWriteOptions = new(JsonOptions)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };

    private readonly IDurableAtomicFileWriter _atomicWriter;

    public StateStore()
        : this(AppContext.BaseDirectory, DurableAtomicFileWriter.Shared)
    {
    }

    internal StateStore(string dataDirectory, IDurableAtomicFileWriter atomicWriter)
        : this(dataDirectory, atomicWriter, 1) { }

    internal StateStore(string dataDirectory, IDurableAtomicFileWriter atomicWriter, int workspaceNumber)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentNullException.ThrowIfNull(atomicWriter);
        var paths = new WorkspacePaths(dataDirectory, workspaceNumber);
        WorkspaceNumber = workspaceNumber;
        FilePath = paths.Data;
        BackupPath = paths.Backup;
        _atomicWriter = atomicWriter;
    }

    public string FilePath { get; }
    public string BackupPath { get; }
    internal bool NeedsStartupRecoverySave { get; private set; }
    internal bool NormalizedCollapsedStateOnLoad { get; private set; }

    public AppState Load() => Load(out _);

    // Settings inheritance reads the committed main document only. It must not
    // open recovery UI, stage a recovery write or initialize a blank workspace.
    internal AppState ReadCommittedWorkspaceState() => ReadLoadDocument(File.ReadAllBytes(FilePath));

    // A healthy committed primary is authoritative. A healthy fixed backup is next.
    // Only if both are unavailable do we select the newest complete interrupted write.
    // Existing data is never replaced by a blank workspace without an explicit choice.
    internal AppState Load(out bool initializedEmpty,
        Func<DateTime?, WorkspaceRecoveryChoice>? confirmRecovery = null,
        Func<Exception, WorkspaceRecoveryChoice>? confirmBackupReadFailure = null)
    {
        initializedEmpty = false;
        NeedsStartupRecoverySave = false;
        NormalizedCollapsedStateOnLoad = false;
        _pendingStartupRecovery = null;
        TryPruneConflictArchives();

        var primaryExists = FileExistsForCollection(FilePath);
        var primaryBytes = primaryExists ? File.ReadAllBytes(FilePath) : null;
        if (primaryBytes != null)
        {
            try
            {
                var state = ReadLoadDocument(primaryBytes);
                _writeLock.Wait();
                try { TryCleanupOrphanedTempsCore(); }
                finally { _writeLock.Release(); }
                return state;
            }
            catch (JsonException) { /* Try the fixed backup. */ }
        }

        bool backupExists;
        byte[]? backupBytes;
        while (true)
        {
            try
            {
                backupExists = FileExistsForCollection(BackupPath);
                backupBytes = backupExists ? File.ReadAllBytes(BackupPath) : null;
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (confirmBackupReadFailure == null) throw;
                WriteLifetime.ThrowIfStopped();
                var choice = confirmBackupReadFailure(ex);
                WriteLifetime.ThrowIfStopped();
                if (choice == WorkspaceRecoveryChoice.Retry) continue;
                if (choice != WorkspaceRecoveryChoice.CreateEmpty)
                    throw new OperationCanceledException("Workspace recovery was canceled.");

                // The user explicitly chose to rebuild, not to try more sources.
                // Keep the unreadable backup intact and use the normal commit checks.
                _pendingStartupRecovery = PendingStartupRecovery.ForEmptyWorkspace(primaryBytes);
                initializedEmpty = true;
                NeedsStartupRecoverySave = true;
                return new AppState();
            }
        }
        if (backupBytes != null)
        {
            try
            {
                var state = ReadLoadDocument(backupBytes);
                _pendingStartupRecovery = PendingStartupRecovery.FromFixedBackup(
                    BackupPath, backupBytes, primaryBytes,
                    RecoveryReceipt("WorkspaceRecoverySourceFixed", BackupPath, TryGetSnapshotTimeUtc(BackupPath)));
                NeedsStartupRecoverySave = true;
                return state;
            }
            catch (JsonException) { /* Try complete interrupted snapshots. */ }
        }

        var interruptedPaths = InterruptedWritePaths();
        var latest = FindLatestInterruptedWrite(interruptedPaths, out var equivalentPaths, out var readFailure);
        if (latest != null)
        {
            _pendingStartupRecovery = PendingStartupRecovery.FromTemporary(
                latest.Path, latest.Bytes, primaryBytes, equivalentPaths.ToArray(),
                RecoveryReceipt("WorkspaceRecoverySourceTemporary", latest.Path, latest.LastWriteTimeUtc));
            NeedsStartupRecoverySave = true;
            NormalizedCollapsedStateOnLoad = latest.NormalizedCollapsedState;
            return latest.State;
        }

        // Existing data requires a choice, whether history is available or not.
        if (primaryExists || backupExists || interruptedPaths.Length != 0)
        {
            var history = new CoreHistoryBackup(Path.GetDirectoryName(FilePath)!);
            foreach (var snapshot in history.ReadWorkspaceSnapshots(WorkspaceNumber, ex => readFailure ??= ex))
            {
                if (!TryReadCompleteDocument(snapshot.Bytes, out _, out var historicalState)) continue;
                var choice = ChooseWorkspaceRecovery(confirmRecovery, snapshot.TimestampUtc);
                NeedsStartupRecoverySave = true;
                if (choice == WorkspaceRecoveryChoice.CreateEmpty)
                {
                    _pendingStartupRecovery = PendingStartupRecovery.ForEmptyWorkspace(primaryBytes);
                    initializedEmpty = true;
                    // Keep other workspace entries when a valid catalog is available.
                    var catalog = WorkspaceNumber == 1 ? historicalState!.Workspaces?.Normalized() : null;
                    if (catalog != null) catalog.Active = 1;
                    return new AppState { Workspaces = catalog };
                }
                _pendingStartupRecovery = PendingStartupRecovery.FromHistory(snapshot, primaryBytes,
                    RecoveryReceipt("WorkspaceRecoverySourceHistory", snapshot.ArchivePath, snapshot.TimestampUtc));
                return historicalState!;
            }

            if (readFailure != null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(readFailure).Throw();
            ChooseWorkspaceRecovery(confirmRecovery, null);
            _pendingStartupRecovery = PendingStartupRecovery.ForEmptyWorkspace(primaryBytes);
        }

        initializedEmpty = true;
        NeedsStartupRecoverySave = true;
        return new AppState();
    }

    private WorkspaceRecoveryChoice ChooseWorkspaceRecovery(
        Func<DateTime?, WorkspaceRecoveryChoice>? confirmRecovery, DateTime? timestamp)
    {
        if (confirmRecovery == null)
            throw new StateRecoveryException(timestamp.HasValue
                ? "WorkspaceFailureHistoryChoiceRequired" : "WorkspaceRecoveryUnavailable");
        WriteLifetime.ThrowIfStopped();
        var choice = confirmRecovery(timestamp);
        // Recheck after the modal loop before staging any recovery or fallback.
        WriteLifetime.ThrowIfStopped();
        if (choice == WorkspaceRecoveryChoice.Exit) throw new WorkspaceRecoveryExitException();
        if (choice == WorkspaceRecoveryChoice.Fallback) throw new WorkspaceRecoveryFallbackException();
        if (choice != WorkspaceRecoveryChoice.CreateEmpty &&
            !(choice == WorkspaceRecoveryChoice.Restore && timestamp.HasValue))
            throw new OperationCanceledException("Workspace recovery was canceled.");
        return choice;
    }

    private AppState ReadLoadDocument(byte[] bytes)
    {
        var json = DecodeStateBytes(bytes);
        var state = ReadCoreState(json)
            ?? throw new JsonException("The state document deserialized to null.");
        MigrateLegacyTopBarSettings(state, json);
        var collapsedBefore = state.Papers?.Where(p => p?.IsCollapsed == true).ToArray();
        NormalizeWorkspaceDocument(state);
        NormalizedCollapsedStateOnLoad = collapsedBefore?.Any(p => !p.IsCollapsed) == true;
        return state;
    }

    internal bool TryCollectProtectedImageIds(
        AppState currentState,
        out HashSet<string> protectedImageIds) =>
        TryCollectImageReferences(currentState, out protectedImageIds, requireCommittedState: true);

    internal bool TryReadProtectedImageIds(
        AppState currentState,
        out HashSet<string> protectedImageIds) =>
        TryCollectImageReferences(currentState, out protectedImageIds, requireCommittedState: false);

    private bool TryCollectImageReferences(
        AppState currentState,
        out HashSet<string> protectedImageIds,
        bool requireCommittedState)
    {
        protectedImageIds = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            // Reference protection can inspect pending recovery. GC and ID reuse
            // still require the selected recovery to commit first.
            if (WriteLifetime.IsStopped || (requireCommittedState && _pendingStartupRecovery != null) ||
                !TryAddImageReferences(currentState, protectedImageIds))
            {
                protectedImageIds.Clear();
                return false;
            }

            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddIfExists(paths, FilePath);
            AddIfExists(paths, BackupPath);
            paths.UnionWith(InterruptedWritePaths());
            // Recovery includes rejected local/baseline values, not just the external file.
            var directory = Path.GetDirectoryName(FilePath)!;
            foreach (var path in Directory.EnumerateFiles(directory, ConflictFilePrefix + "*.json*"))
            {
                if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                    path.EndsWith(".json.tmp", StringComparison.OrdinalIgnoreCase)) paths.Add(path);
            }

            if (requireCommittedState && paths.Count == 0)
            {
                protectedImageIds.Clear();
                return false;
            }

            foreach (var path in paths)
            {
                try
                {
                    var json = DecodeStateBytes(File.ReadAllBytes(path));
                    var isDiff = path.EndsWith(".diff.json", StringComparison.OrdinalIgnoreCase) ||
                        path.EndsWith(".diff.json.tmp", StringComparison.OrdinalIgnoreCase);
                    if (isDiff)
                    {
                        // Damaged files are not a recovery source. Valid archives still
                        // protect every rejected local, baseline and external image.
                        _ = TryAddConflictImageReferences(json, protectedImageIds);
                        continue;
                    }
                    var snapshot = ReadCoreState(json);
                    if (snapshot != null)
                        _ = TryAddImageReferences(snapshot, protectedImageIds);
                }
                catch (JsonException)
                {
                    // The product does not salvage malformed snapshots; a stale broken
                    // recovery file must not disable image cleanup forever.
                    continue;
                }
            }

            return true;
        }
        catch
        {
            // An unreadable source leaves the reference set incomplete.
            protectedImageIds.Clear();
            return false;
        }
    }

    private static void AddIfExists(HashSet<string> paths, string path)
    {
        if (FileExistsForCollection(path))
        {
            paths.Add(path);
        }
    }

    private static bool FileExistsForCollection(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.Directory) != 0)
            {
                throw new InvalidDataException($"Expected a state file at '{path}'.");
            }

            return true;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
    }

    private static bool TryAddImageReferences(AppState state, HashSet<string> imageIds)
    {
        if (state.Papers == null)
        {
            return false;
        }

        foreach (var paper in state.Papers)
        {
            if (paper == null)
            {
                return false;
            }

            foreach (var imageId in MarkdownImageReferences.CollectImageIds(paper.Content))
            {
                imageIds.Add(imageId);
            }
            if (paper.WorkspaceMaterials is { } materials)
            {
                // Do not normalize away malformed entries before this destructive-use scan.
                // Current documents and recovery snapshots both protect material-owned images.
                if (materials.Items == null) return false;
                foreach (var item in materials.Items.Values)
                {
                    if (item == null) return false;
                }
                imageIds.UnionWith(MarkdownImageReferences.CollectImageIds(WorkspaceMaterials.RenderMarkdown(materials)));
            }
        }

        return true;
    }

    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private long _latestWrittenVersion = 0;

    public string SerializeState(AppState state) =>
        SerializeRawState(ProjectForPersistence(state));

    public void SaveJsonSync(string json, long version)
    {
        _writeLock.Wait();
        try
        {
            WriteLifetime.ThrowIfStopped();
            if (version < _latestWrittenVersion)
            {
                return;
            }
            WriteJsonInternal(json, version);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task SaveJsonAsync(string json, long version)
    {
        await _writeLock.WaitAsync();
        try
        {
            WriteLifetime.ThrowIfStopped();
            if (version < _latestWrittenVersion)
            {
                return;
            }
            await Task.Run(() => WriteJsonInternal(json, version));
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public bool TryRefreshBackupFromPrimary()
    {
        _writeLock.Wait();
        try
        {
            WriteLifetime.ThrowIfStopped();
            if (_pendingStartupRecovery != null ||
                !TryReadValidatedStateBytes(FilePath, out var primaryBytes))
                return false;

            // Existing maintenance also retries cleanup after a temporary file lock.
            TryCleanupOrphanedTempsCore();

            if (TryReadValidatedStateBytes(BackupPath, out var backupBytes) &&
                primaryBytes.AsSpan().SequenceEqual(backupBytes))
                return true;

            // A complete interrupted backup snapshot can be different from the
            // committed primary. Preserve that full alternative before the fixed
            // temporary name is reused; incomplete fragments are not salvaged.
            var preservedTemporarySource = PreserveDistinctTemporarySource(
                BackupPath + ".tmp", DecodeStateBytes(primaryBytes),
                WriteLifetime.ThrowIfStopped);
            _atomicWriter.Write(
                BackupPath,
                primaryBytes,
                tempPath =>
                    TryReadValidatedStateBytes(tempPath, out var writtenBytes) &&
                    primaryBytes.AsSpan().SequenceEqual(writtenBytes),
                beforeReplace: WriteLifetime.ThrowIfStopped);
            if (preservedTemporarySource) TryCleanupOrphanedTempsCore();
            return true;
        }
        catch { return false; }
        finally { _writeLock.Release(); }
    }

    private void WriteJsonInternal(string json, long version, Action? beforeReplace = null)
    {
        void ValidateWrite()
        {
            WriteLifetime.ThrowIfStopped();
            ValidatePendingStartupRecovery();
            beforeReplace?.Invoke();
        }
        var completingRecovery = _pendingStartupRecovery != null;
        bool preservedTemporarySource;
        byte[] bytes;
        try
        {
            ValidateWrite();
            PreparePendingStartupRecoveryForSave(ValidateWrite);
            // Backup recovery or a healthy primary may coexist with a complete,
            // uncommitted primary temp. Never truncate a DISTINCT full snapshot.
            preservedTemporarySource = PreserveDistinctTemporarySource(FilePath + ".tmp", json, ValidateWrite);
            bytes = Encoding.UTF8.GetBytes(json);
            _atomicWriter.Write(FilePath, bytes, beforeReplace: ValidateWrite);
        }
        catch (Exception ex) when (completingRecovery && ex is not OperationCanceledException)
        {
            throw new WorkspaceRecoveryCommitException("WorkspaceRecoveryWriteFailed", WorkspaceNumber, FilePath, ex);
        }
        // Replacement is already durable even if recovery readback fails.
        // Older queued snapshots must not roll back that committed generation.
        _latestWrittenVersion = version;
        try { CompletePendingStartupRecovery(bytes); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new WorkspaceRecoveryCommitException("WorkspaceRecoveryReadbackFailed", WorkspaceNumber, FilePath, ex);
        }
        NeedsStartupRecoverySave = false;
        // Ordinary saves with no displaced source do not scan recovery files.
        if (completingRecovery || preservedTemporarySource) TryCleanupOrphanedTempsCore();
    }

    private static bool TryReadValidatedStateBytes(string path, out byte[] bytes)
    {
        bytes = [];
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }

            bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0)
            {
                return false;
            }

            var state = ReadCoreState(DecodeStateBytes(bytes));
            if (state == null)
            {
                return false;
            }

            NormalizeAfterLoad(state);
            return true;
        }
        catch
        {
            bytes = [];
            return false;
        }
    }

    private static string MoveRecoverySource(string sourcePath, string suffix, Action validateWrite)
    {
        var targetPath = UniqueRecoveryCopyPath(sourcePath, suffix);
        validateWrite();
        // Move within the SAME directory rather than allocating a second full copy.
        // Failure leaves the original path intact, and its writer must not reuse it.
        File.Move(sourcePath, targetPath);
        return targetPath;
    }

    private static string UniqueRecoveryCopyPath(string sourcePath, string suffix)
    {
        var directory = Path.GetDirectoryName(sourcePath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = AppContext.BaseDirectory;
        }

        var stem = Path.GetFileNameWithoutExtension(sourcePath);
        var extension = Path.GetExtension(sourcePath);
        var stamp = DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss-fff");
        var candidate = Path.Combine(directory, $"{stem}.{suffix}.{stamp}{extension}");
        for (var i = 2; File.Exists(candidate); i++)
        {
            candidate = Path.Combine(directory, $"{stem}.{suffix}.{stamp}.{i}{extension}");
        }

        return candidate;
    }

    private static void PrepareForSave(AppState state)
    {
        // Runtime commands own business invariants. Saving only repairs values that could make
        // serialization fail; it must not rebuild collections, migrate settings, or change links.
        state.Papers ??= new List<PaperData>();
        RemoveNullEntriesInPlace(state.Papers);

        state.CapsuleCollapseAllActiveQueues ??= new Dictionary<string, bool>();
        state.GlobalHotkeys ??= new Dictionary<string, string>();
        state.GlobalHotkeyEnabled ??= new Dictionary<string, bool>();
        state.DisabledPluginIds ??= new List<string>();
        state.DisabledPluginIds = NormalizeDisabledPluginIds(state.DisabledPluginIds);
        state.DeepCapsuleQueueStartTopMargins ??= new Dictionary<string, double>();
        RemoveNonFiniteValues(state.DeepCapsuleQueueStartTopMargins);

        if (!IsFinite(state.Zoom))
        {
            state.Zoom = 1.0;
        }

        foreach (var paper in state.Papers)
        {
            paper.Items ??= new List<PaperItem>();
            RemoveNullEntriesInPlace(paper.Items);

            paper.Content ??= "";
            paper.WorkspaceMaterials?.Layout?.PrepareForSave();
            paper.X = NormalizeCoordinate(paper.X, 120);
            paper.Y = NormalizeCoordinate(paper.Y, 120);
            if (!IsFinite(paper.TextZoom))
            {
                paper.TextZoom = 1.0;
            }

            var defaultWidth = paper.Type == PaperTypes.Note
                ? PaperLayoutDefaults.NoteDefaultWidth
                : PaperLayoutDefaults.TodoDefaultWidth;
            var defaultHeight = paper.Type == PaperTypes.Note
                ? PaperLayoutDefaults.NoteDefaultHeight
                : PaperLayoutDefaults.TodoDefaultHeight;
            if (!IsFinite(paper.Width))
            {
                paper.Width = defaultWidth;
            }
            if (!IsFinite(paper.Height))
            {
                paper.Height = defaultHeight;
            }

            if ((paper.DeepCapsuleExpandedX.HasValue && !IsFinite(paper.DeepCapsuleExpandedX.Value)) ||
                (paper.DeepCapsuleExpandedY.HasValue && !IsFinite(paper.DeepCapsuleExpandedY.Value)) ||
                (paper.DeepCapsuleExpandedWidth.HasValue && !IsFinite(paper.DeepCapsuleExpandedWidth.Value)) ||
                (paper.DeepCapsuleExpandedHeight.HasValue && !IsFinite(paper.DeepCapsuleExpandedHeight.Value)))
            {
                ClearDeepCapsuleExpandedGeometry(paper);
            }

            if (paper.DeepCapsuleExpandedDpiScale is double scale && (!IsFinite(scale) || scale <= 0))
            {
                paper.DeepCapsuleExpandedDpiScale = null;
            }

            foreach (var item in paper.Items)
            {
                item.Text ??= "";
            }
        }
    }

    private static List<string> NormalizeDisabledPluginIds(IEnumerable<string?> values) =>
        values
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!.Trim())
            .Where(value => !string.Equals(
                value,
                PaperBodyProviderIds.Markdown,
                StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(value => value, StringComparer.Ordinal)
            .ToList();

    private static void RemoveNonFiniteValues(Dictionary<string, double> values)
    {
        List<string>? invalidKeys = null;
        foreach (var (key, value) in values)
        {
            if (!IsFinite(value))
            {
                invalidKeys ??= new List<string>();
                invalidKeys.Add(key);
            }
        }

        if (invalidKeys == null)
        {
            return;
        }

        foreach (var key in invalidKeys)
        {
            values.Remove(key);
        }
    }

    private static void NormalizeAfterLoad(AppState state, bool deferLinkNormalization = false)
    {
        if (state.Papers == null)
        {
            throw new JsonException("Required property 'papers' cannot be null.");
        }

        RemoveNullEntriesInPlace(state.Papers);

        NormalizeGlobalState(state);
        NormalizePapers(state);
        // A three-way preview must not treat references to a provisionally deleted
        // paper as user edits. The final merged state is normalized after choices.
        if (!deferLinkNormalization)
            NormalizeLinks(state);
        WorkspaceMaterials.Normalize(state);
    }

    private static void MigrateLegacyTopBarSettings(AppState state, string json)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            AllowTrailingCommas = StateJsonReadPolicy.AllowTrailingCommas,
            CommentHandling = StateJsonReadPolicy.CommentHandling
        });
        var root = document.RootElement;
        // New global layout is the only authority when present.
        if (root.TryGetProperty("topBarShortcutOrder", out _)) return;
        var missingTodo = !root.TryGetProperty("todoTopBarShortcuts", out _);
        var missingNote = !root.TryGetProperty("noteTopBarShortcuts", out _);
        if (missingTodo || missingNote)
            PaperTopBarShortcuts.MigrateLegacyBooleans(state, missingTodo, missingNote);
        PaperTopBarShortcuts.MigrateLegacy(state);
    }

    private static void NormalizeGlobalState(AppState state)
    {
        PaperTopBarShortcuts.Normalize(state);
        if (state.Theme is not ("system" or "light" or "dark"))
        {
            state.Theme = "system";
        }

        state.UiLanguage = UiLanguages.Normalize(state.UiLanguage);
        state.DataMergeConflictPolicy = DataMergeConflictPolicies.Normalize(state.DataMergeConflictPolicy);
        state.PaperSkin = PaperSkins.Resolve(state);
        state.ColorScheme = ColorSchemes.Normalize(state.ColorScheme);
        state.MicaBackdropType = MicaBackdropTypes.Normalize(state.MicaBackdropType);
        state.MaterialTransparency = MaterialTransparencyLevels.Normalize(state.MaterialTransparency);
        state.PaperBackgroundLayout = PaperBackgroundLayouts.Normalize(state.PaperBackgroundLayout);

        state.MarkdownRenderMode = MarkdownRenderModes.Normalize(state.MarkdownRenderMode);

        state.ExternalMarkdownExtension = ExternalMarkdownFileExtensions.Normalize(state.ExternalMarkdownExtension);
        state.FullscreenTopmostMode = FullscreenTopmostModes.Normalize(state.FullscreenTopmostMode);
        state.DeepCapsuleSide = DeepCapsuleSides.Normalize(state.DeepCapsuleSide);
        state.DeepCapsuleGapSize = DeepCapsuleGapSizes.Normalize(state.DeepCapsuleGapSize);
        state.DeepCapsuleMonitorDeviceName = WindowWorkAreaHelper.NormalizeQueueMonitorDeviceName(state.DeepCapsuleMonitorDeviceName);
        state.TodoVisualSize = TodoVisualSizes.Normalize(state.TodoVisualSize);
        state.NoteLineSpacing = VisualTextSizes.Normalize(state.NoteLineSpacing);
        state.TodoItemSpacing = VisualTextSizes.Normalize(state.TodoItemSpacing);
        state.NoteTextSize = VisualTextSizes.Normalize(state.NoteTextSize);
        state.TitleTextSize = VisualTextSizes.Normalize(state.TitleTextSize);
        state.CapsuleTextSize = VisualTextSizes.Normalize(state.CapsuleTextSize);
        state.UiFontPreset = UiFontPresets.Normalize(state.UiFontPreset);
        state.TextRenderingProfile = TextRenderingProfiles.Normalize(state.TextRenderingProfile);
        state.ImageReferenceTextMode = ImageReferenceTextModes.Normalize(state.ImageReferenceTextMode);
        state.ExperimentalInactivePaperOpacityLevel = ExperimentalOpacityLevels.Normalize(
            state.ExperimentalInactivePaperOpacityLevel,
            ExperimentalOpacityLevels.DefaultInactivePaper);
        state.ExperimentalRestingCapsuleOpacityLevel = ExperimentalOpacityLevels.Normalize(
            state.ExperimentalRestingCapsuleOpacityLevel,
            ExperimentalOpacityLevels.DefaultRestingCapsule);
        state.ExperimentalEdgeCapsuleHoverIntentSensitivity =
            EdgeCapsuleHoverIntentSensitivities.Normalize(
                state.ExperimentalEdgeCapsuleHoverIntentSensitivity);
        state.ExperimentalShortcutOpacityLevel = ExperimentalOpacityLevels.Normalize(
            state.ExperimentalShortcutOpacityLevel,
            0.35);
        state.ExperimentalTodoReminderQuickMinutes =
            ExperimentalTodoReminderOptions.NormalizeQuickMinutes(
                state.ExperimentalTodoReminderQuickMinutes);
        state.ExperimentalTodoReminderSound =
            TodoReminderSoundOptions.Normalize(
                state.ExperimentalTodoReminderSound);
        state.ExperimentalCapsuleMagnetDistance =
            ExperimentalWindowAttachmentOptions.NormalizeSnapDistance(
                state.ExperimentalCapsuleMagnetDistance);
        state.ExperimentalWindowTetherPreferredEdge =
            ExperimentalWindowTetherOptions.NormalizeEdge(
                state.ExperimentalWindowTetherPreferredEdge);
        state.ExperimentalWindowTetherGap =
            ExperimentalWindowTetherOptions.NormalizeGap(
                state.ExperimentalWindowTetherGap);
        state.Zoom = OverallFontScales.Normalize(state.Zoom);

        state.MaxTitleLength = PaperTitles.NormalizeMaxTitleLength(state.MaxTitleLength);
        state.DeepCapsuleTitleMeasureCharacterLimit = EdgeCapsuleTitleLimit.Normalize(state.DeepCapsuleTitleMeasureCharacterLimit);
        state.GlobalHotkeys = GlobalShortcutCatalog.NormalizeBindings(state.GlobalHotkeys);
        state.GlobalHotkeyEnabled = GlobalShortcutCatalog.NormalizeEnabled(state.GlobalHotkeyEnabled);
        state.DisabledPluginIds ??= new List<string>();
        state.DisabledPluginIds = NormalizeDisabledPluginIds(state.DisabledPluginIds);

        // Child preferences remain saved when their parent presentation is disabled.
        state.CapsuleCollapseAllActiveQueues ??= new Dictionary<string, bool>();
        state.CapsuleCollapseAllActiveQueues = NormalizeCollapseAllActiveQueues(state.CapsuleCollapseAllActiveQueues);
        if (!state.UseCapsuleCollapseAll)
        {
            state.CapsuleCollapseAllActiveQueues.Clear();
        }
        else
        {
            foreach (var key in state.CapsuleCollapseAllActiveQueues.Keys.ToList())
            {
                if (!state.CapsuleCollapseAllActiveQueues[key])
                {
                    state.CapsuleCollapseAllActiveQueues.Remove(key);
                }
            }
        }

        // Per-queue margins are user layout memory, not active collapse-all runtime state. Keep
        // finite remembered positions while the feature is disabled so turning it back on does not
        // silently reset the user's layout. Live work-area clamping still happens at layout time.
        state.DeepCapsuleQueueStartTopMargins ??= new Dictionary<string, double>();
        state.DeepCapsuleQueueStartTopMargins = NormalizeQueueStartTopMargins(state.DeepCapsuleQueueStartTopMargins);
    }

    private static void NormalizePapers(AppState state)
    {
        var usedPaperIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var paper in state.Papers)
        {
            if (string.IsNullOrWhiteSpace(paper.Id) || !usedPaperIds.Add(paper.Id))
            {
                paper.Id = NewUniqueId(usedPaperIds);
            }

            if (paper.Type != PaperTypes.Note && paper.Type != PaperTypes.Todo)
            {
                paper.Type = PaperTypes.Todo;
            }

            paper.BodyProviderId = paper.Type == PaperTypes.Note
                ? NormalizeBodyProviderId(paper.BodyProviderId)
                : PaperBodyProviderIds.Markdown;
            // Plugin state is opaque persisted data. Validate it only when that provider starts;
            // load normalization must never replace recoverable bytes with an empty state.
            paper.BodyCapsuleText ??= "";
            if (paper.BodyCapsuleText.Length > 120)
            {
                paper.BodyCapsuleText = paper.BodyCapsuleText[..120];
            }
            if (string.Equals(
                    paper.BodyProviderId,
                    PaperBodyProviderIds.Markdown,
                    StringComparison.Ordinal))
            {
                paper.BodyCapsuleText = "";
            }

            // Per-paper queue identity. Migration: a capsule with no explicit side inherits the
            // legacy single global anchor, so existing docked capsules keep their current edge /
            // monitor. New papers default to the global side until dragged to a queue.
            var inheritsLegacyQueueAnchor = string.IsNullOrWhiteSpace(paper.CapsuleSide);
            paper.CapsuleSide = inheritsLegacyQueueAnchor
                ? state.DeepCapsuleSide
                : DeepCapsuleSides.Normalize(paper.CapsuleSide);
            var capsuleMonitorDeviceName = inheritsLegacyQueueAnchor && string.IsNullOrWhiteSpace(paper.CapsuleMonitorDeviceName)
                ? (state.DeepCapsuleMonitorDeviceName ?? "")
                : (paper.CapsuleMonitorDeviceName ?? "").Trim();
            paper.CapsuleMonitorDeviceName = WindowWorkAreaHelper.NormalizeQueueMonitorDeviceName(capsuleMonitorDeviceName);
            paper.CapsuleQueueId = EdgeCapsuleQueueIds.Normalize(paper.CapsuleQueueId);
            NormalizeDeepCapsuleExpandedGeometry(paper);

            paper.Title = PaperTitles.CleanCustomTitle(paper.Title);
            paper.X = NormalizeCoordinate(paper.X, 120);
            paper.Y = NormalizeCoordinate(paper.Y, 120);
            if (double.IsNaN(paper.TextZoom) || double.IsInfinity(paper.TextZoom) || paper.TextZoom <= 0)
            {
                paper.TextZoom = 1.0;
            }
            paper.TextZoom = Math.Clamp(Math.Round(paper.TextZoom, 1), 0.5, 1.5);

            paper.Width = NormalizePaperDimension(
                paper.Width,
                paper.Type == PaperTypes.Note ? PaperLayoutDefaults.NoteDefaultWidth : PaperLayoutDefaults.TodoDefaultWidth,
                PaperLayoutDefaults.MinWidth);
            paper.Height = NormalizePaperDimension(
                paper.Height,
                paper.Type == PaperTypes.Note ? PaperLayoutDefaults.NoteDefaultHeight : PaperLayoutDefaults.TodoDefaultHeight,
                PaperLayoutDefaults.MinHeight);

            paper.Items ??= new List<PaperItem>();
            RemoveNullEntriesInPlace(paper.Items);
            paper.Content ??= "";
            if (!state.UseCapsuleMode)
            {
                paper.IsCollapsed = false;
            }

            var usedItemIds = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < paper.Items.Count; i++)
            {
                var item = paper.Items[i];
                if (string.IsNullOrWhiteSpace(item.Id) || !usedItemIds.Add(item.Id))
                {
                    item.Id = NewUniqueId(usedItemIds);
                }

                item.Order = i;
                item.Text ??= "";
                if (item.Done)
                {
                    item.ReminderAt = null;
                    item.ReminderTriggered = false;
                }
                else if (!item.ReminderAt.HasValue)
                {
                    item.ReminderTriggered = false;
                }
            }
        }
    }

    private static string NormalizeBodyProviderId(string? providerId)
    {
        var value = (providerId ?? "").Trim();
        return value.Length is >= 3 and <= 120 &&
            value.All(character =>
                char.IsAsciiLetterOrDigit(character) ||
                character is '.' or '_' or '-')
            ? value
            : PaperBodyProviderIds.Markdown;
    }

    private static void NormalizeLinks(AppState state)
    {
        var paperIds = state.Papers
            .Select(p => p.Id)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var paper in state.Papers)
        {
            foreach (var item in paper.Items)
            {
                var linkedPaperId = item.LinkedPaperId;
                if (string.IsNullOrWhiteSpace(linkedPaperId) ||
                    !paperIds.Contains(linkedPaperId) ||
                    string.Equals(linkedPaperId, paper.Id, StringComparison.Ordinal))
                {
                    item.LinkPath(item.LinkedPath, item.LinkedPathIsDirectory);
                }
                else
                {
                    item.LinkPaper(linkedPaperId);
                }
            }
        }

        if (state.EnableTodoPaperLinks && state.HideLinkedPapersFromCapsules)
        {
            var linkedPaperIds = state.Papers
                .Where(p => p.Type == PaperTypes.Todo)
                .SelectMany(p => p.Items)
                .Select(item => item.LinkedPaperId)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .ToHashSet(StringComparer.Ordinal);

            foreach (var linkedPaper in state.Papers.Where(p => linkedPaperIds.Contains(p.Id)))
            {
                linkedPaper.IsCollapsed = false;
            }
        }
    }

    private static void RemoveNullEntriesInPlace<T>(List<T> items)
        where T : class
    {
        var writeIndex = 0;
        for (var readIndex = 0; readIndex < items.Count; readIndex++)
        {
            var item = items[readIndex];
            if (item == null)
            {
                continue;
            }

            if (writeIndex != readIndex)
            {
                items[writeIndex] = item;
            }

            writeIndex++;
        }

        if (writeIndex < items.Count)
        {
            items.RemoveRange(writeIndex, items.Count - writeIndex);
        }
    }

    private static string NewUniqueId(HashSet<string> usedIds)
    {
        string id;
        do
        {
            id = Guid.NewGuid().ToString("N");
        }
        while (!usedIds.Add(id));

        return id;
    }

    private static double NormalizeCoordinate(double value, double fallback)
    {
        return double.IsNaN(value) || double.IsInfinity(value)
            ? fallback
            : value;
    }

    private static double NormalizePaperDimension(double value, double fallback, double min)
    {
        return double.IsNaN(value) || double.IsInfinity(value) || value < min
            ? fallback
            : value;
    }

    private static void NormalizeDeepCapsuleExpandedGeometry(PaperData paper)
    {
        if (paper.DeepCapsuleExpandedDpiScale is double scale && (!IsFinite(scale) || scale <= 0))
        {
            paper.DeepCapsuleExpandedDpiScale = null;
        }
        if (!paper.DeepCapsuleExpandedX.HasValue ||
            !paper.DeepCapsuleExpandedY.HasValue ||
            !paper.DeepCapsuleExpandedWidth.HasValue ||
            !paper.DeepCapsuleExpandedHeight.HasValue ||
            !IsFinite(paper.DeepCapsuleExpandedX.Value) ||
            !IsFinite(paper.DeepCapsuleExpandedY.Value))
        {
            ClearDeepCapsuleExpandedGeometry(paper);
            return;
        }

        var fallbackWidth = paper.Type == PaperTypes.Note
            ? PaperLayoutDefaults.NoteDefaultWidth
            : PaperLayoutDefaults.TodoDefaultWidth;
        var fallbackHeight = paper.Type == PaperTypes.Note
            ? PaperLayoutDefaults.NoteDefaultHeight
            : PaperLayoutDefaults.TodoDefaultHeight;
        paper.DeepCapsuleExpandedWidth = NormalizePaperDimension(
            paper.DeepCapsuleExpandedWidth.Value,
            fallbackWidth,
            PaperLayoutDefaults.MinWidth);
        paper.DeepCapsuleExpandedHeight = NormalizePaperDimension(
            paper.DeepCapsuleExpandedHeight.Value,
            fallbackHeight,
            PaperLayoutDefaults.MinHeight);
        paper.DeepCapsuleExpandedSide = string.IsNullOrWhiteSpace(paper.DeepCapsuleExpandedSide)
            ? paper.CapsuleSide
            : DeepCapsuleSides.Normalize(paper.DeepCapsuleExpandedSide);
        var monitor = string.IsNullOrWhiteSpace(paper.DeepCapsuleExpandedMonitorDeviceName)
            ? paper.CapsuleMonitorDeviceName
            : paper.DeepCapsuleExpandedMonitorDeviceName.Trim();
        paper.DeepCapsuleExpandedMonitorDeviceName = WindowWorkAreaHelper.NormalizeQueueMonitorDeviceName(monitor);
    }

    private static void ClearDeepCapsuleExpandedGeometry(PaperData paper)
    {
        paper.DeepCapsuleExpandedX = null;
        paper.DeepCapsuleExpandedY = null;
        paper.DeepCapsuleExpandedWidth = null;
        paper.DeepCapsuleExpandedHeight = null;
        paper.DeepCapsuleExpandedDpiScale = null;
        paper.DeepCapsuleExpandedSide = "";
        paper.DeepCapsuleExpandedMonitorDeviceName = "";
    }

    private static bool IsFinite(double value)
        => !double.IsNaN(value) && !double.IsInfinity(value);

    private static Dictionary<string, bool> NormalizeCollapseAllActiveQueues(Dictionary<string, bool> source)
    {
        var normalized = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var (key, value) in source)
        {
            var normalizedKey = NormalizeQueueKey(key);
            if (!normalized.ContainsKey(normalizedKey) || string.Equals(key, normalizedKey, StringComparison.Ordinal))
            {
                normalized[normalizedKey] = value;
            }
        }

        return normalized;
    }

    private static Dictionary<string, double> NormalizeQueueStartTopMargins(Dictionary<string, double> source)
    {
        var normalized = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (key, value) in source)
        {
            var normalizedKey = NormalizeQueueKey(key);
            if (!normalized.ContainsKey(normalizedKey) || string.Equals(key, normalizedKey, StringComparison.Ordinal))
            {
                normalized[normalizedKey] = value;
            }
        }

        return normalized;
    }

    private static string NormalizeQueueKey(string? key)
    {
        EdgeCapsuleQueueIds.TrySplit((key ?? "").Trim(), out var edgeKey, out var id);
        var separator = edgeKey.LastIndexOf('|');
        var monitor = separator >= 0 ? edgeKey[..separator] : "";
        var side = separator >= 0 ? edgeKey[(separator + 1)..] : edgeKey;
        return EdgeCapsuleQueueIds.Compose(QueueKey(monitor, side), id);
    }

    private static string QueueKey(string? monitorDeviceName, string? side)
        => $"{WindowWorkAreaHelper.NormalizeQueueMonitorDeviceName(monitorDeviceName)}|{(side == DeepCapsuleSides.Left ? DeepCapsuleSides.Left : DeepCapsuleSides.Right)}";

}

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using PaperTodo.Plugin;
using Application = System.Windows.Application;

namespace PaperTodo;

public sealed partial class AppController
{
    private sealed record PendingDataReload(
        AppState Before, AppState Next, DataReloadResult Result, PaperOperationContext Origin,
        bool IsMerge = false, long SaveVersion = 0,
        IReadOnlyList<StateMergeConflict>? Conflicts = null,
        JsonObject? ExternalJson = null, string? ObservedDiskJson = null,
        string ConflictPolicy = DataMergeConflictPolicies.Ask,
        bool HadPendingDirty = false);

    // No watcher or background history: reload happens only after an explicit API/MCP request.
    private bool _dataReloadEvaluating;
    private bool _exitAfterDataReload;
    private bool _applyingDataReload;
    private PendingDataReload? _pendingDataReload;
    private DateTimeOffset? _lastDataReloadAt;
    private DataReloadResult? _lastDataReloadResult;

    internal bool IsDataReloading => _workspaceSwitching || _dataReloadEvaluating || _applyingDataReload || _pendingDataReload != null;
    internal bool SuppressDataReloadEditorCommit => _workspaceClosingSurfaces || _applyingDataReload || _pendingDataReload != null;

    internal DataReloadStatus GetDataReloadStatusCore()
    {
        Application.Current.Dispatcher.VerifyAccess();
        return new()
        {
            WorkspaceNumber = WorkspaceNumber,
            DataFileName = Path.GetFileName(_store.FilePath),
            FollowsMainSettings = FollowsMainWorkspaceSettings,
            IsReloading = IsDataReloading,
            LastAttemptAt = _lastDataReloadAt,
            LastResult = _lastDataReloadResult
        };
    }

    internal DataReloadResult ReloadDataCore(PaperOperationContext origin, bool merge = false, string? baselineJson = null)
    {
        Application.Current.Dispatcher.VerifyAccess();
        if (IsExiting) return new() { Outcome = "failed", Error = "PaperTodo is exiting." };
        if (IsDataReloading || Mouse.Captured != null || HasDeepCapsuleReorderDragInProgress())
            return new() { Outcome = "busy" };

        _dataReloadEvaluating = true;
        _lastDataReloadAt = DateTimeOffset.UtcNow;
        try
        {
            // Flush edits into MEMORY, never overwrite the candidate file before reading it.
            // Reentrant saves are suppressed while collecting the current UI snapshot.
            CommitSettingsExternalMarkdownEditor(saveImmediately: false);
            foreach (var window in _windows.Values.ToArray()) window.CommitPendingEditsForDataReload();
            PrepareExternalPaperOperation();
            var conflictPolicy = DataMergeConflictPolicies.Normalize(State.DataMergeConflictPolicy);
            var before = StateStore.CopyForReload(State);
            // Invalid requests must not obsolete an already queued ordinary save or
            // change its failure/retry version. Commit the version only after acceptance.
            var version = Interlocked.Read(ref _saveVersion) + 1;
            var commit = merge
                ? _store.PreviewExternalMerge(State, version, baselineJson)
                : _store.ReloadExternalState(version);
            if (commit.State != null || commit.Result.Outcome == "unchanged")
                Interlocked.Increment(ref _saveVersion);
            // Native HWND transparency is fixed at startup. The first switch into a native
            // material needs restart, like the normal skin setting path.
            var result = commit.State == null ? commit.Result : commit.Result with
            {
                RestartRequired = commit.Result.RestartRequired ||
                    (PaperSkins.UsesNativeBackdrop(commit.State.PaperSkin) &&
                     NativeMicaBackdrop.IsSupported && !UsesNativeMicaWindows)
            };
            _lastDataReloadResult = result;
            if (commit.State == null) return result;

            _saveTimer.Stop();
            _forceSaveTimer.Stop();
            var hadPendingDirty = _hasPendingDirty ||
                _pendingAsyncSaves.Any(save => ReferenceEquals(save.Store, _store));
            _hasPendingDirty = false;
            _pendingDataReload = new(before, commit.State, result, origin,
                merge, version, commit.Conflicts, commit.ExternalJson, commit.ObservedDiskJson,
                conflictPolicy, hadPendingDirty);
            // A plugin can delete its own paper through this call. Return to the caller before
            // tearing down that session/runtime. Send precedes the next input/render/timer turn;
            // shared commands and saves remain gated until the committed model is reconciled.
            Application.Current.Dispatcher.BeginInvoke(new Action(CompletePendingDataReload), DispatcherPriority.Send);
            return result;
        }
        catch (Exception ex)
        {
            var result = new DataReloadResult { Outcome = "failed", Error = ex.GetBaseException().Message };
            _lastDataReloadResult = result;
            return result;
        }
        finally
        {
            _dataReloadEvaluating = false;
            ResumeExitAfterDataReload();
        }
    }

    private void CompletePendingDataReload()
    {
        var pending = _pendingDataReload;
        if (pending == null || _applyingDataReload || IsExiting) return;
        _applyingDataReload = true;
        var suppressDirty = _suppressDirty;
        var storageAccepted = !pending.IsMerge; // ordinary #340 reload is already committed by StateStore.
        _suppressDirty = true;
        _trayRefreshSuppressionDepth++;
        var events = SuppressPaperPluginEventScans();
        try
        {
            if (pending.IsMerge)
            {
                var resolution = ResolveDataMerge(pending);
                ThrowIfDataReloadCancelled(pending);
                var effectiveNext = resolution.State;
                var files = _store.CommitExternalMerge(resolution,
                    pending.ObservedDiskJson ?? throw new InvalidOperationException("Missing data merge source."),
                    pending.SaveVersion);
                var result = pending.Result with
                {
                    Outcome = pending.Conflicts is { Count: > 0 } ? "conflict" : "applied",
                    Applied = true, ConflictFile = files.ConflictFile,
                    ConflictDiffFile = files.ConflictDiffFile,
                    RestartRequired = !string.Equals(pending.Before.UiLanguage, effectiveNext.UiLanguage,
                        StringComparison.Ordinal) ||
                        (PaperSkins.UsesNativeBackdrop(effectiveNext.PaperSkin) &&
                         NativeMicaBackdrop.IsSupported && !UsesNativeMicaWindows)
                };
                pending = pending with { Next = effectiveNext, Result = result };
                _lastDataReloadResult = result;
                storageAccepted = true;
                NotifyVerifiedWorkspaceRecoveries();
            }
            pending = pending with { Next = PrepareAcceptedWorkspaceReload(pending.Next) };
            _paperSurfaceRestoreGeneration++;
            _startupShellPrewarmGeneration++;
            var oldPapers = pending.Before.Papers.ToDictionary(p => p.Id, StringComparer.Ordinal);
            var nextPapers = pending.Next.Papers.ToDictionary(p => p.Id, StringComparer.Ordinal);
            // Return borrowed visuals before installing an externally requested collapse.
            // The accepted disk/merge state must not be replaced by stale editor content.
            var externallyCollapsedEditorIds = _expandedEditors
                .Select(editor => editor.CurrentPaperId)
                .OfType<string>()
                .Where(id => nextPapers.TryGetValue(id, out var next) && next.IsCollapsed)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var id in externallyCollapsedEditorIds)
                CloseExpandedEditorForPaper(id);

            foreach (var pair in _windows.ToArray())
            {
                if (!nextPapers.TryGetValue(pair.Key, out var next) ||
                    (oldPapers.TryGetValue(pair.Key, out var old) &&
                     (old.Type != next.Type || old.BodyProviderId != next.BodyProviderId)))
                {
                    // Close against the OLD model/provider, before installing the new snapshot.
                    // The explicitly accepted disk model supersedes any pending editor values.
                    TryExitCleanup(pair.Value.CloseForReal);
                    _windows.Remove(pair.Key);
                }
                else if (oldPapers.TryGetValue(pair.Key, out var oldPaper) &&
                         (oldPaper.CapsuleSide != next.CapsuleSide ||
                          oldPaper.CapsuleMonitorDeviceName != next.CapsuleMonitorDeviceName))
                    pair.Value.PrepareForCapsulePresentationModeChange();
            }

            ApplyAcceptedDataReload(pending.Next);
            foreach (var paper in State.Papers)
            {
                if (_windows.TryGetValue(paper.Id, out var window) && oldPapers.TryGetValue(paper.Id, out var old))
                {
                    window.ApplyReloadedPaper(old);
                    if (!StateReloadModels.Equivalent(old.Items, paper.Items)) PrunePluginTodoActionsForPaper(paper.Id);
                    if (!paper.IsVisible && old.IsVisible) HidePaper(paper);
                    else if (paper.IsVisible &&
                             (!old.IsVisible || externallyCollapsedEditorIds.Contains(paper.Id)))
                        ShowPaper(paper, activate: false);
                }
                else if (paper.IsVisible) ShowPaper(paper, activate: false);
            }
            if (StateReloadModels.SettingsChanged(pending.Before, State)) RefreshReloadedSettings(pending.Before);
            foreach (var id in oldPapers.Keys.Except(nextPapers.Keys, StringComparer.Ordinal))
                NotifyPaperRemoved(id);
            TryFlushPendingPluginPaperStateDeletes();
            ReconcilePluginRuntimes();
            RefreshTodoReminderSchedule();
            ArrangeDeepCapsules(animate: false);
            foreach (var paper in State.Papers)
                if (!oldPapers.TryGetValue(paper.Id, out var old) || old.Title != paper.Title ||
                    old.Content != paper.Content || old.BodyHeaderText != paper.BodyHeaderText)
                    RefreshTodoRowsForLinkedPaper(paper.Id);
            Interlocked.Increment(ref _stateRevision);
            NotifyPluginEventMutationStampChanged();
        }
        catch (Exception ex)
        {
            // The external file has been accepted. Reconciliation failed; report this without
            // claiming a rollback or triggering a second import.
            if (storageAccepted && !IsExiting)
            {
                ApplyAcceptedDataReload(pending.Next);
                _lastDataReloadResult = pending.Result with
                {
                    Outcome = "failed", Applied = true,
                    Error = "Data was committed, but a display refresh failed: " + ex.GetBaseException().Message
                };
            }
            else
            {
                // The original running objects are still untouched. In particular, never
                // install a stale merged candidate when the external file changed mid-dialog.
                _lastDataReloadResult = pending.Result with
                {
                    Outcome = ex is ExternalDocumentChangedException ? "busy" : "failed",
                    Applied = storageAccepted, Error = ex.GetBaseException().Message
                };
            }
        }
        finally
        {
            _trayRefreshSuppressionDepth--;
            _suppressDirty = suppressDirty;
            _pendingDataReload = null;
            _applyingDataReload = false;
            events.Dispose();
            ResumeExitAfterDataReload();
        }
        if (IsExiting) return;
        if (!storageAccepted)
        {
            if (pending.HadPendingDirty) MarkDirty();
            return;
        }
        RefreshTrayMenu();
        PublishExternalPaperOperation(pending.Origin);
        // Existing UI rules may normalize a placeholder or geometry. Save those actual runtime
        // adjustments through the normal versioned writer, not a second persistence path.
        if (!StateReloadModels.Equivalent(State, pending.Next)) MarkDirty();
    }

    private void ApplyAcceptedDataReload(AppState next)
    {
        StateReloadModels.Apply(State, next);
        // The accepted document and new conflict archives can reference IDs that
        // were available for reuse when this image store was opened.
        ProtectWorkspaceImageReferences(_workspace, _imageStore, refreshAfterDataReload: true);
    }

    private void RefreshReloadedSettings(AppState before) =>
        RefreshReloadedSettings(before.UsePersistentPowerShellProcess, before.PreferPowerShell7);

    private void RefreshReloadedSettings(bool previousPersistentPowerShell, bool previousPreferPowerShell7)
    {
        PublishSettingEffects(SettingEffects.Compress);
        ConfigureSettingsTypography();
        ApplyGeneralSettingsAfterRestore();
        foreach (var window in _windows.Values.ToArray())
        {
            window.UpdateImageReferenceTextMode();
            window.UpdateMarkdownEditAnimation();
            window.UpdateTodoVisualSize();
        }
        RefreshTypography();
        RefreshPaperBackgroundSurfaces();
        RefreshThemeSurfaces();
        SkinBorder.RefreshLoadedCapsuleOutlines();
        InitializeGlobalHotkeys();
        RefreshPluginShortcuts();
        RefreshFullscreenAvoidanceRuntime();
        RefreshExperimentalWindowRuntime();
        RefreshEdgeCapsuleHoverIntentRuntime();
        RefreshExperimentalOpacitySurfaces(animate: false);
        RefreshExperimentalFocusPresentationSurfaces();
        TelemetryService.SetEnabled(State.TelemetryEnabled);
        if (previousPersistentPowerShell != State.UsePersistentPowerShellProcess ||
            previousPreferPowerShell7 != State.PreferPowerShell7)
        {
            ScriptExecutionService.StopPersistentScriptProcesses();
            ScriptExecutionService.EnsurePersistentScriptProcessForSettings(State);
        }
        // Delay host transport changes until the originating request has returned.
        Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!IsExiting && !_workspaceSwitching) RefreshMcpRuntime();
        }), DispatcherPriority.ContextIdle);
    }

    /// <summary>Test seam for user choices; null uses the real #349 dialogs.</summary>
    internal static Func<Window?, ConflictBucket, object?>? ConflictDialogDriver;

    private StateMergeResolution ResolveDataMerge(PendingDataReload pending) =>
        StateMergeResolution.Resolve(pending.Next, pending.Conflicts, pending.ExternalJson,
            pending.ConflictPolicy, bucket =>
            {
                ThrowIfDataReloadCancelled(pending);
                var choice = AskDataMergeConflict(bucket);
                ThrowIfDataReloadCancelled(pending);
                return choice;
            });

    private void ThrowIfDataReloadCancelled(PendingDataReload pending)
    {
        if (IsExiting || !ReferenceEquals(_pendingDataReload, pending))
            throw new OperationCanceledException("Data import was cancelled because PaperTodo is stopping.");
        _store.WriteLifetime.ThrowIfStopped();
    }

    private ConflictChoice AskDataMergeConflict(ConflictBucket bucket)
    {
        var owner = _windows.Values.FirstOrDefault(w =>
            w.IsVisible && PresentationSource.FromVisual(w) is HwndSource);
        var driven = ConflictDialogDriver?.Invoke(owner, bucket);
        if (bucket is PaperBucket paper)
        {
            var result = driven is PaperConflictChoice choice
                ? choice : DataReloadPaperConflictDialog.Show(owner, paper);
            return result == PaperConflictChoice.KeepExternal ? ConflictChoice.KeepExternal : ConflictChoice.KeepMemory;
        }
        var conflict = bucket switch
        {
            OrderBucket order => order.Conflict,
            SingleLeafBucket leaf => leaf.Conflict,
            _ => throw new InvalidOperationException("Unknown conflict group.")
        };
        return driven is ConflictChoice selected ? selected : DataReloadConflictDialog.Show(owner, conflict);
    }

    private bool FinishDataReloadBeforeExit()
    {
        if (!IsDataReloading) return true;
        // A modal review or asynchronous workspace handoff may take arbitrarily long.
        // Record intent once; do not keep posting Exit and busy-spin the dispatcher.
        _exitAfterDataReload = true;
        return false;
    }

    private void ResumeExitAfterDataReload()
    {
        if (!_exitAfterDataReload || IsDataReloading || IsExiting) return;
        _exitAfterDataReload = false;
        Application.Current.Dispatcher.BeginInvoke(new Action(Exit), DispatcherPriority.Background);
    }
}


using System;
using System.Collections.Generic;
using System.Linq;

namespace PaperTodo;

public sealed partial class AppController
{
    private HashSet<string>? _visibilityShortcutVisibleLinkedPaperIds;
    private bool _executingVisibilityShortcutCommand;

    private void ExecuteGlobalShortcutCommand(GlobalShortcutDefinition definition)
    {
        if (definition.Id == GlobalShortcutCatalog.Workbench)
        {
            ToggleWorkbench();
            return;
        }
        var commandKind = definition.StartupCommandKind;
        if (commandKind == StartupCommandKind.NewNote && State.FocusNewNoteFromShortcut)
        {
            RefreshTopmostForForegroundWindow(forceGlobalScan: true);
            if (CreatePaper(PaperTypes.Note) is { } note)
            {
                // The workbench creates the borrowed editor during its model refresh.
                if (_workbenchWindow is { IsSuspended: false } workbench)
                    workbench.QueueModelRefresh(note.Id, focusEditor: true);
                else if (_windows.TryGetValue(note.Id, out var window))
                    window.FocusNewNoteFromShortcut();
            }
            return;
        }
        if (commandKind is not (
                StartupCommandKind.Show or
                StartupCommandKind.Hide or
                StartupCommandKind.Toggle))
        {
            ExecuteStartupCommand(new StartupCommand(commandKind));
            return;
        }

        ExecuteVisibilityShortcut(commandKind);
    }

    private void ExecuteVisibilityShortcut(StartupCommandKind commandKind)
    {
        var effectiveKind = commandKind;
        if (commandKind == StartupCommandKind.Toggle)
        {
            effectiveKind = State.Papers.Any(IsPaperShown)
                ? StartupCommandKind.Hide
                : StartupCommandKind.Show;
        }

        _executingVisibilityShortcutCommand = true;
        try
        {
            switch (effectiveKind)
            {
                case StartupCommandKind.Hide:
                    CaptureVisibilityShortcutRestoreSnapshot();
                    HideAllPapers();
                    break;
                case StartupCommandKind.Show:
                    ShowAllPapersForVisibilityShortcut();
                    break;
            }
        }
        finally
        {
            _executingVisibilityShortcutCommand = false;
            if (effectiveKind == StartupCommandKind.Show)
            {
                ClearVisibilityShortcutRestoreSnapshot();
            }
        }
    }

    private bool IsLinkedPaperProtectedFromVisibilityShortcutRestore(PaperData paper)
    {
        return State.EnableTodoPaperLinks &&
            State.HideLinkedPapersFromCapsules &&
            IsPaperLinkedToAnyTodo(paper);
    }

    private void CaptureVisibilityShortcutRestoreSnapshot()
    {
        if (!State.PreserveLinkedPaperHiddenStateInVisibilityShortcuts)
        {
            ClearVisibilityShortcutRestoreSnapshot();
            return;
        }

        // A repeated Hide belongs to the same hide/show cycle. Keep the first snapshot so a
        // second shortcut press while everything is already hidden cannot replace the original
        // visible linked-paper set with an empty one.
        if (_visibilityShortcutVisibleLinkedPaperIds != null)
        {
            return;
        }

        _visibilityShortcutVisibleLinkedPaperIds = State.Papers
            .Where(paper =>
                IsLinkedPaperProtectedFromVisibilityShortcutRestore(paper) &&
                IsPaperShown(paper))
            .Select(paper => paper.Id)
            .ToHashSet(StringComparer.Ordinal);
    }

    private void ShowAllPapersForVisibilityShortcut()
    {
        if (!State.PreserveLinkedPaperHiddenStateInVisibilityShortcuts ||
            !State.EnableTodoPaperLinks ||
            !State.HideLinkedPapersFromCapsules ||
            _visibilityShortcutVisibleLinkedPaperIds == null)
        {
            ShowAllPapers();
            return;
        }

        // A shortcut hide records only the linked papers that were actually visible. Papers that
        // were already hidden stay hidden, while ordinary papers retain Show All's existing semantics.
        var linkedPapersToRestore = _visibilityShortcutVisibleLinkedPaperIds;
        var papersToShow = State.Papers
            .Where(paper =>
                !IsLinkedPaperProtectedFromVisibilityShortcutRestore(paper) ||
                linkedPapersToRestore.Contains(paper.Id))
            .ToList();

        ShowPapersBatch(papersToShow);
    }

    private void InvalidateVisibilityShortcutSnapshotForExternalCommand()
    {
        if (!_executingVisibilityShortcutCommand)
        {
            ClearVisibilityShortcutRestoreSnapshot();
        }
    }

    private void ClearVisibilityShortcutRestoreSnapshot()
    {
        _visibilityShortcutVisibleLinkedPaperIds = null;
    }

    private void TogglePreserveLinkedPaperHiddenStateInVisibilityShortcuts() =>
        SetSettingFromUi("shortcuts.preserve_linked_hidden", !State.PreserveLinkedPaperHiddenStateInVisibilityShortcuts);

}

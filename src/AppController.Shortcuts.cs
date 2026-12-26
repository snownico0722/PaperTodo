using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Application = System.Windows.Application;

namespace PaperTodo;

public sealed partial class AppController
{
    private enum ShortcutUiStatus
    {
        Disabled,
        Unassigned,
        Registered,
        Duplicate,
        SystemOccupied,
        RegistrationFailed
    }

    private GlobalHotkeyManager? _globalHotkeys;
    private Dictionary<string, string>? _shortcutDraft;
    private Dictionary<string, bool>? _shortcutEnabledDraft;
    private string? _shortcutRecordingCommandId;
    private readonly HashSet<string> _shortcutDuplicateIds = new(StringComparer.Ordinal);
    private string? _shortcutApplyFailureId;
    private GlobalShortcutRegistrationFailure _shortcutApplyFailure;
    private ShortcutUiStatus? _shortcutApplyFailureStatus;

    private void InitializeGlobalHotkeys()
    {
        DisposeGlobalHotkeys();
        State.GlobalHotkeys = GlobalShortcutCatalog.NormalizeBindings(State.GlobalHotkeys);
        State.GlobalHotkeyEnabled = GlobalShortcutCatalog.NormalizeEnabled(State.GlobalHotkeyEnabled);

        var manager = new GlobalHotkeyManager();
        manager.Invoked += OnGlobalHotkeyInvoked;
        _globalHotkeys = manager;

        var enabledCommandIds = GlobalShortcutCatalog.ExecutableIds
            .Where(id => State.GlobalHotkeyEnabled.GetValueOrDefault(id))
            .ToArray();
        ClearShortcutApplyFailure();
        if (!manager.TryApply(
                State.GlobalHotkeys,
                enabledCommandIds,
                State.DistinguishNumpadShortcutDigits,
                out _shortcutApplyFailureId,
                out _shortcutApplyFailure))
        {
            _shortcutApplyFailureStatus = FailureStatus(_shortcutApplyFailure);
            return;
        }

        _shortcutApplyFailureId = null;
        _shortcutApplyFailure = GlobalShortcutRegistrationFailure.None;
        _shortcutApplyFailureStatus = null;
    }

    private void DisposeGlobalHotkeys()
    {
        CancelEdgeShortcut();
        if (_globalHotkeys == null)
        {
            return;
        }

        _globalHotkeys.Invoked -= OnGlobalHotkeyInvoked;
        _globalHotkeys.Dispose();
        _globalHotkeys = null;
    }

    private void OnGlobalHotkeyInvoked(string commandId, ShortcutGesture gesture)
    {
        var definition = GlobalShortcutCatalog.Find(commandId);
        if (definition?.IsExecutable != true || IsExiting)
        {
            return;
        }

        if (TryRecordRegisteredGlobalHotkey(gesture))
        {
            return;
        }
        if (definition.IsEdgeCapsule && HasDeepCapsuleReorderDragInProgress())
        {
            return;
        }

        var manager = _globalHotkeys;
        var pressedAt = Environment.TickCount64;
        _ = Application.Current.Dispatcher.InvokeAsync(() =>
        {
            if (IsExiting || manager != _globalHotkeys) return;
            if (definition.ExperimentalKind != ExperimentalShortcutKind.None)
            {
                ExecuteExperimentalShortcut(definition);
                return;
            }

            if (definition.IsEdgeCapsule)
            {
                HandleEdgeShortcut(definition, gesture, pressedAt);
                return;
            }

            ExecuteGlobalShortcutCommand(definition);
        }, DispatcherPriority.Input);
    }

    private bool TryRecordRegisteredGlobalHotkey(ShortcutGesture gesture)
    {
        if (!SupportsShortcutRecording(_settingsPage) ||
            _shortcutRecordingCommandId is not { Length: > 0 } recordingCommandId)
        {
            return false;
        }

        if (!TrySetRecordedShortcutDraft(recordingCommandId, gesture))
        {
            return true;
        }

        _shortcutRecordingCommandId = null;
        ApplyShortcutDraft(recordingCommandId);
        return true;
    }

    private void EnsureShortcutDraft()
    {
        _shortcutDraft ??= new Dictionary<string, string>(
            GlobalShortcutCatalog.NormalizeBindings(State.GlobalHotkeys),
            StringComparer.Ordinal);
        _shortcutEnabledDraft ??= new Dictionary<string, bool>(
            GlobalShortcutCatalog.NormalizeEnabled(State.GlobalHotkeyEnabled),
            StringComparer.Ordinal);
        RefreshShortcutDuplicateIds();
    }

    private bool TrySetRecordedShortcutDraft(string commandId, ShortcutGesture gesture)
    {
        var definition = GlobalShortcutCatalog.Find(commandId);
        if (definition == null)
        {
            return false;
        }

        EnsureShortcutDraft();
        if (definition.IsEdgeCapsule)
        {
            if (!ShortcutGesture.HasEdgePrefixModifiers(gesture.Modifiers) ||
                ShortcutGesture.IsModifierKey(gesture.Key) ||
                gesture.Key == Key.None)
            {
                return false;
            }

            GlobalShortcutCatalog.SetEdgeSequence(_shortcutDraft!, definition.Group, gesture.Modifiers,
                GlobalShortcutCatalog.DigitSource(_shortcutDraft!, definition.Group));
            SetEdgeShortcutEnabledDraft(definition.Group, enabled: true);
        }
        else
        {
            _shortcutDraft![commandId] = gesture.ToStorageString();
            if (definition.Group != GlobalShortcutGroup.Labs)
            {
                _shortcutEnabledDraft![commandId] = true;
            }
        }

        return true;
    }

    private void SetEdgeShortcutEnabledDraft(GlobalShortcutGroup group, bool enabled)
    {
        foreach (var definition in GlobalShortcutCatalog.DefinitionsInGroup(group))
        {
            _shortcutEnabledDraft![definition.Id] = enabled;
        }
    }

    private void ResetShortcutDraftToSavedState()
    {
        _shortcutDraft = new Dictionary<string, string>(
            GlobalShortcutCatalog.NormalizeBindings(State.GlobalHotkeys),
            StringComparer.Ordinal);
        _shortcutEnabledDraft = new Dictionary<string, bool>(
            GlobalShortcutCatalog.NormalizeEnabled(State.GlobalHotkeyEnabled),
            StringComparer.Ordinal);
        RefreshShortcutDuplicateIds();
    }

    private void ClearShortcutApplyFailure()
    {
        _shortcutApplyFailureId = null;
        _shortcutApplyFailure = GlobalShortcutRegistrationFailure.None;
        _shortcutApplyFailureStatus = null;
    }

    private void RefreshShortcutSettingsUi()
    {
        if (_settingsPage == SettingsPage.Labs)
        {
            RefreshSettingsRegions("labs.passive");
            return;
        }

        RefreshSettingsWindowContent();
    }

    private static ShortcutUiStatus? FailureStatus(
        GlobalShortcutRegistrationFailure failure) => failure switch
    {
        GlobalShortcutRegistrationFailure.Conflict => ShortcutUiStatus.Duplicate,
        GlobalShortcutRegistrationFailure.SystemOccupied => ShortcutUiStatus.SystemOccupied,
        _ => null
    };

    private void RollbackShortcutDraftAfterFailure(
        string? failedCommandId,
        GlobalShortcutRegistrationFailure registrationFailure,
        ShortcutUiStatus? status = null)
    {
        ResetShortcutDraftToSavedState();
        _shortcutApplyFailureId = failedCommandId;
        _shortcutApplyFailure = registrationFailure;
        _shortcutApplyFailureStatus = status ?? FailureStatus(registrationFailure);
        RefreshShortcutSettingsUi();
    }

    private void DiscardShortcutDraft()
    {
        _shortcutDraft = null;
        _shortcutEnabledDraft = null;
        _shortcutRecordingCommandId = null;
        _shortcutDuplicateIds.Clear();
        ClearShortcutApplyFailure();
    }

    private static Key ResolveShortcutEventKey(KeyEventArgs e)
    {
        return e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key
        };
    }

    private void OnSettingsWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!SupportsShortcutRecording(_settingsPage) ||
            string.IsNullOrEmpty(_shortcutRecordingCommandId))
        {
            return;
        }

        var commandId = _shortcutRecordingCommandId;
        var key = ResolveShortcutEventKey(e);
        e.Handled = true;

        if (key == Key.Escape)
        {
            _shortcutRecordingCommandId = null;
            RefreshShortcutSettingsUi();
            return;
        }

        if ((key == Key.Back || key == Key.Delete) && Keyboard.Modifiers == ModifierKeys.None)
        {
            return;
        }

        if (ShortcutGesture.IsModifierKey(key))
        {
            return;
        }

        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.None || key == Key.None)
        {
            return;
        }

        var gesture = new ShortcutGesture(key, modifiers);
        if (!TrySetRecordedShortcutDraft(commandId, gesture))
        {
            return;
        }

        _shortcutRecordingCommandId = null;
        ApplyShortcutDraft(commandId);
    }

    private void OnSettingsWindowPreviewKeyUp(object sender, KeyEventArgs e)
    {
        if (!SupportsShortcutRecording(_settingsPage) ||
            _shortcutRecordingCommandId is not { Length: > 0 } commandId ||
            GlobalShortcutCatalog.Find(commandId) is not { IsEdgeCapsule: true } definition)
        {
            return;
        }

        var key = ResolveShortcutEventKey(e);
        var releasedModifier = key switch
        {
            Key.LeftCtrl or Key.RightCtrl => ModifierKeys.Control,
            Key.LeftAlt or Key.RightAlt => ModifierKeys.Alt,
            Key.LeftShift or Key.RightShift => ModifierKeys.Shift,
            Key.LWin or Key.RWin => ModifierKeys.Windows,
            _ => ModifierKeys.None
        };
        if (releasedModifier == ModifierKeys.None)
        {
            return;
        }

        e.Handled = true;
        var modifiers = Keyboard.Modifiers | releasedModifier;
        var gesture = ShortcutGesture.ForEdgeOrdinal(modifiers, definition.EdgeOrdinal);
        if (!TrySetRecordedShortcutDraft(commandId, gesture))
        {
            return;
        }

        _shortcutRecordingCommandId = null;
        ApplyShortcutDraft(commandId);
    }

    private UIElement BuildShortcutSettingsPage()
    {
        EnsureShortcutDraft();

        var root = new DockPanel
        {
            LastChildFill = true
        };

        var actions = new Grid
        {
            Margin = new Thickness(0, 14, 2, 4)
        };
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var resetAll = SettingsTextButton(Strings.Get("SettingsRestorePageDefaults"));
        resetAll.MinWidth = 108;
        resetAll.Padding = new Thickness(18, 0, 18, 0);
        resetAll.Click += (_, _) => RestoreShortcutSettingsPageDefaults();
        Grid.SetColumn(resetAll, 1);
        actions.Children.Add(resetAll);

        DockPanel.SetDock(actions, Dock.Bottom);
        root.Children.Add(actions);

        var groups = new StackPanel();
        var edge = BuildShortcutSection(groups, edge: true);
        foreach (var group in GlobalShortcutCatalog.EdgeGroups)
            edge.Children.Add(BuildShortcutRow(GlobalShortcutCatalog.EdgeSequenceUiDefinition(group)));

        var options = new WrapPanel { Margin = new Thickness(10, 2, 10, 6) };
        var cursor = WrapWithHint(SettingsToggle(Strings.Get("SettingsOpenEdgeCapsuleShortcutAtCursor"),
            State.OpenEdgeCapsuleShortcutAtCursor, ToggleOpenEdgeCapsuleShortcutAtCursor),
            "TipOpenEdgeCapsuleShortcutAtCursor");
        options.Children.Add(new Border { Child = cursor, Margin = new Thickness(0, 0, 20, 0) });
        options.Children.Add(WrapWithHint(SettingsToggle(Strings.Get("ShortcutHoldToPreview"),
            State.HoldEdgeShortcutToPreview,
            () => SetSettingFromUi("shortcuts.hold_to_preview", !State.HoldEdgeShortcutToPreview)),
            "TipShortcutHoldToPreview"));
        edge.Children.Add(options);

        var general = BuildShortcutSection(groups, edge: false);
        foreach (var id in new[] { GlobalShortcutCatalog.NewNote, GlobalShortcutCatalog.NewTodo,
                     GlobalShortcutCatalog.Toggle, GlobalShortcutCatalog.Show, GlobalShortcutCatalog.Hide, GlobalShortcutCatalog.Exit })
        {
            general.Children.Add(BuildShortcutRow(GlobalShortcutCatalog.Find(id)!));
            if (id == GlobalShortcutCatalog.Hide)
            {
                var preserve = SettingsToggle(Strings.Get("ShortcutPreserveLinkedPaperHiddenState"),
                    State.PreserveLinkedPaperHiddenStateInVisibilityShortcuts,
                    TogglePreserveLinkedPaperHiddenStateInVisibilityShortcuts);
                general.Children.Add(new Border
                {
                    Margin = new Thickness(12, 0, 10, 5), HorizontalAlignment = HorizontalAlignment.Left,
                    Child = WrapWithHint(preserve, "TipShortcutPreserveLinkedPaperHiddenState")
                });
            }
        }
        general.Children.Add(new Border
        {
            Margin = new Thickness(10, 2, 10, 6), HorizontalAlignment = HorizontalAlignment.Left,
            Child = WrapWithHint(SettingsToggle(Strings.Get("SettingsDistinguishNumpadShortcutDigits"),
                State.DistinguishNumpadShortcutDigits, ToggleDistinguishNumpadShortcutDigits),
                "TipSettingsDistinguishNumpadShortcutDigits")
        });
        root.Children.Add(groups);
        return root;
    }

    private void RestoreShortcutSettingsPageDefaults()
    {
        EnsureShortcutDraft();
        foreach (var definition in GlobalShortcutCatalog.Definitions
                     .Where(item => item.Group != GlobalShortcutGroup.Labs))
        {
            _shortcutDraft![definition.Id] = definition.DefaultGesture;
            _shortcutEnabledDraft![definition.Id] = definition.DefaultEnabled;
        }

        foreach (var group in GlobalShortcutCatalog.EdgeGroups)
        {
            var first = GlobalShortcutCatalog.EdgeSequenceUiDefinition(group);
            ShortcutGesture.TryParse(first.DefaultGesture, out var prefix);
            GlobalShortcutCatalog.SetEdgeSequence(_shortcutDraft!, group, prefix.Modifiers, EdgeDigitSource.Both);
        }
        var previousFocus = State.FocusNewNoteFromShortcut;
        var previousHold = State.HoldEdgeShortcutToPreview;
        var previousOpenAtCursor = State.OpenEdgeCapsuleShortcutAtCursor;
        var previousDistinguishNumpad = State.DistinguishNumpadShortcutDigits;
        var previousPreserveLinkedHidden =
            State.PreserveLinkedPaperHiddenStateInVisibilityShortcuts;
        var previousVisibilitySnapshot = _visibilityShortcutVisibleLinkedPaperIds == null
            ? null
            : new HashSet<string>(
                _visibilityShortcutVisibleLinkedPaperIds,
                StringComparer.Ordinal);

        // Plugin digit aliases share the same OS registration space. Release them before changing
        // the digit mode so built-in defaults are applied atomically against the desired mode.
        SuspendPluginShortcutRegistrations();
        State.FocusNewNoteFromShortcut = true;
        State.HoldEdgeShortcutToPreview = false;
        State.OpenEdgeCapsuleShortcutAtCursor = true;
        State.DistinguishNumpadShortcutDigits = false;
        State.PreserveLinkedPaperHiddenStateInVisibilityShortcuts = true;
        ClearVisibilityShortcutRestoreSnapshot();
        _shortcutRecordingCommandId = null;
        ApplyShortcutDraft();

        if (_shortcutApplyFailure == GlobalShortcutRegistrationFailure.None &&
            !_shortcutApplyFailureStatus.HasValue)
        {
            RefreshPluginShortcuts();
            return;
        }

        State.FocusNewNoteFromShortcut = previousFocus;
        State.HoldEdgeShortcutToPreview = previousHold;
        State.OpenEdgeCapsuleShortcutAtCursor = previousOpenAtCursor;
        State.DistinguishNumpadShortcutDigits = previousDistinguishNumpad;
        State.PreserveLinkedPaperHiddenStateInVisibilityShortcuts =
            previousPreserveLinkedHidden;
        _visibilityShortcutVisibleLinkedPaperIds = previousVisibilitySnapshot;
        RefreshPluginShortcuts();
        RefreshShortcutSettingsUi();
    }

    private static bool SupportsShortcutRecording(SettingsPage page)
    {
        return page is SettingsPage.Shortcuts or SettingsPage.Labs;
    }

    private UIElement BuildLabsShortcutSetting(
        GlobalShortcutDefinition definition,
        string tipKey)
    {
        EnsureShortcutDraft();

        var card = new Border
        {
            Background = Brushes.Transparent,
            Padding = new Thickness(0, 3, 0, 5),
            Margin = new Thickness(0, 1, 0, 3)
        };
        var content = new StackPanel();
        var enabled = _shortcutEnabledDraft!.GetValueOrDefault(definition.Id);
        content.Children.Add(WrapWithHint(
            SettingsToggle(
                Strings.Get(definition.LabelKey),
                enabled,
                () => SetShortcutEnabledImmediately(definition, !enabled)),
            tipKey));

        var shortcutRow = new Grid
        {
            Margin = new Thickness(0, 7, 0, 0)
        };
        shortcutRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        shortcutRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        shortcutRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new TextBlock
        {
            Text = Strings.Get("LabsShortcut"),
            Foreground = TrayWeakTextBrush,
            FontSize = AppTypography.Scale(11.5),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 10, 0)
        };
        Grid.SetColumn(label, 0);
        shortcutRow.Children.Add(label);

        var isRecording = _shortcutRecordingCommandId == definition.Id;
        var keyButton = SettingsTextButton(isRecording
            ? Strings.Get("ShortcutRecording")
            : DisplayShortcut(_shortcutDraft![definition.Id]));
        keyButton.MinWidth = 150;
        keyButton.HorizontalAlignment = HorizontalAlignment.Left;
        keyButton.Focusable = true;
        keyButton.Click += (_, _) =>
        {
            _shortcutRecordingCommandId = definition.Id;
            ClearShortcutApplyFailure();
            RefreshShortcutSettingsUi();
            FocusShortcutRecorder();
        };
        Grid.SetColumn(keyButton, 1);
        shortcutRow.Children.Add(keyButton);

        var status = ShortcutStatusFor(definition);
        var statusText = new TextBlock
        {
            Text = Strings.Get(StatusResourceKey(status)),
            Foreground = StatusBrush(status),
            FontSize = AppTypography.Scale(11.5),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 2, 0)
        };
        Grid.SetColumn(statusText, 2);
        shortcutRow.Children.Add(statusText);

        content.Children.Add(shortcutRow);
        card.Child = content;
        return card;
    }

    private void ToggleOpenEdgeCapsuleShortcutAtCursor() =>
        SetSettingFromUi("shortcuts.open_edge_at_cursor", !State.OpenEdgeCapsuleShortcutAtCursor);

    private void ToggleDistinguishNumpadShortcutDigits() =>
        SetSettingFromUi("shortcuts.distinguish_numpad", !State.DistinguishNumpadShortcutDigits);

    private void ShowNumpadShortcutModeConflict()
    {
        if (_settingsWindow != null)
        {
            PaperNoticeDialog.Show(
                _settingsWindow,
                Strings.Get("ShortcutNumpadModeConflictTitle"),
                Strings.Get("ShortcutNumpadModeConflictMessage"));
        }
    }

    private void FocusShortcutRecorder()
    {
        if (_settingsWindow == null)
        {
            return;
        }

        _ = _settingsWindow.Dispatcher.InvokeAsync(() =>
        {
            _settingsWindow.Activate();
            _settingsWindow.Focus();
            Keyboard.Focus(_settingsWindow);
        }, DispatcherPriority.Input);
    }

    private static Grid ShortcutRowGrid()
    {
        var grid = new Grid { Margin = new Thickness(10, 0, 8, 0), MinHeight = 36 };
        foreach (var width in new[] { new GridLength(1, GridUnitType.Star), new GridLength(181),
                     new GridLength(133), new GridLength(48), new GridLength(56) })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        return grid;
    }

    private StackPanel BuildShortcutSection(StackPanel parent, bool edge)
    {
        var rows = new StackPanel();
        parent.Children.Add(new Border
        {
            BorderBrush = TrayBorderBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7),
            Margin = new Thickness(0, edge ? 0 : 12, 0, 0), Child = rows
        });
        var header = ShortcutRowGrid();
        header.MinHeight = 31;
        var labels = new[] { edge ? "ShortcutGroupEdgeSequences" : "ShortcutGroupGeneral",
            "ShortcutKeyHeader", edge ? "ShortcutDigitSource" : "ShortcutOptions",
            "ShortcutEnabledHeader", "ShortcutAction" };
        for (var i = 0; i < labels.Length; ++i)
        {
            var label = new TextBlock
            {
                Text = Strings.Get(labels[i]), Foreground = i == 0 ? TrayTextBrush : TrayWeakTextBrush,
                FontSize = AppTypography.Scale(i == 0 ? 13 : 11.5), FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap,
                HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Center
            };
            if (i == 0)
            {
                header.Children.Add(WrapWithHint(label, labels[i] + "Tip"));
                continue;
            }
            Grid.SetColumn(label, i);
            header.Children.Add(label);
        }
        rows.Children.Add(new Border { Background = TrayHoverBrush, CornerRadius = new CornerRadius(6, 6, 0, 0), Child = header });
        return rows;
    }

    private UIElement BuildShortcutRow(GlobalShortcutDefinition definition)
    {
        var grid = ShortcutRowGrid();
        var edge = definition.IsEdgeCapsule;
        var id = definition.Id;
        var binding = _shortcutDraft![id];
        var enabled = _shortcutEnabledDraft![id];
        var status = ShortcutStatusFor(definition);
        var name = new TextBlock
        {
            Text = Strings.Get(definition.LabelKey), Foreground = TrayTextBrush, FontSize = AppTypography.Scale(12.5),
            VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 4, 2)
        };
        if (edge)
            name.ToolTip = Strings.Get(definition.IsPreview ? "ShortcutPreviewTip" :
                definition.Group == GlobalShortcutGroup.EdgeLeft ? "ShortcutEdgeLeftTip" : "ShortcutEdgeRightTip");
        grid.Children.Add(name);

        var recording = _shortcutRecordingCommandId == id;
        var chord = edge ? DisplayEdgePrefixShortcut(binding) : DisplayShortcut(binding);
        var keyButton = SettingsTextButton(recording ? Strings.Get("ShortcutRecording") : chord);
        keyButton.Padding = new Thickness(3, 0, 3, 0);
        keyButton.BorderThickness = new Thickness(0);
        keyButton.Focusable = true;
        keyButton.ToolTip = Strings.Get(edge ? "ShortcutEdgeKeyTip" : StatusResourceKey(status));
        if (!recording && binding.Length > 0 && ShortcutGesture.TryParse(binding, out var gesture))
        {
            var caps = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var part in gesture.DisplayParts(edge ? Strings.Get("ShortcutEdgeDigitsFixed") : null))
            {
                if (caps.Children.Count != 0)
                    caps.Children.Add(new TextBlock { Text = "+", Margin = new Thickness(3, 0, 3, 0),
                        VerticalAlignment = VerticalAlignment.Center, Foreground = TrayWeakTextBrush });
                caps.Children.Add(new Border
                {
                    BorderBrush = TrayBorderBrush, BorderThickness = new Thickness(1, 1, 1, 2),
                    Background = TrayPaperBrush, CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1, 5, 1),
                    Child = new TextBlock { Text = part, Foreground = TrayTextBrush, FontSize = AppTypography.Scale(12) }
                });
            }
            keyButton.Content = new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = caps };
        }
        keyButton.Click += (_, _) =>
        {
            _shortcutRecordingCommandId = id;
            ClearShortcutApplyFailure();
            RefreshShortcutSettingsUi();
            FocusShortcutRecorder();
        };
        Grid.SetColumn(keyButton, 1);
        grid.Children.Add(keyButton);

        if (edge)
        {
            var source = GlobalShortcutCatalog.DigitSource(_shortcutDraft!, definition.Group);
            var combo = new ComboBox
            {
                Margin = new Thickness(6, 2, 6, 2), Height = AppTypography.FitChrome(27),
                VerticalContentAlignment = VerticalAlignment.Center, IsTextSearchEnabled = false,
                ItemsSource = new[] { Strings.Get("ShortcutDigitsBoth"), Strings.Get("ShortcutDigitsMain"),
                    Strings.Get("ShortcutDigitsNumpad") }, SelectedIndex = (int)source
            };
            PaperSelectControl.ApplyAppTheme(combo, AppTypography.Scale(12));
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedIndex < 0 || combo.SelectedIndex == (int)source) return;
                _shortcutRecordingCommandId = null;
                ShortcutGesture.TryParse(binding, out var prefix);
                GlobalShortcutCatalog.SetEdgeSequence(_shortcutDraft!, definition.Group, prefix.Modifiers,
                    (EdgeDigitSource)combo.SelectedIndex);
                ApplyShortcutDraft(id);
            };
            Grid.SetColumn(combo, 2);
            grid.Children.Add(combo);
        }
        else if (id == GlobalShortcutCatalog.NewNote)
        {
            var focus = SettingsToggle(Strings.Get("ShortcutFocusNewNote"), State.FocusNewNoteFromShortcut,
                () => SetSettingFromUi("shortcuts.focus_new_note", !State.FocusNewNoteFromShortcut));
            focus.Margin = new Thickness(6, 2, 0, 2);
            focus.IsEnabled = enabled;
            Grid.SetColumn(focus, 2);
            grid.Children.Add(focus);
        }

        var toggle = new CheckBox
        {
            IsChecked = enabled, Cursor = Cursors.Hand, Focusable = false, Template = ShortcutSwitchTemplate(),
            ToolTip = Strings.Get(edge ? "ShortcutEdgeEnableTip" : "ShortcutEnableTip"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        System.Windows.Automation.AutomationProperties.SetName(toggle, name.Text);
        toggle.Click += (_, _) =>
        {
            if (!enabled && string.IsNullOrEmpty(binding))
            {
                _shortcutRecordingCommandId = id;
                RefreshShortcutSettingsUi();
                FocusShortcutRecorder();
                return;
            }
            _shortcutRecordingCommandId = null;
            SetShortcutEnabledImmediately(definition, toggle.IsChecked == true);
        };
        Grid.SetColumn(toggle, 3);
        grid.Children.Add(toggle);

        var restore = SettingsTextButton(Strings.Get("ShortcutResetRow"));
        restore.ToolTip = Strings.Get("ShortcutRestoreDefault");
        restore.Padding = new Thickness(2, 0, 2, 0);
        restore.Foreground = TrayWeakTextBrush;
        restore.BorderThickness = new Thickness(0);
        restore.Click += (_, _) =>
        {
            EnsureShortcutDraft();
            if (edge)
            {
                ShortcutGesture.TryParse(definition.DefaultGesture, out var prefix);
                GlobalShortcutCatalog.SetEdgeSequence(_shortcutDraft!, definition.Group, prefix.Modifiers, EdgeDigitSource.Both);
                SetEdgeShortcutEnabledDraft(definition.Group, definition.DefaultEnabled);
            }
            else
            {
                _shortcutDraft![id] = definition.DefaultGesture;
                _shortcutEnabledDraft![id] = definition.DefaultEnabled;
            }
            _shortcutRecordingCommandId = null;
            ApplyShortcutDraft(id);
        };
        Grid.SetColumn(restore, 4);
        grid.Children.Add(restore);

        if (status is ShortcutUiStatus.Duplicate or ShortcutUiStatus.SystemOccupied or ShortcutUiStatus.RegistrationFailed)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var error = new TextBlock { Text = Strings.Get(StatusResourceKey(status)), Foreground = StatusBrush(status),
                FontSize = AppTypography.Scale(11.5), Margin = new Thickness(4, 0, 0, 3) };
            Grid.SetRow(error, 1);
            Grid.SetColumn(error, 1);
            Grid.SetColumnSpan(error, 4);
            grid.Children.Add(error);
        }
        return new Border { BorderBrush = TrayBorderBrush, BorderThickness = new Thickness(0, 0, 0, 0.5), Child = grid };
    }

    private static ControlTemplate ShortcutSwitchTemplate()
    {
        var track = new FrameworkElementFactory(typeof(Border), "track");
        track.SetValue(FrameworkElement.WidthProperty, 32d);
        track.SetValue(FrameworkElement.HeightProperty, 18d);
        track.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
        track.SetValue(Border.BackgroundProperty, TrayBorderBrush);
        track.SetValue(Border.PaddingProperty, new Thickness(3));
        var knob = new FrameworkElementFactory(typeof(Border), "knob");
        knob.SetValue(FrameworkElement.WidthProperty, 12d);
        knob.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        knob.SetValue(Border.BackgroundProperty, TrayPaperBrush);
        knob.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        track.AppendChild(knob);
        var template = new ControlTemplate(typeof(CheckBox)) { VisualTree = track };
        var active = new Trigger { Property = CheckBox.IsCheckedProperty, Value = true };
        active.Setters.Add(new Setter(Border.BackgroundProperty, Theme.ActiveBrush, "track"));
        active.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right, "knob"));
        template.Triggers.Add(active);
        return template;
    }

    private Button SettingsTextButton(string text)
    {
        return new Button
        {
            Content = text,
            Height = 27,
            Padding = new Thickness(10, 0, 10, 0),
            BorderBrush = TrayBorderBrush,
            BorderThickness = new Thickness(1),
            Background = Brushes.Transparent,
            Foreground = TrayTextBrush,
            FontSize = AppTypography.Scale(12),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Cursor = Cursors.Hand,
            Focusable = false,
            Style = BuildSettingsCloseButtonStyle()
        };
    }

    private Button SettingsIconButton(string glyph, string toolTip)
    {
        return new Button
        {
            Content = glyph,
            Width = 26,
            Height = 26,
            Padding = new Thickness(0),
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = TrayWeakTextBrush,
            FontFamily = AppTypography.SymbolFontFamily,
            FontSize = AppTypography.Scale(14),
            Cursor = Cursors.Hand,
            Focusable = false,
            ToolTip = toolTip,
            Style = BuildSettingsCloseButtonStyle()
        };
    }

    private static string DisplayShortcut(string binding)
    {
        return ShortcutGesture.TryParse(binding, out var gesture) && gesture.Key != Key.None
            ? gesture.ToDisplayString()
            : Strings.Get("ShortcutUnassigned");
    }

    private static string DisplayEdgePrefixShortcut(string binding)
    {
        return ShortcutGesture.TryParse(binding, out var gesture) &&
               ShortcutGesture.HasEdgePrefixModifiers(gesture.Modifiers)
            ? gesture.ToEdgePrefixDisplayString()
            : Strings.Get("ShortcutUnassigned");
    }

    private void RefreshShortcutDuplicateIds()
    {
        _shortcutDuplicateIds.Clear();
        if (_shortcutDraft == null)
        {
            return;
        }

        var owners = new Dictionary<ShortcutGesture, string>();
        foreach (var (id, binding) in _shortcutDraft)
        {
            if (_shortcutEnabledDraft?.GetValueOrDefault(id) != true ||
                !ShortcutGesture.TryParse(binding, out var gesture) || gesture.Key == Key.None)
                continue;
            foreach (var key in GlobalShortcutCatalog.RegistrationGesturesFor(
                         _shortcutDraft, id, gesture, State.DistinguishNumpadShortcutDigits))
            {
                if (!owners.TryAdd(key, id))
                {
                    _shortcutDuplicateIds.Add(owners[key]);
                    _shortcutDuplicateIds.Add(id);
                }
            }
        }
    }

    private ShortcutUiStatus ShortcutStatusFor(GlobalShortcutDefinition definition)
    {
        if (definition.IsEdgeCapsule)
        {
            return EdgeSequenceStatusFor(definition.Group);
        }

        var binding = _shortcutDraft![definition.Id];
        var enabled = _shortcutEnabledDraft![definition.Id];
        if (_shortcutApplyFailureId == definition.Id)
        {
            if (_shortcutApplyFailureStatus is { } status)
            {
                return status;
            }
            return _shortcutApplyFailure == GlobalShortcutRegistrationFailure.SystemOccupied
                ? ShortcutUiStatus.SystemOccupied
                : ShortcutUiStatus.RegistrationFailed;
        }
        if (enabled && _shortcutDuplicateIds.Contains(definition.Id))
        {
            return ShortcutUiStatus.Duplicate;
        }
        if (!enabled)
        {
            return ShortcutUiStatus.Disabled;
        }
        if (string.IsNullOrWhiteSpace(binding))
        {
            return ShortcutUiStatus.Unassigned;
        }
        return _globalHotkeys?.ActiveBindings.ContainsKey(definition.Id) == true
            ? ShortcutUiStatus.Registered
            : ShortcutUiStatus.RegistrationFailed;
    }

    private ShortcutUiStatus EdgeSequenceStatusFor(GlobalShortcutGroup group)
    {
        var definitions = GlobalShortcutCatalog.DefinitionsInGroup(group);
        var representative = definitions[0];
        var enabled = _shortcutEnabledDraft![representative.Id];

        if (_shortcutApplyFailureId is { } failedId &&
            definitions.Any(item => string.Equals(item.Id, failedId, StringComparison.Ordinal)))
        {
            if (_shortcutApplyFailureStatus is { } status)
            {
                return status;
            }
            return _shortcutApplyFailure == GlobalShortcutRegistrationFailure.SystemOccupied
                ? ShortcutUiStatus.SystemOccupied
                : ShortcutUiStatus.RegistrationFailed;
        }

        if (enabled && definitions.Any(item => _shortcutDuplicateIds.Contains(item.Id)))
        {
            return ShortcutUiStatus.Duplicate;
        }

        if (!enabled)
        {
            return ShortcutUiStatus.Disabled;
        }

        if (definitions.Any(item =>
                !_shortcutDraft!.TryGetValue(item.Id, out var binding) ||
                string.IsNullOrWhiteSpace(binding)))
        {
            return ShortcutUiStatus.Unassigned;
        }

        var active = _globalHotkeys?.ActiveBindings;
        return definitions.All(item => active?.ContainsKey(item.Id) == true)
            ? ShortcutUiStatus.Registered
            : ShortcutUiStatus.RegistrationFailed;
    }

    private static string StatusResourceKey(ShortcutUiStatus status)
    {
        return status switch
        {
            ShortcutUiStatus.Disabled => "ShortcutStatusDisabled",
            ShortcutUiStatus.Registered => "ShortcutStatusRegistered",
            ShortcutUiStatus.Duplicate => "ShortcutStatusDuplicate",
            ShortcutUiStatus.SystemOccupied => "ShortcutStatusSystemOccupied",
            ShortcutUiStatus.RegistrationFailed => "ShortcutStatusRegistrationFailed",
            _ => "ShortcutStatusUnassigned"
        };
    }

    private static Brush StatusBrush(ShortcutUiStatus status)
    {
        return status switch
        {
            ShortcutUiStatus.Duplicate or ShortcutUiStatus.SystemOccupied or ShortcutUiStatus.RegistrationFailed
                => Brushes.IndianRed,
            ShortcutUiStatus.Registered => Theme.ActiveBrush,
            _ => TrayWeakTextBrush
        };
    }

    private void SetShortcutEnabledImmediately(GlobalShortcutDefinition definition, bool enabled)
    {
        EnsureShortcutDraft();
        ClearShortcutApplyFailure();
        var desiredBindings = new Dictionary<string, string>(State.GlobalHotkeys, StringComparer.Ordinal);
        if (enabled)
        {
            if (definition.IsEdgeCapsule)
            {
                foreach (var groupDefinition in GlobalShortcutCatalog.DefinitionsInGroup(definition.Group))
                {
                    desiredBindings[groupDefinition.Id] = _shortcutDraft![groupDefinition.Id];
                }
            }
            else
            {
                desiredBindings[definition.Id] = _shortcutDraft![definition.Id];
            }

            desiredBindings = GlobalShortcutCatalog.NormalizeBindings(desiredBindings);
        }

        var desiredEnabled = GlobalShortcutCatalog.NormalizeEnabled(State.GlobalHotkeyEnabled);
        if (definition.IsEdgeCapsule)
        {
            foreach (var groupDefinition in GlobalShortcutCatalog.DefinitionsInGroup(definition.Group))
            {
                desiredEnabled[groupDefinition.Id] = enabled;
            }
        }
        else
        {
            desiredEnabled[definition.Id] = enabled;
        }

        var enabledCommandIds = GlobalShortcutCatalog.ExecutableIds
            .Where(id => desiredEnabled.GetValueOrDefault(id))
            .ToArray();
        var manager = EnsureGlobalHotkeyManager();
        if (!manager.TryApply(
                desiredBindings,
                enabledCommandIds,
                State.DistinguishNumpadShortcutDigits,
                out var failedCommandId,
                out var registrationFailure))
        {
            RollbackShortcutDraftAfterFailure(
                definition.Id,
                registrationFailure);
            return;
        }

        if (definition.IsEdgeCapsule) CancelEdgeShortcut();
        State.GlobalHotkeys = desiredBindings;
        State.GlobalHotkeyEnabled = desiredEnabled;
        if (definition.IsEdgeCapsule)
        {
            SetEdgeShortcutEnabledDraft(definition.Group, enabled);
        }
        else
        {
            _shortcutEnabledDraft![definition.Id] = enabled;
        }

        HandleExperimentalShortcutFeatureChanged(definition, enabled);
        ClearShortcutApplyFailure();
        SaveNow();
        RefreshShortcutSettingsUi();
    }

    private GlobalHotkeyManager EnsureGlobalHotkeyManager()
    {
        _globalHotkeys ??= new GlobalHotkeyManager();
        _globalHotkeys.Invoked -= OnGlobalHotkeyInvoked;
        _globalHotkeys.Invoked += OnGlobalHotkeyInvoked;
        return _globalHotkeys;
    }

    private void ApplyShortcutDraft(string? changedCommandId = null)
    {
        EnsureShortcutDraft();
        ClearShortcutApplyFailure();
        RefreshShortcutDuplicateIds();
        if (_shortcutDuplicateIds.Count > 0)
        {
            RollbackShortcutDraftAfterFailure(
                changedCommandId ?? _shortcutDuplicateIds.FirstOrDefault(),
                GlobalShortcutRegistrationFailure.Conflict,
                ShortcutUiStatus.Duplicate);
            return;
        }

        var desired = GlobalShortcutCatalog.NormalizeBindings(_shortcutDraft);
        var desiredEnabled = GlobalShortcutCatalog.NormalizeEnabled(_shortcutEnabledDraft);
        var enabledCommandIds = GlobalShortcutCatalog.ExecutableIds
            .Where(id => desiredEnabled.GetValueOrDefault(id))
            .ToArray();
        var manager = EnsureGlobalHotkeyManager();

        if (!manager.TryApply(
                desired,
                enabledCommandIds,
                State.DistinguishNumpadShortcutDigits,
                out var failedCommandId,
                out var registrationFailure))
        {
            RollbackShortcutDraftAfterFailure(
                changedCommandId ?? failedCommandId,
                registrationFailure);
            return;
        }

        CancelEdgeShortcut();
        State.GlobalHotkeys = desired;
        State.GlobalHotkeyEnabled = desiredEnabled;
        _shortcutDraft = new Dictionary<string, string>(desired, StringComparer.Ordinal);
        _shortcutEnabledDraft = new Dictionary<string, bool>(desiredEnabled, StringComparer.Ordinal);
        ClearShortcutApplyFailure();
        SaveNow();
        RefreshShortcutSettingsUi();
    }

    private void RestoreLabsShortcutDefaults()
    {
        EnsureShortcutDraft();
        var labDefinitions = GlobalShortcutCatalog.DefinitionsInGroup(GlobalShortcutGroup.Labs);
        var desiredBindings = GlobalShortcutCatalog.NormalizeBindings(State.GlobalHotkeys);
        var desiredEnabled = GlobalShortcutCatalog.NormalizeEnabled(State.GlobalHotkeyEnabled);
        foreach (var definition in labDefinitions)
        {
            desiredBindings[definition.Id] = definition.DefaultGesture;
            desiredEnabled[definition.Id] = definition.DefaultEnabled;
        }

        var enabledCommandIds = GlobalShortcutCatalog.ExecutableIds
            .Where(id => desiredEnabled.GetValueOrDefault(id))
            .ToArray();
        var manager = EnsureGlobalHotkeyManager();
        if (!manager.TryApply(
                desiredBindings,
                enabledCommandIds,
                State.DistinguishNumpadShortcutDigits,
                out var failedCommandId,
                out var registrationFailure))
        {
            RollbackShortcutDraftAfterFailure(failedCommandId, registrationFailure);
            return;
        }

        if (definition.IsEdgeCapsule) CancelEdgeShortcut();
        State.GlobalHotkeys = desiredBindings;
        State.GlobalHotkeyEnabled = desiredEnabled;
        _shortcutDraft = new Dictionary<string, string>(desiredBindings, StringComparer.Ordinal);
        _shortcutEnabledDraft = new Dictionary<string, bool>(desiredEnabled, StringComparer.Ordinal);
        _shortcutRecordingCommandId = null;
        foreach (var definition in labDefinitions)
        {
            HandleExperimentalShortcutFeatureChanged(definition, enabled: false);
        }
        ClearShortcutApplyFailure();
    }
}

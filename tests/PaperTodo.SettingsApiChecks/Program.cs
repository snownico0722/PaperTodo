using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using ModelContextProtocol;
using PaperTodo;
using PaperTodo.Plugin;

internal static partial class Program
{
    private static int _checks;
    private static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value);
    private static void Check(bool value, string reason)
    {
        if (!value) throw new InvalidOperationException(reason);
        _checks++;
    }
    private static void Throws<T>(Action action, string? code = null) where T : Exception
    {
        try { action(); }
        catch (T ex)
        {
            if (code != null)
            {
                var actual = ex is PaperSettingsException a ? a.Code : ex is PaperTodoPluginException b ? b.Code :
                    ex is McpApiException c ? c.Code : ex is PaperCommandException d ? d.Code : "";
                Check(actual == code, $"Expected {code}, got {actual}.");
            }
            else _checks++;
            return;
        }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }
    private static void Field(object instance, string name, object value) =>
        instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(instance, value);
    private static AppController Controller()
    {
        var controller = (AppController)RuntimeHelpers.GetUninitializedObject(typeof(AppController));
        Field(controller, "<State>k__BackingField", new AppState());
        var paths = new WorkspacePaths(Path.Combine(Path.GetTempPath(), "PaperTodo.SettingsApiFixture"), 1);
        Field(controller, "_workspace", new WorkspaceSession(paths,
            new StateStore(paths.Directory, DurableAtomicFileWriter.Shared), controller.State, false, null));
        Field(controller, "_windows", new Dictionary<string, PaperWindow>());
        Field(controller, "_expandedEditors", new List<ExpandedEditorWindow>());
        Field(controller, "_masterCapsules", new Dictionary<string, MasterCapsuleWindow>());
        return controller;
    }
    private static PaperSettingDefinition Boolean(string id, Func<bool> read, Action<bool> write, Action publish) => new()
    {
        Metadata = new PaperSettingSnapshot { Id = id, Category = id.Split('.')[0], Title = id,
            Type = "boolean", Value = Json(false), Writable = true },
        Read = () => Json(read()),
        Validate = value => value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.Clone() :
            throw PaperSettingsService.Error("invalid_setting_value", "bool required"),
        Begin = value =>
        {
            var previous = read();
            return new PaperSettingChange(() => write(value.GetBoolean()), () => write(previous), publish);
        }
    };
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--presentation-fixture") return RunPresentationFixture(args[1]);
        _ = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        try
        {
            ServiceBehavior();
            StartupApprovalBehavior();
            CatalogBehavior();
            NativeQueueSettingsBehavior();
            TopBarShortcutBehavior();
            EdgeShortcutBehavior();
            ShortcutEditorBehavior();
            ShortcutDropdownBehavior();
            TodoMoveBehavior();
            AdapterBehavior();
            SharedUiSettingBehavior();
            SettingsEditorBehavior();
            FullscreenSettingVisibility();
            PaperBackgroundSettingsVisibility();
            PaperBackgroundSettingWrites();
            SpacingAdvancedModeVisibility();
            SpacingKeyboardBehavior();
            WorkspaceDataSettingsBehavior();
            PostCommitFailureDoesNotReplay();
            Pump(PipeAndUnlinkBehavior());
            Pump(ImageImportCommandBehavior());
            WebBridges();
            IsolatedPresentationBehavior();
            Console.WriteLine($"Settings API: {_checks} behavior checks passed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void EdgeShortcutBehavior()
    {
        var state = new AppState();
        Check(state.FocusNewNoteFromShortcut && !state.HoldEdgeShortcutToPreview, "New note and hold defaults");
        var bindings = GlobalShortcutCatalog.NormalizeBindings(null);
        Check(bindings["edge.left.10"] == "Ctrl+Shift+0" && bindings["preview.left.1"] == "" &&
              GlobalShortcutCatalog.DigitSource(bindings, GlobalShortcutGroup.EdgeLeft) == EdgeDigitSource.Both,
              "Ten positions and opt-in preview");
        var legacy = GlobalShortcutCatalog.NormalizeBindings(new() { ["edge.left.1"] = "Ctrl+Alt+1" });
        Check(legacy["edge.left.10"] == "Ctrl+Alt+0" &&
              GlobalShortcutCatalog.DigitSource(legacy, GlobalShortcutGroup.EdgeLeft) == EdgeDigitSource.Main,
              "Upgrading must not reserve the numpad");
        var papers = Enumerable.Range(0, 10).Select(_ => new PaperData()).ToArray();
        EdgeCapsuleShortcutQueue[] queues = [new("b", 60, papers[4..]), new("a", 20, papers[..4])];
        Check(EdgeCapsuleShortcutResolver.Resolve(queues, 10) == papers[9] &&
              EdgeCapsuleShortcutResolver.Resolve(queues, 11) == null, "Tenth capsule across queues");

        int[] scans = [0x52, 0x4F, 0x50, 0x51, 0x4B, 0x4C, 0x4D, 0x47, 0x48, 0x49];
        for (var i = 0; i < scans.Length; i++)
            Check(GlobalHotkeyBroker.KeypadDigit(scans[i], false) == i &&
                  GlobalHotkeyBroker.KeypadDigit(scans[i], true) == -1, "Keep dedicated navigation keys separate");

        // Replay hook events without installing a hook or sending input to the desktop.
        var keypad = new GlobalHotkeyBroker.KeypadListener(IntPtr.Zero);
        // A modifier change can turn an ordinary NumPad1 into End during auto-repeat.
        Check(keypad.TrackKey(0x61, scans[1], false, false).FirstDown, "First digit can match a shortcut.");
        keypad.TrackKey(0xA0, 0x2A, false, false);
        Check(!keypad.TrackKey(0x23, scans[1], false, false).FirstDown &&
              !keypad.TrackKey(0x23, scans[1], false, true).FirstDown &&
              keypad.TrackKey(0x23, scans[1], false, false).FirstDown,
              "Only a fresh press may take over a digit previously passed through.");
        keypad.TrackKey(0x23, scans[1], false, true);
        keypad.TrackKey(0xA0, 0x22A, false, true); // Windows temporarily releases left Shift.
        keypad.TrackKey(0x23, scans[1], false, false);
        keypad.HeldDigits = 1 << 1; // Only NumPad1 was consumed.
        keypad.TrackKey(0x0C, scans[5], false, false);
        keypad.TrackKey(0x0C, scans[5], false, true);
        keypad.TrackKey(0x23, scans[1], true, true); // Dedicated End cannot release NumPad1.
        Check(keypad.HeldState(Key.NumPad1) == (true, true) &&
              keypad.HeldState(Key.D1) == (false, false) &&
              keypad.HeldState(Key.NumPad5) == (false, false),
              "Only the held navigation shortcut inherits simulated Shift.");
        keypad.TrackKey(0x23, scans[1], false, true); // No synthetic Shift-down follows.
        keypad.TrackKey(0x2D, scans[0], false, false);
        keypad.HeldDigits = 1;
        Check(keypad.HeldState(Key.NumPad0) == (true, false),
              "The last digit release clears Shift before the next keypad shortcut.");
        keypad.TrackKey(0xA1, 0x236, false, true);
        keypad.TrackKey(0xA1, 0x36, false, true);
        Check(keypad.HeldState(Key.NumPad0) == (true, false),
              "Releasing physical Shift before the digit ends the correction immediately.");
        keypad.TrackKey(0x2D, scans[0], false, false, 1000);
        keypad.TrackKey(0x2D, scans[0], false, false, 1600);
        Check(keypad.HeldState(Key.NumPad0).Held,
              "Repeats after releasing modifiers must remain consumed.");
        // Lose NumPad0 up, then type the same physical key without a shortcut.
        keypad.TrackKey(0x60, scans[0], false, false, 3600);
        Check(!keypad.HeldState(Key.NumPad0).Held, "A lost release swallowed a later ordinary digit.");
        // Leave another stale down bit. New Shift compensation must end with the new digit.
        keypad.TrackKey(0xA0, 0x22A, false, true, 5600);
        keypad.TrackKey(0x23, scans[1], false, false, 5601);
        keypad.HeldDigits = 1 << 1;
        Check(keypad.HeldState(Key.NumPad1) == (true, true), "Fresh simulated Shift was discarded.");
        keypad.TrackKey(0x23, scans[1], false, true, 5650);
        keypad.TrackKey(0x28, scans[2], false, false, 5700);
        keypad.HeldDigits = 1 << 2;
        Check(keypad.HeldState(Key.NumPad2) == (true, false), "A stale digit extended simulated Shift.");
        keypad.ResetKeys(); // Switch desktops before NumPad2 up.
        keypad.TrackKey(0x28, scans[2], false, false, 5750);
        Check(!keypad.HeldState(Key.NumPad2).Held, "A desktop switch left a consumed digit behind.");

        // Use reservations for the full four-sequence matrix.
        const ModifierKeys shift = ModifierKeys.Control | ModifierKeys.Shift;
        const ModifierKeys alt = ModifierKeys.Control | ModifierKeys.Alt;
        GlobalShortcutCatalog.SetEdgeSequence(bindings, GlobalShortcutGroup.EdgeLeft, shift, EdgeDigitSource.Numpad);
        GlobalShortcutCatalog.SetEdgeSequence(bindings, GlobalShortcutGroup.EdgeRight, alt, EdgeDigitSource.Numpad);
        GlobalShortcutCatalog.SetEdgeSequence(bindings, GlobalShortcutGroup.PreviewLeft, alt, EdgeDigitSource.Main);
        GlobalShortcutCatalog.SetEdgeSequence(bindings, GlobalShortcutGroup.PreviewRight, shift, EdgeDigitSource.Main);
        bindings = GlobalShortcutCatalog.NormalizeBindings(bindings);
        var shortcuts = Controller();
        shortcuts.State.GlobalHotkeys = bindings;
        var saves = 0;
        var settings = SettingsFor(shortcuts, () => { saves++; return true; }, _ => { });
        var launch = settings.Set("shortcuts.edge_left.gesture", Json("Ctrl+Shift+1"));
        var preview = settings.Set("shortcuts.preview_right.gesture", Json("Ctrl+Shift+NumPad1"));
        Check(!launch.Changed && launch.Setting.Value.GetString() == "Ctrl+Shift+NumPad1" &&
              !preview.Changed && preview.Setting.Value.GetString() == "Ctrl+Shift+1" && saves == 0,
              "Equivalent sequence spellings must respect .digits without saving.");

        var ids = GlobalShortcutCatalog.Definitions.Where(d => d.IsEdgeCapsule).Select(d => d.Id).ToArray();
        using var manager = new GlobalHotkeyManager();
        Check(ids.Length == 40 && bindings["edge.right.10"] == "Ctrl+Alt+NumPad0" &&
              manager.TryApply(bindings, [], ids, false, out _, out _), "Four disjoint launch and preview sequences");
        GlobalShortcutCatalog.SetEdgeSequence(bindings, GlobalShortcutGroup.PreviewLeft, alt, EdgeDigitSource.Both);
        Check(!manager.TryApply(bindings, [], ids, true, out _, out var failure) &&
              failure == GlobalShortcutRegistrationFailure.Conflict, "Either keyboard overlaps a numpad-only binding");

        // Exercise hook startup, suspension and re-registration without injecting keystrokes.
        GlobalShortcutCatalog.SetEdgeSequence(bindings, GlobalShortcutGroup.EdgeRight, alt | shift, EdgeDigitSource.Numpad);
        Check(manager.TryApply(bindings, ["edge.right.10"], true, out _, out _) &&
              manager.ActiveBindings.ContainsKey("edge.right.10"), "Numpad listener starts with an active sequence.");
        manager.Suspend();
        Check(manager.ActiveBindings.Count == 0 &&
              manager.TryApply(bindings, ["edge.right.10"], true, out _, out _), "Reactivate a suspended keypad shortcut.");

        var c = Controller();
        Field(c, "_globalHotkeys", manager);
        var conflicts = new Dictionary<string, string>();
        Field(c, "_shortcutConflicts", conflicts);
        legacy[GlobalShortcutCatalog.NewNote] = "Ctrl+Alt+0";
        c.State.GlobalHotkeys = GlobalShortcutCatalog.NormalizeBindings(legacy);
        c.State.GlobalHotkeyEnabled = GlobalShortcutCatalog.NormalizeEnabled(new()
            { ["edge.left.1"] = true, [GlobalShortcutCatalog.NewNote] = true });
        Invoke(c, "EnsureShortcutDraft");
        var api = SettingsFor(c, () => true, _ => { });
        Check(conflicts.Count == 0 && api.Set("shortcuts.startup.newTodo.gesture", Json("Ctrl+Shift+K")).Changed &&
              manager.ActiveBindings.Count == 10 && manager.ActiveBindings.ContainsKey(GlobalShortcutCatalog.NewNote) &&
              !manager.ActiveBindings.ContainsKey("edge.left.10"),
              "Editing an unrelated binding must keep the nine old digits and the existing zero shortcut.");

        var row = (UIElement)Invoke(c, "BuildShortcutRow", GlobalShortcutCatalog.Find("edge.left.1")!, manager.ActiveBindings)!;
        var zero = ShortcutGesture.ForEdgeOrdinal(alt, 10).ToDisplayString();
        Check(SettingsControls<System.Windows.Controls.TextBlock>(row).Any(t =>
                  t.Text.Contains(zero) && t.Text.Contains(Strings.Get("ShortcutStatusRegistrationFailed"))),
              "Only the unavailable zero should be identified in the old sequence.");

        var oldIds = GlobalShortcutCatalog.DefinitionsInGroup(GlobalShortcutGroup.EdgeLeft).Select(d => d.Id).ToArray();
        c.State.GlobalHotkeyEnabled[GlobalShortcutCatalog.NewNote] = false;
        var builtIns = (HashSet<ShortcutGesture>)Invoke(c, "ConfiguredBuiltInRegistrationGestures")!;
        Check(!builtIns.Contains(ShortcutGesture.ForEdgeOrdinal(alt, 10)) &&
              manager.TryApply(legacy, oldIds, false, out _, out _) && manager.ActiveBindings.ContainsKey("edge.left.10"),
              "A free legacy zero works without excluding plugins.");
        using var plugin = new GlobalHotkeyManager();
        var pluginBindings = new Dictionary<string, string> { ["plugin"] = "Ctrl+Alt+0" };
        Check(plugin.TryApply(pluginBindings, ["plugin"], false, out _, out _) &&
              manager.TryApply(legacy, oldIds, false, out _, out _) && manager.ActiveBindings.Count == 9 &&
              plugin.ActiveBindings.ContainsKey("plugin"), "A plugin keeps zero across reapplication.");
        plugin.Suspend();
        GlobalShortcutCatalog.SetEdgeSequence(legacy, GlobalShortcutGroup.EdgeLeft, alt, EdgeDigitSource.Main);
        Check(!manager.TryApply(legacy, oldIds, false, out _, out failure) &&
              failure == GlobalShortcutRegistrationFailure.Conflict && manager.ActiveBindings.Count == 9,
              "Explicit sequences still conflict with a suspended plugin reservation.");
    }

    private static void TopBarShortcutBehavior()
    {
        var defaults = new AppState();
        PaperTopBarShortcuts.Normalize(defaults);
        Check(PaperTopBarShortcuts.Pinned(defaults).SequenceEqual(
                [PaperTopBarShortcuts.Association, PaperTopBarShortcuts.Workspace, PaperTopBarShortcuts.ExpandedEditor,
                 PaperTopBarShortcuts.NewNote, PaperTopBarShortcuts.NewTodo]) &&
              !PaperTopBarShortcuts.IsPinned(defaults, PaperTopBarShortcuts.ExternalEditor),
            "Fresh layouts keep both creation buttons alongside Studio.");
        var state = new AppState
        {
            TopBarShortcutOrder =
                [PaperTopBarShortcuts.Association, PaperTopBarShortcuts.Workspace, PaperTopBarShortcuts.ExpandedEditor,
                 PaperTopBarShortcuts.NewNote, PaperTopBarShortcuts.NewTodo,
                 PaperTopBarShortcuts.ExternalEditor],
            TopBarPinnedCount = 3
        };
        Check(PaperTopBarShortcuts.MoveTo(state, PaperTopBarShortcuts.NewNote, true, 1) &&
              PaperTopBarShortcuts.Pinned(state).SequenceEqual(
                  [PaperTopBarShortcuts.Association, PaperTopBarShortcuts.NewNote, PaperTopBarShortcuts.Workspace,
                   PaperTopBarShortcuts.ExpandedEditor]) &&
              PaperTopBarShortcuts.Menu(state).SequenceEqual(
                  [PaperTopBarShortcuts.NewTodo, PaperTopBarShortcuts.ExternalEditor, PaperTopBarShortcuts.RunScript]),
            "Dragging a menu command above the divider pins it at the insertion slot.");
        Check(PaperTopBarShortcuts.MoveTo(state, PaperTopBarShortcuts.Association, false, 0) &&
              PaperTopBarShortcuts.Pinned(state).SequenceEqual(
                  [PaperTopBarShortcuts.NewNote, PaperTopBarShortcuts.Workspace,
                   PaperTopBarShortcuts.ExpandedEditor]) &&
              PaperTopBarShortcuts.Menu(state).SequenceEqual(
                  [PaperTopBarShortcuts.Association, PaperTopBarShortcuts.NewTodo,
                   PaperTopBarShortcuts.ExternalEditor, PaperTopBarShortcuts.RunScript]),
            "Dragging to the lower group moves only one action without changing other ordering.");
        Check(!PaperTopBarShortcuts.MoveTo(state, PaperTopBarShortcuts.Association, false, 0),
            "Dropping in the same slot is a true no-op.");
        Check(PaperTopBarShortcuts.MoveTo(state, PaperTopBarShortcuts.NewTodo, true, 0) &&
              PaperTopBarShortcuts.Pinned(state).SequenceEqual(
                  [PaperTopBarShortcuts.NewTodo, PaperTopBarShortcuts.NewNote,
                   PaperTopBarShortcuts.Workspace, PaperTopBarShortcuts.ExpandedEditor]),
            "Reordering within one group preserves divider membership.");
        Check(PaperTopBarShortcuts.Contains(state, PaperTypes.Note,
                  PaperTopBarShortcuts.NewNote) &&
              !PaperTopBarShortcuts.Contains(state, PaperTypes.Todo,
                  PaperTopBarShortcuts.ExternalEditor) &&
              !PaperTopBarShortcuts.IsApplicable(PaperTypes.Todo,
                  PaperTopBarShortcuts.ExternalEditor),
            "One global selection filters commands unavailable on the current paper.");
        var savedOrder = state.TopBarShortcutOrder.ToArray();
        state.HiddenTopBarShortcuts.Add(PaperTopBarShortcuts.NewNote);
        state.TopBarScript = "Write-Output 'shared'";
        var restored = JsonSerializer.Deserialize<AppState>(JsonSerializer.Serialize(state))!;
        Check(!PaperTopBarShortcuts.Contains(restored, PaperTypes.Note, PaperTopBarShortcuts.NewNote) &&
              PaperTopBarShortcuts.IsPinned(restored, PaperTopBarShortcuts.NewNote) &&
              restored.TopBarShortcutOrder.SequenceEqual(savedOrder) && restored.TopBarScript == state.TopBarScript,
            "Saving a hidden shortcut preserves its position and the shared script without exposing the entry.");
        restored.HiddenTopBarShortcuts.Clear();
        Check(PaperTopBarShortcuts.Contains(restored, PaperTypes.Note, PaperTopBarShortcuts.NewNote),
            "Unhiding restores the original pinned placement.");
        Check(ScriptExecutionService.TryParse("Write-Output 'shared'", true, out var plain) &&
              plain.Engine == "auto" && plain.Script == "Write-Output 'shared'" && !plain.UsePersistentProcess,
            "Unprefixed shortcut scripts use the default engine without changing stored input.");
        foreach (var (prefix, engine, persistent) in new[]
        {
            ("!p", "auto", false), ("!power", "auto", false),
            ("!pwsh", "pwsh", false), ("!ps7", "pwsh", false),
            ("!ps5", "powershell", false), ("!winps", "powershell", false),
            ("!pf", "auto", true), ("!powerf", "auto", true)
        })
            Check(ScriptExecutionService.TryParse(prefix + "\r\nWrite-Output 'shared'", false, out var script) &&
                  script.Engine == engine && script.UsePersistentProcess == persistent &&
                  script.Script == plain.Script,
                "Capsules and shortcuts interpret the same prefix: " + prefix);
        Check(!ScriptExecutionService.HasMarker("！p\nWrite-Output 'shared'") &&
              !ScriptExecutionService.HasMarker("!p Write-Output 'shared'") &&
              !ScriptExecutionService.TryParse("Write-Output 'shared'", false, out _),
            "Capsules require a supported ASCII marker alone on the first line.");
        var controller = Controller();
        controller.State.TopBarShortcutOrder =
            [PaperTopBarShortcuts.Association, PaperTopBarShortcuts.NewTodo,
             PaperTopBarShortcuts.NewNote, PaperTopBarShortcuts.ExternalEditor];
        controller.State.TopBarPinnedCount = 1;
        var priorOrder = controller.State.TopBarShortcutOrder.ToArray();
        var failed = SettingsFor(controller, () => false, _ => { });
        Throws<PaperSettingsException>(
            () => failed.Set("topbar.new_note", Json(true)), "save_failed");
        Check(controller.State.TopBarPinnedCount == 1 &&
              controller.State.TopBarShortcutOrder.SequenceEqual(priorOrder),
            "Failed legacy API writes restore both global order and divider.");

        var commits = 0;
        var service = SettingsFor(controller, () => { commits++; return true; }, _ => { });
        Check(service.Set("topbar.new_note", Json(true)).Changed &&
              PaperTopBarShortcuts.IsPinned(controller.State, PaperTopBarShortcuts.NewNote) &&
              controller.State.TopBarPinnedCount == 2 && commits == 1,
            "Legacy topbar.new_note moves the action across the global divider.");
        Check(!service.Set("topbar.new_note", Json(true)).Changed && commits == 1,
            "Repeated legacy API writes are genuine no-ops.");
        Check(service.Set("topbar.new_todo", Json(false)).Changed == false,
            "Unpinned action remains unpinned on an explicit false legacy write.");
        Check(service.Set("topbar.external_open", Json(true)).Changed &&
              PaperTopBarShortcuts.IsPinned(controller.State, PaperTopBarShortcuts.ExternalEditor),
            "The old external-open alias also updates the single global layout.");
    }

    private static void PostCommitFailureDoesNotReplay()
    {
        var c = Controller();
        var calls = 0;
        c.RunMcpPostCommitUi(() => { calls++; throw new InvalidOperationException("UI refresh failed"); });
        DrainSettingsUi();
        Check(calls == 1, "A failed post-commit UI update must not replay its partial side effects.");
    }

    private static void StartupApprovalBehavior()
    {
        const string path = @"C:\Program Files\PaperTodo\PaperTodo.exe";
        bool Enabled(object? runValue, object? approvalValue) =>
            SystemSettingsHelper.IsStartupEnabled(runValue, approvalValue, path);

        Check(Enabled($"\"{path}\"", null),
            "A matching Run entry without StartupApproved state remains enabled.");
        Check(Enabled(path, new byte[12]),
            "A zeroed 12-byte StartupApproved value remains enabled.");
        Check(Enabled(path, new byte[] { 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }),
            "StartupApproved 0x02 with a clear timestamp remains enabled.");
        Check(Enabled(path, new byte[] { 0x06, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }),
            "StartupApproved 0x06 with a clear timestamp remains enabled.");
        Check(!Enabled(path, new byte[] { 0x03, 0, 0, 0, 0xA5, 0x20, 0xF6, 0x4A, 0x95, 0xD7, 0xD9, 0x01 }),
            "Task Manager disabled state with a timestamp overrides the Run entry.");
        Check(!Enabled(path, new byte[] { 0x07, 0, 0, 0, 0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x80 }),
            "Alternate disabled state with a timestamp overrides the Run entry.");
        Check(Enabled(path, new byte[] { 0x06, 0, 0, 0, 0x1E, 0x38, 0x9F, 0x4C, 0x7D, 0x2A, 0xDB, 0x01 }),
            "A re-enabled StartupApproved 0x06 record remains enabled with a historical timestamp.");
        Check(Enabled(path, new byte[] { 0x02, 0, 0, 0, 0x1E, 0x38, 0x9F, 0x4C, 0x7D, 0x2A, 0xDB, 0x01 }),
            "An enabled approval state is independent of its historical timestamp.");
        Check(!Enabled(path, new byte[] { 0x03, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }),
            "Disabled StartupApproved 0x03 overrides the Run entry even without a timestamp.");
        Check(!Enabled(path, new byte[] { 0x07, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }),
            "Disabled StartupApproved 0x07 overrides the Run entry even without a timestamp.");
        Check(!Enabled(path, new byte[] { 0x08, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }),
            "An unknown approval state fails closed even with a clear timestamp.");
        Check(!Enabled(path, new byte[] { 0x02, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }),
            "Approval matching checks the entire state DWORD, not just its first byte.");
        Check(!Enabled(path, "020000000000000000000000"),
            "A non-binary approval value fails closed.");
        Check(!Enabled(path, new byte[] { 0x02 }),
            "Malformed short StartupApproved state fails closed.");
        Check(!Enabled(@"C:\Old\PaperTodo.exe", null),
            "A stale Run path is not reported as enabled.");
    }

    private static void ServiceBehavior()
    {
        var value = false;
        var success = true;
        var saves = 0;
        var publications = 0;
        var running = true;
        var definition = Boolean("todo.paper_links", () => value, v => value = v, () => publications++);
        var service = new PaperSettingsService([definition], () => running, () => { saves++; return success; }, a => a());
        Check(!service.Get("todo.paper_links").Value.GetBoolean(), "Get returns live state.");
        Check(service.List("todo").Count == 1 && service.List("missing").Count == 0, "Category filtering.");
        Throws<PaperSettingsException>(() => service.Get("EnableTodoPaperLinks"), "setting_not_found");
        Throws<PaperSettingsException>(() => service.Set("Papers", Json(true)), "setting_not_found");
        Throws<PaperSettingsException>(() => service.Set("todo.paper_links", Json("true")), "invalid_setting_value");
        Check(saves == 0, "Invalid inputs do not persist.");
        Check(!service.Set("todo.paper_links", Json(false)).Changed && saves == 0, "No-op is side-effect free.");
        var changed = service.Set("todo.paper_links", Json(true));
        Check(changed.Changed && !changed.PreviousValue.GetBoolean() && value && saves == 1 && publications == 1, "Set commits then publishes.");
        success = false;
        Throws<PaperSettingsException>(() => service.Set("todo.paper_links", Json(false)), "save_failed");
        Check(value && publications == 1, "Persistence failure rolls back and does not publish.");
        running = false;
        Throws<PaperSettingsException>(() => service.List(), "app_exiting");
        Throws<PaperSettingsException>(() => service.Set("todo.paper_links", Json(false)), "app_exiting");
        running = true;
        success = true;
        // Reentry is tested with the actual in-flight service rather than an independent instance.
        PaperSettingsService? reentrant = null;
        reentrant = new PaperSettingsService([definition], () => true,
            () => { Throws<PaperSettingsException>(() => reentrant!.Set("todo.paper_links", Json(false)), "settings_busy"); return true; }, a => a());
        reentrant.Set("todo.paper_links", Json(false));
        Check(!PaperSettingsService.WithAccess(definition.Snapshot(), update: false).Writable, "Read-only access is not writable.");
        Check(PaperSettingsService.WithAccess(definition.Snapshot(), update: true).Writable, "Update permission makes a writable setting writable.");
    }

    private static void PaperBackgroundSettingWrites()
    {
        var controller = Controller();
        var saved = new List<AppState>();
        var success = true;
        var service = SettingsFor(controller, () =>
        {
            if (success)
                saved.Add(StateStore.CopyForReload(controller.State));
            return success;
        }, publish => publish());

        service.Set("appearance.background_blend", Json(false));
        service.Set("appearance.background_stretch", Json(true));
        service.Set("appearance.background_layout", Json(PaperBackgroundLayouts.BottomLeft));
        Check(saved.Count == 3 && !saved[2].PaperBackgroundBlendWithTheme &&
              saved[2].PaperBackgroundStretch && saved[2].PaperBackgroundLayout == PaperBackgroundLayouts.BottomLeft,
            "Background settings use the ordinary core settings commit.");
        success = false;
        Throws<PaperSettingsException>(
            () => service.Set("appearance.background_layout", Json(PaperBackgroundLayouts.BottomRight)), "save_failed");
        Check(controller.State.PaperBackgroundLayout == PaperBackgroundLayouts.BottomLeft &&
              service.Get("appearance.background_layout").Value.GetString() == PaperBackgroundLayouts.BottomLeft,
            "A failed save restores the background preference.");
    }

    private static void CatalogBehavior()
    {
        var c = Controller();
        var catalog = (IEnumerable<PaperSettingDefinition>)typeof(AppController).GetMethod("CreatePublicSettingsCatalog",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(c, null)!;
        var definitions = catalog.ToArray();
        Check(definitions.Select(d => d.Metadata.Id).Distinct().Count() == definitions.Length, "Public IDs are unique.");
        foreach (var d in definitions)
        {
            Check(!string.IsNullOrEmpty(d.Metadata.Title), $"{d.Metadata.Id} has a title.");
            var current = d.Read();
            try { Check(JsonElement.DeepEquals(d.Validate(current), current), $"Current value matches schema: {d.Metadata.Id}"); }
            catch (Exception ex) { throw new InvalidOperationException($"Invalid catalog default: {d.Metadata.Id}={current}", ex); }
        }
        var extension = definitions.Single(d => d.Metadata.Id == "note.external_extension");
        Check(extension.Validate(Json("*.MD")).GetString() == ".md", "Filename extension uses UI normalization.");
        Check(extension.Validate(Json("笔记")).GetString() == ".笔记", "Valid Unicode extensions are not needlessly rejected.");
        var saves = 0;
        var success = true;
        var service = new PaperSettingsService(definitions, () => true, () => { saves++; return success; }, _ => { });
        foreach (var retired in new[] { "window.tether_visibility_link", "window.tether_minimized" })
        {
            Check(service.List().All(setting => setting.Id != retired), "Retired tether choices are not advertised.");
            Throws<PaperSettingsException>(() => service.Get(retired), "setting_not_found");
            Throws<PaperSettingsException>(() => service.Set(retired, Json(true)), "setting_not_found");
        }
        var legacyState = JsonSerializer.Deserialize<AppState>("""
            { "experimentalTetherVisibilityLink": true, "experimentalTetherMinimizedBehavior": "capsule",
              "experimentalWindowTethering": true, "experimentalWindowTetherGap": 12,
              "papers": [{ "id": "kept", "type": "note", "content": "keep old content" }] }
            """, StateStore.JsonOptions)!;
        var persisted = JsonSerializer.SerializeToElement(legacyState, StateStore.JsonOptions);
        Check(legacyState.ExperimentalWindowTethering && legacyState.ExperimentalWindowTetherGap == 12 &&
              legacyState.Papers.Single().Content == "keep old content" &&
              !persisted.TryGetProperty("experimentalTetherVisibilityLink", out _) &&
              !persisted.TryGetProperty("experimentalTetherMinimizedBehavior", out _),
            "Old tether choices are ignored on load and omitted on save without losing live settings or content.");
        Check(service.Get("general.language").RequiresRestart, "Language is restart-based; API must not force exit.");
        Check(!service.Get("appearance.capsule_outline_enhancement").Value.GetBoolean() &&
              !legacyState.EnhanceCapsuleActiveOutline,
            "Capsule outline enhancement defaults off for new and pre-option configurations.");
        Check(WorkspaceFieldScopes.Inherits(nameof(AppState.EnhanceCapsuleActiveOutline)),
            "Capsule outline preference follows the main workspace when configured to inherit settings.");
        service.Set("appearance.capsule_outline_enhancement", Json(true));
        var outlinedState = JsonSerializer.Deserialize<AppState>(
            JsonSerializer.Serialize(c.State, StateStore.JsonOptions), StateStore.JsonOptions)!;
        Check(c.State.EnhanceCapsuleActiveOutline && outlinedState.EnhanceCapsuleActiveOutline &&
              service.Get("appearance.capsule_outline_enhancement").Value.GetBoolean(),
            "Enabled capsule outline enhancement survives a settings JSON round trip.");
        service.Set("appearance.capsule_outline_enhancement", Json(false));
        Throws<PaperSettingsException>(() => service.Set("appearance.font_scale", Json(1.3)), "invalid_setting_value");
        Throws<PaperSettingsException>(() => service.Set("appearance.theme", Json("unknown")), "invalid_setting_value");
        Throws<PaperSettingsException>(() => service.Set("note.external_extension", Json("../../tmp")), "invalid_setting_value");
        Throws<PaperSettingsException>(() => service.Set("window.hide_from_taskbar", Json(false)), "setting_dependency");
        var savesBeforeTodoLink = saves;
        service.Set("todo.paper_links", Json(false));
        Check(!c.State.EnableTodoPaperLinks && saves == savesBeforeTodoLink + 1,
            "Catalog setter changes the exact backing feature and commits once.");
        success = false;
        Throws<PaperSettingsException>(() => service.Set("todo.paper_links", Json(true)), "save_failed");
        Check(!c.State.EnableTodoPaperLinks, "Real catalog rollback restores the preference.");
        success = true;
        service.Set("window.hide_from_switcher", Json(false));
        service.Set("window.hide_from_taskbar", Json(false));
        success = false;
        Throws<PaperSettingsException>(() => service.Set("window.hide_from_switcher", Json(true)), "save_failed");
        Check(!c.State.HidePapersFromWindowSwitcher && !c.State.HidePapersFromTaskbar, "Coupled taskbar preference is rolled back.");
        c.State.CapsuleCollapseAllActiveQueues["saved"] = true;
        c.State.DeepCapsuleQueueStartTopMargins["saved"] = 25;
        Throws<PaperSettingsException>(() => service.Set("capsule.enabled", Json(false)), "save_failed");
        Check(c.State.UseCapsuleMode && c.State.UseDeepCapsuleMode && c.State.CapsuleCollapseAllActiveQueues["saved"] &&
            c.State.DeepCapsuleQueueStartTopMargins["saved"] == 25, "Capsule dependency and queue rollback.");
        success = true;
        service.Set("capsule.enabled", Json(false));
        Check(!c.State.UseCapsuleMode && c.State.UseDeepCapsuleMode &&
              c.State.UseCapsuleCollapseAll && c.State.CapsuleCollapseAllActiveQueues["saved"] &&
              c.State.DeepCapsuleQueueStartTopMargins["saved"] == 25,
            "Disabling capsule mode preserves dependent options and queue layout.");
        success = false;
        var paper = new PaperData { Type = PaperTypes.Todo, Title = "abcdef", Items = [new PaperItem { Text = "done", Done = true, Order = 0 }, new PaperItem { Text = "open", Order = 1 }] };
        c.State.Papers.Add(paper);
        Throws<PaperSettingsException>(() => service.Set("title.max_length", Json(2)), "save_failed");
        Check(paper.Title == "abcdef" && c.State.MaxTitleLength == PaperTitles.DefaultMaxTitleLength, "Failed title limit changes do not truncate user data.");
        Throws<PaperSettingsException>(() => service.Set("todo.move_completed_to_bottom", Json(true)), "save_failed");
        Check(paper.Items[0].Done && paper.Items[0].Order == 0 && !c.State.AutoMoveCompletedTodosToBottom, "Failed reorder restores items and order.");
        success = true;
        service.Set("todo.move_completed_to_bottom", Json(true));
        Check(!paper.Items[0].Done && paper.Items[0].Order == 0 && paper.Items[1].Order == 1, "Completed group is reordered just like Settings UI.");
        service.Set("title.max_length", Json(2));
        Check(paper.Title == "abcdef" && c.PaperDisplayTitle(paper) == "abcd",
            "The display limit hides excess half-width characters without changing the stored title.");
        c.UpdatePaperTitle(paper, "abcdef");
        Check(paper.Title == "abcdef", "Leaving an unchanged title editor preserves the full title.");
        service.Set("title.max_length", Json(6));
        Check(c.PaperDisplayTitle(paper) == "abcdef", "Raising the display limit reveals the original title.");
    }

    private static void TodoMoveBehavior()
    {
        static PaperItem Item(string id, int order) => new() { Id = id, Text = id, Order = order };

        var items = new List<PaperItem>
        {
            Item("a", 0),
            Item("b", 1),
            Item("c", 2),
            Item("d", 3),
            Item("e", 4)
        };

        Check(
            TodoRules.TryCreateMovedOrder(
                items,
                new[] { "b", "d" },
                "e",
                insertAfter: true,
                out var movedAfter),
            "Non-contiguous selected todos can move as one group.");
        Check(
            movedAfter.Select(item => item.Id).SequenceEqual(new[] { "a", "c", "e", "b", "d" }),
            "Group drag preserves the selected todos' relative order.");
        Check(
            items.Select(item => item.Id).SequenceEqual(new[] { "a", "b", "c", "d", "e" }),
            "Planning a group move does not mutate the current paper before undo is captured.");

        Check(
            TodoRules.TryCreateMovedOrder(
                items,
                new[] { "b", "d" },
                "a",
                insertAfter: false,
                out var movedBefore),
            "A selected group can move before an existing todo.");
        Check(
            movedBefore.Select(item => item.Id).SequenceEqual(new[] { "b", "d", "a", "c", "e" }),
            "Moving before a target keeps group order stable.");

        Check(
            !TodoRules.TryCreateMovedOrder(
                items,
                new[] { "b", "d" },
                "d",
                insertAfter: true,
                out _),
            "A selected todo is never a valid drop target for its own group.");
    }

    private static void AdapterBehavior()
    {
        var c = Controller();
        c.State.McpEnabled = true;
        var defs = new[] {
            Boolean("todo.paper_links", () => c.State.EnableTodoPaperLinks, v => c.State.EnableTodoPaperLinks = v, () => { })
        };
        var service = new PaperSettingsService(defs, () => true, () => true, a => a());
        Field(c, "_publicSettings", service);
        var current = true;
        PaperBodyPluginHostApi Api(params string[] permissions) => new(c, new PaperCommandService(c), null, "sample.settings", permissions, () => current, () => current);
        var none = Api();
        Throws<PaperTodoPluginException>(() => ((IPaperSettingsApi)none).List(), "permission_denied");
        var reader = Api(PaperTodoPermissionNames.SettingsRead);
        Check(!((IPaperSettingsApi)reader).Get("todo.paper_links").Writable, "Read-only caller gets truthful writability.");
        Throws<PaperTodoPluginException>(() => ((IPaperSettingsApi)reader).Set("todo.paper_links", false), "permission_denied");
        var writer = Api(PaperTodoPermissionNames.SettingsRead, PaperTodoPermissionNames.SettingsUpdate);
        ((IPaperSettingsApi)writer).Set("todo.paper_links", false);
        Check(!c.State.EnableTodoPaperLinks, "Native API uses the shared service.");
        WebPluginWorkspaceRequests.Execute(writer, "appSettings.set", Json(new { id = "todo.paper_links", value = true }));
        Check(c.State.EnableTodoPaperLinks, "Web routing preserves JSON booleans and uses Native permission gate.");

        // Exercise the actual Web Body dispatcher. The JS bridge and shared workspace adapter can
        // both be correct while this middle switch forgets to forward an appSettings.* method.
        var bodyContext = (PaperBodyContext)RuntimeHelpers.GetUninitializedObject(typeof(PaperBodyContext));
        Field(bodyContext, "<Workspace>k__BackingField", writer);
        var bodySession = (WebPaperBodySession)RuntimeHelpers.GetUninitializedObject(typeof(WebPaperBodySession));
        Field(bodySession, "_context", bodyContext);
        var bodyDispatcher = typeof(WebPaperBodySession).GetMethod(
            "ExecuteHostRequest", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var bodyGet = (PaperSettingSnapshot)bodyDispatcher.Invoke(
            bodySession, ["appSettings.get", Json(new { id = "todo.paper_links" })])!;
        Check(bodyGet.Value.GetBoolean(),
            "Web Body dispatcher routes settingsApi.get through the shared settings adapter.");
        var bodyList = ((IEnumerable<PaperSettingSnapshot>)bodyDispatcher.Invoke(
            bodySession, ["appSettings.list", Json(new { category = "todo" })])!).ToArray();
        Check(bodyList.Length == 1 && bodyList[0].Id == "todo.paper_links",
            "Web Body dispatcher routes settingsApi.list through the shared settings adapter.");
        _ = bodyDispatcher.Invoke(
            bodySession, ["appSettings.set", Json(new { id = "todo.paper_links", value = false })]);
        Check(!c.State.EnableTodoPaperLinks,
            "Web Body dispatcher routes settingsApi.set through the shared settings adapter.");
        WebPluginWorkspaceRequests.Execute(writer, "appSettings.set",
            Json(new { id = "todo.paper_links", value = true }));
        Check(c.State.EnableTodoPaperLinks,
            "Direct Web workspace adapter still shares state after Body-dispatch coverage.");

        Throws<PaperTodoPluginException>(() => WebPluginWorkspaceRequests.Execute(reader, "appSettings.set", Json(new { id = "todo.paper_links", value = false })), "permission_denied");
        Throws<PaperTodoPluginException>(() => WebPluginWorkspaceRequests.Execute(writer, "appSettings.set", Json(new { id = "todo.paper_links" })), "invalid_params");
        Throws<PaperTodoPluginException>(() => ((IPaperSettingsApi)writer).Get("State.Papers"), "setting_not_found");
        var runtime = new PaperPluginRuntimeWorkspaceApi(c, "sample.settings", [PaperTodoPermissionNames.SettingsRead], () => current);
        Check(((IPaperSettingsApi)runtime).List().Count == 1, "Runtime optional facade exposes the same catalog.");
        current = false;
        Throws<PaperTodoPluginException>(() => ((IPaperSettingsApi)writer).Get("todo.paper_links"), "session_closed");
        Throws<PaperTodoPluginException>(() => ((IPaperSettingsApi)runtime).List(), "runtime_closed");
        var mcp = new McpCommandService(c, new PaperCommandService(c));
        object? Call(string method, object param) => mcp.Execute(Json(new { method, @params = param }));
        var metadata = (PaperSettingSnapshot)Call("get_setting", new { id = "todo.paper_links" })!;
        Check(!metadata.Writable, "MCP read-only does not advertise writes.");
        Throws<McpApiException>(() => Call("set_setting", new { id = "todo.paper_links", value = false }), "full_writes_disabled");
        c.State.McpAllowFullWrites = true;
        Call("set_setting", new { id = "todo.paper_links", value = false });
        Check(!c.State.EnableTodoPaperLinks, "MCP ordinary writes share actual state with Native/Web.");
        c.State.McpEnabled = false;
        Throws<McpApiException>(() => Call("get_setting", new { id = "todo.paper_links" }), "mcp_disabled");
    }

    private static async Task PipeAndUnlinkBehavior()
    {
        var wrongTodoShape = new ModelContextProtocol.Protocol.CallToolRequestParams
        {
            Name = "add_todos",
            Arguments = new Dictionary<string, JsonElement>
            {
                ["paper_id"] = Json("paper"),
                ["todos"] = Json(new[] { "first", "second" })
            }
        };
        Check(
            McpBridge.TryDescribeInvalidToolArguments(
                wrongTodoShape,
                out var wrongTodoShapeMessage) &&
            wrongTodoShapeMessage.Contains(
                "invalid_params",
                StringComparison.Ordinal) &&
            wrongTodoShapeMessage.Contains(
                "todos[0]",
                StringComparison.Ordinal),
            "MCP binding errors identify the invalid collection item.");

        var missingTodoText = new ModelContextProtocol.Protocol.CallToolRequestParams
        {
            Name = "add_todos",
            Arguments = new Dictionary<string, JsonElement>
            {
                ["paper_id"] = Json("paper"),
                ["todos"] = Json(new[] { new { done = false } })
            }
        };
        Check(
            McpBridge.TryDescribeInvalidToolArguments(
                missingTodoText,
                out var missingTodoTextMessage) &&
            missingTodoTextMessage.Contains(
                "text",
                StringComparison.Ordinal),
            "MCP binding errors identify missing nested required fields.");

        var toolTarget = new McpTools(new McpPipeClient("unused"));
        var updateTool = ModelContextProtocol.Server.McpServerTool.Create(
            typeof(McpTools).GetMethod(nameof(McpTools.UpdateTodo))!,
            toolTarget);
        Check(
            updateTool.ProtocolTool.InputSchema
                .GetProperty("properties")
                .TryGetProperty("order", out _),
            "MCP update_todo schema exposes order.");

        var createNoteTool = ModelContextProtocol.Server.McpServerTool.Create(
            typeof(McpTools).GetMethod(nameof(McpTools.CreateNote))!,
            toolTarget);
        var createNoteTitleSchema = createNoteTool.ProtocolTool.InputSchema
            .GetProperty("properties")
            .GetProperty("title");
        Check(
            createNoteTitleSchema
                .GetProperty("description")
                .GetString()?
                .Contains("title.max_length", StringComparison.Ordinal) == true &&
            !createNoteTitleSchema.TryGetProperty("maxLength", out _),
            "MCP create_note schema describes the dynamic title limit without advertising a false fixed maxLength.");

        var validTodoShape = new ModelContextProtocol.Protocol.CallToolRequestParams
        {
            Name = "add_todos",
            Arguments = new Dictionary<string, JsonElement>
            {
                ["paper_id"] = Json("paper"),
                ["todos"] = Json(new[] { new { text = "first", done = false } })
            }
        };
        Check(
            !McpBridge.TryDescribeInvalidToolArguments(validTodoShape, out _),
            "MCP error translation leaves valid tool arguments alone.");

        var name = "PaperTodo.SettingsChecks." + Guid.NewGuid().ToString("N");
        var requests = new List<JsonElement>();
        McpApiHost? host = null;
        host = new McpApiHost(Dispatcher.CurrentDispatcher, request =>
        {
            var method = request.GetProperty("method").GetString();
            if (method == "get_workspace_binding")
                return new { token = "fixture-workspace" };
            if (method == "read_note_image")
            {
                requests.Add(request.Clone());
                return new { paper_id = "paper", image_id = "001", mime = "image/png", image_base64 = "AQID" };
            }
            requests.Add(request.Clone());
            if (method == "set_setting") host!.StopAfterResponse();
            return new { received = true };
        }, name);
        using (host)
        {
            host.Start();
            var tools = new McpTools(new McpPipeClient(name));
            await tools.UpdateTodo("paper", "todo", text: "short");
            Check(requests[^1].GetProperty("workspace_token").GetString() == "fixture-workspace",
                "The real pipe request did not carry its workspace binding.");
            Check(!requests[^1].GetProperty("params").TryGetProperty("linked_paper_id", out _), "Omitted link is omitted on the real pipe.");
            await tools.UpdateTodo("paper", "todo", order: 0);
            Check(requests[^1].GetProperty("params").GetProperty("order").GetInt32() == 0, "Todo order survives actual tool serialization.");
            await tools.UpdateTodo("paper", "todo", linked_paper_id: "note");
            Check(requests[^1].GetProperty("params").GetProperty("linked_paper_id").GetString() == "note", "Binding survives actual tool serialization.");
            await tools.UpdateTodo("paper", "todo", clear_linked_paper: true);
            Check(requests[^1].GetProperty("params").GetProperty("linked_paper_id").ValueKind == JsonValueKind.Null, "Unlink survives as explicit null on the real pipe.");
            var count = requests.Count;
            Throws<McpException>(() => tools.UpdateTodo("paper", "todo", linked_paper_id: "note", clear_linked_paper: true));
            Check(requests.Count == count, "Conflicting link arguments cause no request or mutation.");
            Check(typeof(McpTools).GetMethod("InsertNoteImage") is null,
                  "Base64 image insertion must not be exposed as a model-callable MCP tool.");
            var imageBlocks = await tools.ReadNoteImage("paper", "001");
            Check(requests[^1].GetProperty("method").GetString() == "read_note_image" &&
                  imageBlocks is [ModelContextProtocol.Protocol.TextContentBlock,
                      ModelContextProtocol.Protocol.ImageContentBlock image] &&
                  image.MimeType == "image/png" &&
                  image.DecodedData.ToArray().SequenceEqual(new byte[] { 1, 2, 3 }),
                "The MCP tool returns actual image content, not Base64 displayed as text.");
            await tools.ListSettings("todo");
            Check(requests[^1].GetProperty("params").GetProperty("category").GetString() == "todo", "MCP list category forwarded.");
            await tools.GetSetting("todo.paper_links");
            Check(requests[^1].GetProperty("params").GetProperty("id").GetString() == "todo.paper_links", "MCP stable ID forwarded.");
            var response = await tools.SetSetting("mcp.enabled", Json(false));
            Check(response.GetProperty("received").GetBoolean(), "Disabling the listener does not lose its committed response.");
            var listener = (Task)typeof(McpApiHost).GetField("_listenerTask", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;
            await listener.WaitAsync(TimeSpan.FromSeconds(5));
            Check(host.IsStopping, "Graceful stop has completed and no longer accepts new calls.");
        }
    }

    private static void Pump(Task task)
    {
        var frame = new DispatcherFrame();
        task.ContinueWith(_ => Application.Current.Dispatcher.BeginInvoke(() => frame.Continue = false), TaskScheduler.Default);
        Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }

    private static void WebBridges()
    {
        var root = Path.Combine(Path.GetTempPath(), "PaperTodo.SettingsJs." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var body = typeof(WebPaperBodySession).GetMethod("BuildBridgeScript", BindingFlags.NonPublic | BindingFlags.Static)!;
            var runtime = typeof(WebPluginRuntime).GetMethod("BuildBridgeScript", BindingFlags.NonPublic | BindingFlags.Static)!;
            var miniType = typeof(WebPaperBodySession).GetNestedTypes(BindingFlags.NonPublic).Single(t => t.GetMethod("BuildMiniBridgeScript", BindingFlags.NonPublic | BindingFlags.Static) != null);
            var mini = miniType.GetMethod("BuildMiniBridgeScript", BindingFlags.NonPublic | BindingFlags.Static)!;
            foreach (var (name, script) in new[] {
                ("body", (string)body.Invoke(null, ["https://settings.test", true])!),
                ("runtime", (string)runtime.Invoke(null, ["https://settings.test"])!),
                ("mini", (string)mini.Invoke(null, ["https://settings.test", true])!) })
            {
                var path = Path.Combine(root, name + ".js");
                File.WriteAllText(path, script);
                var start = new ProcessStartInfo("node") { UseShellExecute = false };
                start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "bridge-check.cjs"));
                start.ArgumentList.Add(path); start.ArgumentList.Add(name);
                using var process = Process.Start(start)!;
                Check(process.WaitForExit(15000) && process.ExitCode == 0, "Actual " + name + " bridge sends settings API requests and returns results.");
            }
        }
        finally { Directory.Delete(root, true); }
    }
}

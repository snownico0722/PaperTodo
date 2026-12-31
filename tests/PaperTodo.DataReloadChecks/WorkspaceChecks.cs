using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PaperTodo;
using PaperTodo.Plugin;

internal static partial class Program
{
    private static void WorkspaceStorageChecks()
    {
        var checks = new (string Name, Action Run)[]
        {
            ("explicit state field ownership and fail-closed inheritance", WorkspaceFieldScopeChecks),
            ("legacy main and numbered paths", WorkspacePathsAndLegacy),
            ("recover missing workspace numbers from readable core files", WorkspaceCatalogDiscovery),
            ("main catalog updates preserve content and fence old writers", WorkspaceMetadataWrites),
            ("main backup recovery persists before secondary activation", WorkspaceMainRecoveryBeforeSecondaryStart),
            ("follow-main overlay preserves dormant preferences and layout", WorkspaceInheritance),
            ("settings reads never stage a main-workspace recovery", WorkspaceSettingsReadDoesNotRecover),
            ("image recovery protection is per workspace", WorkspaceImageProtection),
            ("plugin detach flush is strict and recoverable", WorkspacePluginStores),
            ("bad startup workspace falls back without replacing it", WorkspaceStartupFallback),
            ("bad candidate cannot switch or mutate the active in-memory state", WorkspacePreviewDoesNotAcceptSource),
            ("inactive following state is released but reload updates its settings projection", WorkspaceSessionRelease)
        };
        foreach (var check in checks)
        {
            check.Run();
            Console.WriteLine("PASS workspace: " + check.Name);
        }
    }


    private static void WorkspaceFieldScopeChecks()
    {
        var actual = typeof(AppState).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.GetMethod != null && p.SetMethod?.IsPublic == true)
            .Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var roles = WorkspaceFieldScopes.Declared;
        var missing = actual.Except(roles.Keys, StringComparer.Ordinal).OrderBy(x => x).ToArray();
        var stale = roles.Keys.Except(actual, StringComparer.Ordinal).OrderBy(x => x).ToArray();
        Require(missing.Length == 0 && stale.Length == 0,
            "Every writable AppState field needs an explicit workspace scope. Missing: " +
            string.Join(", ", missing) + "; stale: " + string.Join(", ", stale));
        Require(!WorkspaceFieldScopes.Inherits("FutureUnclassifiedField"),
            "New state fields must default to local, not silently inherit main settings.");
        Require(roles[nameof(AppState.Workspaces)] == WorkspaceStateFieldScope.MainCatalog &&
                roles[nameof(AppState.Papers)] == WorkspaceStateFieldScope.LocalContent &&
                roles[nameof(AppState.DeepCapsuleSide)] == WorkspaceStateFieldScope.LocalLayout &&
                roles[nameof(AppState.DeepCapsuleQueueStartTopMargins)] == WorkspaceStateFieldScope.LocalLayout,
            "Main catalog, paper content and window geometry must be separately owned.");
        Require(roles[nameof(AppState.TodoTopBarShortcuts)] == WorkspaceStateFieldScope.LegacyMigration &&
                roles[nameof(AppState.NoteTopBarShortcuts)] == WorkspaceStateFieldScope.LegacyMigration,
            "Top-bar migration inputs need an explicit legacy classification.");
        Require(WorkspaceFieldScopes.Inherits(nameof(AppState.CustomFontEnabled)) &&
                new AppState().CustomFontEnabled,
            "Custom font enablement must default on and follow main workspace settings.");
        Require(new WorkspaceConfiguration().AutoGradientBackup &&
                !new WorkspaceConfiguration { AutoGradientBackup = false }.Normalized().AutoGradientBackup,
            "Automatic gradient backup must default on and preserve its global catalog preference.");
        Require(new AppState().HiddenTopBarShortcuts.Contains(PaperTopBarShortcuts.RunScript),
            "Run Script must be hidden by default while remaining user-configurable.");

        Require(WorkspaceFieldScopes.Inherits(nameof(AppState.DataMergeConflictPolicy)) &&
                WorkspaceFieldScopes.Inherits(nameof(AppState.McpAllowFullWrites)) &&
                WorkspaceFieldScopes.Inherits(nameof(AppState.McpAllowDeletes)) &&
                WorkspaceFieldScopes.Inherits(nameof(AppState.GlobalHotkeys)) &&
                WorkspaceFieldScopes.Inherits(nameof(AppState.DisabledPluginIds)),
            "Existing security-sensitive settings-follow behavior must remain explicit.");

        var main = new AppState
        {
            Theme = "dark",
            McpAllowFullWrites = true,
            DataMergeConflictPolicy = DataMergeConflictPolicies.External,
            PaperBackgroundBlendWithTheme = false,
            PaperBackgroundStretch = true,
            PaperBackgroundLayout = PaperBackgroundLayouts.BottomRight,
            Papers = [new PaperData { Title = "Main only" }]
        };
        main.GlobalHotkeys["test"] = "Ctrl+Shift+K";
        main.DisabledPluginIds.Add("disabled-on-main");
        main.DeepCapsuleQueueStartTopMargins["main|right"] = 30;
        var secondary = new AppState
        {
            Theme = "light",
            McpAllowFullWrites = false,
            Papers = [new PaperData { Title = "Secondary only" }],
            DeepCapsuleSide = DeepCapsuleSides.Left,
            Workspaces = new WorkspaceConfiguration { Enabled = true }
        };
        secondary.DeepCapsuleQueueStartTopMargins["secondary|left"] = 90;
        var snapshot = WorkspaceSettingsSnapshot.Capture(main);
        snapshot.ApplyTo(secondary);
        Require(secondary.Theme == "dark" && secondary.McpAllowFullWrites &&
                secondary.DataMergeConflictPolicy == DataMergeConflictPolicies.External &&
                !secondary.PaperBackgroundBlendWithTheme && secondary.PaperBackgroundStretch &&
                secondary.PaperBackgroundLayout == PaperBackgroundLayouts.BottomRight &&
                secondary.GlobalHotkeys["test"] == "Ctrl+Shift+K" &&
                secondary.DisabledPluginIds.SequenceEqual(["disabled-on-main"]),
            "Declared software settings did not inherit as before.");
        Require(secondary.Papers.Single().Title == "Secondary only" &&
                secondary.DeepCapsuleSide == DeepCapsuleSides.Left &&
                secondary.DeepCapsuleQueueStartTopMargins.Count == 1 &&
                secondary.DeepCapsuleQueueStartTopMargins.ContainsKey("secondary|left") &&
                secondary.Workspaces?.Enabled == true,
            "Independent paper, geometry or catalog leaked across workspace boundaries.");
        secondary.GlobalHotkeys["test"] = "Ctrl+Alt+L";
        secondary.DisabledPluginIds.Clear();
        Require(main.GlobalHotkeys["test"] == "Ctrl+Shift+K" &&
                main.DisabledPluginIds.SequenceEqual(["disabled-on-main"]),
            "Settings snapshot must not share mutable collections with the main AppState.");
    }

    private static void WorkspacePathsAndLegacy()
    {
        using var scope = new Scope();
        var catalog = new WorkspaceCatalog(scope.DirectoryPath, DurableAtomicFileWriter.Shared);
        var main = catalog.OpenInitial();
        main.BindPersistence();
        Require(main.Paths.Number == 1 && !catalog.Options.Enabled && !main.FollowsMain,
            "legacy workspace changed behavior");
        Require(!J(main.Store.SerializeState(main.State)).ContainsKey("workspaces"),
            "disabled legacy save added a catalog");
        for (var n = 1; n <= 5; n++)
        {
            var suffix = n == 1 ? "" : n.ToString(CultureInfo.InvariantCulture);
            var paths = catalog.PathsFor(n);
            Require(Path.GetFileName(paths.Data) == $"data{suffix}.json" &&
                Path.GetFileName(paths.Images) == $"note-assets{suffix}.lmdb" &&
                Path.GetFileName(paths.Backup) == $"data{suffix}.backup.json" &&
                Path.GetFileName(paths.PluginData) == $"data{suffix}", "wrong suffix placement");
            Require(ReferenceEquals(catalog.StoreFor(n), catalog.StoreFor(n)),
                "revisiting a slot created an independent writer lock/version");
        }
        Throws<ArgumentOutOfRangeException>(() => catalog.PathsFor(6));
        var options = new WorkspaceConfiguration
        {
            Enabled = true, Slots = [0, 1, 2, 3, 4, 5, 6], Active = 99
        }.Normalized();
        Require(options.SlotNumbers.SequenceEqual([1, 2, 3, 4, 5]) &&
                options.Active == 1 && options.FollowsMain(2) && !options.FollowsMain(1),
            "invalid slot IDs or follow default");
        Require(!File.Exists(Path.Combine(scope.DirectoryPath, "workspaces.json")), "unexpected separate catalog");
        var managed = new WorkspaceConfiguration
        {
            Enabled = true, Active = 4,
            Slots = [1, 3, 4], Names = new() { [3] = "开发" },
            TopBarNamePicker = true
        }.Normalized();
        Require(managed.SlotNumbers.SequenceEqual([1, 3, 4]) &&
                !managed.ContainsSlot(2) && managed.NextSlot(1) == 3 &&
                managed.NextSlot(4) == 1 && managed.DisplayName(3) == "开发" &&
                managed.DisplayName(1) == Strings.Format("WorkspaceSlotLabel", 1) &&
                managed.TopBarNamePicker,
            "noncontiguous named workspace catalog lost its membership or display mode");
        // Secondary 2 is unlisted. Exercise each core recovery source separately
        // so a lone backup or orphan cannot be mistaken for a brand-new slot.
        var secondFiles = catalog.PathsFor(2);
        foreach (var path in new[] { secondFiles.Data, secondFiles.Backup, secondFiles.Data + ".tmp",
                     secondFiles.Backup + ".tmp", secondFiles.Data + ".orphaned.test.tmp",
                     secondFiles.Backup + ".orphaned.test.tmp" })
        {
            File.WriteAllText(path, "retained");
            Require(catalog.FindNewWorkspaceSlot(catalog.Options) == 3 && File.ReadAllText(path) == "retained",
                "workspace creation must skip the unlisted core file " + Path.GetFileName(path));
            File.Delete(path);
        }
        Directory.CreateDirectory(secondFiles.PluginData);
        File.WriteAllText(secondFiles.Images, "existing auxiliary data");
        Require(catalog.FindNewWorkspaceSlot(catalog.Options) == 2, "auxiliary files alone must not reserve a slot");
        catalog.AdoptOptions(new WorkspaceConfiguration { Enabled = true, Slots = [1, 3, 4, 5] });
        File.WriteAllText(secondFiles.Backup, "retained");
        Require(catalog.FindNewWorkspaceSlot(catalog.Options) == 0 && !catalog.Options.ContainsSlot(2),
            "creation with retained files in the last unlisted slot must preserve the catalog");

        var deletedArtifacts = new[]
        {
            secondFiles.Data, secondFiles.Data + ".tmp",
            secondFiles.Backup, secondFiles.Backup + ".tmp",
            Path.Combine(scope.DirectoryPath, "data2conflict-sample.json"),
            Path.Combine(scope.DirectoryPath, "data2conflict-sample.diff.json.tmp"),
            Path.Combine(scope.DirectoryPath, "data2.failed_load.20260101.json"),
            Path.Combine(scope.DirectoryPath, "data2.backup.used_for_recovery.20260101.json"),
            Path.Combine(scope.DirectoryPath, "data2.json.orphaned.20260101.tmp"),
            Path.Combine(scope.DirectoryPath, "data2.backup.json.orphaned.20260101.tmp"),
            Path.Combine(scope.DirectoryPath, "data2.recovered.20260101.json")
        };
        foreach (var artifact in deletedArtifacts)
            File.WriteAllText(artifact, "to be deleted");
        Directory.CreateDirectory(secondFiles.PluginData);
        File.WriteAllText(Path.Combine(secondFiles.PluginData, "settings.json"), "plugin state");
        File.WriteAllText(secondFiles.Images, "image data");
        File.WriteAllText(secondFiles.Images + "-lock", "image lock");

        // Another workspace and a similarly prefixed filename must remain untouched.
        var otherWorkspaceArtifact = Path.Combine(scope.DirectoryPath, "data3.json.tmp");
        var similarlyNamedArtifact = Path.Combine(scope.DirectoryPath, "data20.json.tmp");
        File.WriteAllText(otherWorkspaceArtifact, "keep workspace 3");
        File.WriteAllText(similarlyNamedArtifact, "keep unrelated file");

        catalog.AdoptOptions(new WorkspaceConfiguration
        {
            Enabled = true, Slots = [1, 2]
        });
        var removed = catalog.Options.Normalized();
        removed.Slots = [1];
        catalog.AdoptOptions(removed);
        Require(!catalog.Options.ContainsSlot(2),
            "removed workspace still appears in the catalog");
        catalog.DeleteInactiveSlotFiles(2);
        Require(deletedArtifacts.All(file => !File.Exists(file)) &&
                !File.Exists(secondFiles.Images) && !File.Exists(secondFiles.Images + "-lock") &&
                !Directory.Exists(secondFiles.PluginData) &&
                File.Exists(catalog.PathsFor(1).Data) &&
                File.ReadAllText(otherWorkspaceArtifact) == "keep workspace 3" &&
                File.ReadAllText(similarlyNamedArtifact) == "keep unrelated file",
            "deleting a workspace left storage artifacts or affected other workspaces");
    }

    private static void WorkspaceCatalogDiscovery()
    {
        using var scope = new Scope();
        var mainDocument = scope.Read();
        mainDocument["workspaces"] = J("""{"enabled":true,"slots":[1],"names":{"2":"Study"}}""");
        scope.Write(mainDocument);
        var oldMain = File.ReadAllText(scope.Store.FilePath);
        var second = new WorkspacePaths(scope.DirectoryPath, 2);
        var third = new WorkspacePaths(scope.DirectoryPath, 3);
        var fourth = new WorkspacePaths(scope.DirectoryPath, 4);
        var fifth = new WorkspacePaths(scope.DirectoryPath, 5);
        const string empty = """{"papers":[]}""";
        const string backup = """{"papers":[{"id":"restored","content":"third workspace"}]}""";
        File.WriteAllText(second.Data, empty);
        File.WriteAllText(second.Data + ".orphaned.still-here.tmp", empty);
        File.WriteAllText(third.Data, "{}");
        File.WriteAllText(third.Backup, backup);
        Directory.CreateDirectory(fourth.PluginData);
        File.WriteAllText(fourth.Images, "images alone");
        File.WriteAllText(fifth.Data + ".tmp", empty);

        WorkspaceCatalog Start() => new(scope.DirectoryPath, DurableAtomicFileWriter.Shared);
        var catalog = Start();
        var main = catalog.OpenInitial();
        Require(main.Paths.Number == 1 && main.State.Workspaces == catalog.Options &&
                catalog.Options.SlotNumbers.SequenceEqual([1, 2, 3]) &&
                catalog.Options.DisplayName(2) == "Study" &&
                catalog.Options.DisplayName(3) == Strings.Format("WorkspaceSlotLabel", 3) &&
                catalog.FindNewWorkspaceSlot(catalog.Options) == 4,
            "an older main catalog did not recover both secondary slots before creation");
        Require(File.ReadAllText(scope.Store.FilePath) == oldMain &&
                File.Exists(second.Data + ".orphaned.still-here.tmp") &&
                File.ReadAllText(third.Data) == "{}" && File.ReadAllText(third.Backup) == backup &&
                !catalog.StoreFor(3).NeedsStartupRecoverySave && File.Exists(fifth.Data + ".tmp"),
            "catalog discovery wrote a file, cleaned a temporary source or staged recovery");
        var reopened = catalog.Open(3, catalog.Options, main.State);
        Require(reopened.State.Papers.Single().Content == "third workspace" &&
                reopened.Store.NeedsStartupRecoverySave,
            "opening the rediscovered slot failed to recover its own paper from the fixed backup");

        File.Delete(third.Data);
        File.WriteAllText(fourth.Data, "{}");
        var external = scope.Store.ReloadExternalState(2).State!;
        external.Workspaces!.Enabled = false;
        catalog.AcceptReload(main, external);
        Require(catalog.Options.SlotNumbers.SequenceEqual([1, 2, 3]) && !catalog.Options.Enabled &&
                catalog.Options.Active == 1 && catalog.FindNewWorkspaceSlot(catalog.Options) == 0 &&
                File.ReadAllText(fourth.Data) == "{}",
            "reload must accept a backup-only slot, respect explicit disable and reserve incomplete slots");
        mainDocument.Remove("workspaces");
        scope.Write(mainDocument);
        using (var locked = new FileStream(second.Data, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            File.WriteAllText(second.Backup, empty);
            var legacy = Start();
            Require(legacy.OpenInitial().Paths.Number == 1 && legacy.Options.Enabled &&
                    legacy.Options.SlotNumbers.SequenceEqual([1, 3]),
                "a locked primary must keep its slot unavailable without blocking a later backup-only slot");
        }
        var retried = Start();
        Require(retried.Options.SlotNumbers.SequenceEqual([1, 2, 3]),
            "an unlocked workspace must reappear when the catalog is next loaded");
        retried.DeleteInactiveSlotFiles(2);
        Require(Start().Options.SlotNumbers.SequenceEqual([1, 3]),
            "discovering old files must not resurrect a workspace after its files were deleted");
    }

    private static void WorkspaceMetadataWrites()
    {
        using var scope = new Scope();
        var source = scope.Read();
        // This note was legal under a higher limit before the user reset it.
        var existingNote = new string('x', PaperWindow.NoteTextMaxLength + 1);
        source["papers"]![0]!["content"] = existingNote;
        source["futureExtension"] = J("{\"keep\":123}");
        scope.Write(source);
        var options = new WorkspaceConfiguration { Enabled = true, Slots = [1, 2, 3, 4, 5], Active = 3 };
        scope.Store.UpdateWorkspaceConfiguration(options, 5);
        scope.Store.SaveJsonAsync(scope.BaselineJson, 4).GetAwaiter().GetResult();
        var saved = scope.Read();
        Require(JsonNode.DeepEquals(saved["papers"], source["papers"]) &&
            JsonNode.DeepEquals(saved["futureExtension"], source["futureExtension"]),
            "catalog update overwrote main papers/unknown properties");
        Require(saved["workspaces"]!["active"]!.GetValue<int>() == 3, "old async save undid catalog");
        Throws<InvalidOperationException>(() =>
            new StateStore(scope.DirectoryPath, DurableAtomicFileWriter.Shared, 2)
                .UpdateWorkspaceConfiguration(options, 6));
        var bytes = File.ReadAllBytes(scope.Store.FilePath);
        var failed = new StateStore(scope.DirectoryPath, new DurableAtomicFileWriter((stage, _) =>
        {
            if (stage == DurableAtomicWriteStage.BeforeReplace) throw new IOException("injected catalog failure");
        }));
        Throws<IOException>(() => failed.UpdateWorkspaceConfiguration(
            new WorkspaceConfiguration { Enabled = true, Slots = [1, 2], Active = 2 }, 7));
        Require(File.ReadAllBytes(scope.Store.FilePath).SequenceEqual(bytes), "failed catalog write replaced main");

        Require(File.Exists(scope.Store.FilePath + ".tmp"), "the interrupted catalog write did not leave a temp");
        File.Delete(scope.Store.FilePath);
        var restoredStore = new StateStore(scope.DirectoryPath, DurableAtomicFileWriter.Shared);
        var restored = restoredStore.Load();
        Require(restoredStore.NeedsStartupRecoverySave && restored.Workspaces?.Active == 2 &&
                restored.Papers[0].Content == existingNote,
            "the only complete temporary snapshot was rejected after the note limit decreased");
        restoredStore.SaveJsonSync(restoredStore.SerializeState(restored), 8);
        Require(restoredStore.Load().Papers[0].Content == existingNote,
            "committing the recovered snapshot lost its long note");
    }

    private static void WorkspaceMainRecoveryBeforeSecondaryStart()
    {
        using var scope = new Scope();
        var main = scope.Store.Load();
        main.Workspaces = new() { Enabled = true, Slots = [1, 2, 3], Active = 2 };
        main.Papers[0].Content = "main content must survive recovery";
        scope.Store.SaveJsonSync(scope.Store.SerializeState(main), 2);
        Require(scope.Store.TryRefreshBackupFromPrimary(), "main recovery test needs a valid backup");
        var secondary = new StateStore(scope.DirectoryPath, DurableAtomicFileWriter.Shared, 2);
        var secondState = NewState();
        secondState.Papers[0].Content = "secondary independent content";
        secondary.SaveJsonSync(secondary.SerializeState(secondState), 1);
        var originalSecondary = File.ReadAllBytes(secondary.FilePath);
        File.WriteAllText(scope.Store.FilePath, "{corrupt main");

        var catalog = new WorkspaceCatalog(scope.DirectoryPath, DurableAtomicFileWriter.Shared);
        var active = catalog.OpenInitial();
        Require(active.Paths.Number == 2 && catalog.StartupError == null &&
                !catalog.MainStore.NeedsStartupRecoverySave,
            "starting a numbered workspace left the main workspace recovery pending");
        var recoveredMain = J(File.ReadAllText(catalog.MainStore.FilePath));
        Require(recoveredMain["workspaces"]!["active"]!.GetValue<int>() == 2 &&
                Str(recoveredMain["papers"]![0]!["content"]) == "main content must survive recovery" &&
                Directory.GetFiles(scope.DirectoryPath, "data.failed_load.*.json").Length == 0 &&
                Directory.GetFiles(scope.DirectoryPath, "data.backup.used_for_recovery.*.json").Length == 0 &&
                File.ReadAllBytes(secondary.FilePath).SequenceEqual(originalSecondary),
            "main recovery lost the selected slot, saved content, or added redundant copies");

        var next = catalog.Options.Normalized();
        next.Active = 3;
        catalog.AdoptOptions(next);
        catalog.SaveOptions(3);
        Require(J(File.ReadAllText(catalog.MainStore.FilePath))["workspaces"]!["active"]!.GetValue<int>() == 3,
            "restored main catalog could not accept a subsequent workspace switch");
    }

    private static void WorkspaceSettingsReadDoesNotRecover()
    {
        foreach (var missing in new[] { false, true })
        {
            using var scope = new Scope();
            var state = NewState();
            state.Workspaces = new() { Enabled = true, Slots = [1, 2, 3], FollowMainSettings = new() { [2] = false } };
            scope.Store.SaveJsonSync(scope.Store.SerializeState(state), 2);
            var prompts = 0;
            var catalog = new WorkspaceCatalog(scope.DirectoryPath, DurableAtomicFileWriter.Shared, (_, _) =>
            {
                prompts++;
                return WorkspaceRecoveryChoice.Restore;
            });
            catalog.OpenInitial();
            var current = catalog.Open(2, catalog.Options);
            var next = catalog.Options.Normalized();
            next.FollowMainSettings[2] = true;
            WriteHistoryFixture(scope.DirectoryPath, DateTime.UtcNow, ("data.json", scope.Store.SerializeState(state)));
            File.WriteAllText(scope.Store.BackupPath, "{broken backup");
            if (missing) File.Delete(scope.Store.FilePath);
            else File.WriteAllText(scope.Store.FilePath, "{broken main");

            Throws<StateRecoveryException>(() => catalog.PreviewSettingsChange(current, next));
            Throws<StateRecoveryException>(() => catalog.Open(3, next));
            Require(prompts == 0 && !catalog.MainStore.NeedsStartupRecoverySave &&
                    !current.FollowsMain && (missing ? !File.Exists(scope.Store.FilePath) :
                        File.ReadAllText(scope.Store.FilePath) == "{broken main"),
                "settings-only read prompted, staged recovery or replaced main");

            var recovered = catalog.Open(1, catalog.Options);
            Require(prompts == 1 && recovered.Store.NeedsStartupRecoverySave,
                "actual main entry failed to offer historical recovery");
            recovered.Store.SaveJsonSync(recovered.Store.SerializeState(recovered.State), 3);
            var preview = catalog.PreviewSettingsChange(current, next);
            Require(preview.Session.FollowsMain && prompts == 1 && !catalog.MainStore.NeedsStartupRecoverySave,
                "settings inheritance did not resume after main recovery committed");
        }
    }

    private static void WorkspaceInheritance()
    {
        using var scope = new Scope();
        var main = scope.Store.Load();
        main.Theme = "dark";
        main.MaxTitleLength = 20;
        main.UseCapsuleMode = main.UseDeepCapsuleMode = true;
        main.McpEnabled = main.McpAllowFullWrites = true;
        main.Workspaces = new() { Enabled = true, Slots = [1, 2, 3] };
        main.DeepCapsuleQueueStartTopMargins[@"\\.\DISPLAY1|left"] = 55;
        scope.Store.SaveJsonSync(scope.Store.SerializeState(main), 2);
        var secondaryStore = new StateStore(scope.DirectoryPath, DurableAtomicFileWriter.Shared, 2);
        var own = NewState();
        own.Theme = "light";
        own.MaxTitleLength = 2;
        own.UseCapsuleMode = own.UseDeepCapsuleMode = false;
        own.McpEnabled = own.McpAllowFullWrites = false;
        own.DeepCapsuleQueueStartTopMargins[@"\\.\DISPLAY1|right"] = 177;
        own.Papers[0].Title = "long title";
        own.Papers[0].IsCollapsed = true;
        secondaryStore.SaveJsonSync(secondaryStore.SerializeState(own), 1);
        var catalog = new WorkspaceCatalog(scope.DirectoryPath, DurableAtomicFileWriter.Shared);
        _ = catalog.OpenInitial();
        var session = catalog.Open(2, catalog.Options);
        session.BindPersistence();
        Require(session.State.Theme == "dark" && session.State.McpEnabled && session.State.McpAllowFullWrites,
            "main software settings were not inherited");
        Require(session.State.Papers[0].Title == "long title" && session.State.Papers[0].IsCollapsed,
            "dormant settings normalized/truncated content before inheritance");
        Require(!session.State.DeepCapsuleQueueStartTopMargins.Values.Contains(55) &&
            session.State.DeepCapsuleQueueStartTopMargins.Values.Contains(177), "main layout leaked into secondary");
        session.State.Papers[0].Content = "secondary edit";
        var projected = J(session.Store.SerializeState(session.State));
        Require(Str(projected["theme"]) == "light" && !projected["mcpEnabled"]!.GetValue<bool>(),
            "saving inherited state overwrote dormant preferences");
        Require(Str(projected["papers"]![0]!["content"]) == "secondary edit" && !projected.ContainsKey("workspaces"),
            "projection lost content or wrote a second catalog");
        session.Store.SaveJsonSync(projected.ToJsonString(), 4);
        var independent = catalog.Options.Normalized(); independent.FollowMainSettings[2] = false;
        var (preview, effectiveSettings) = catalog.PreviewSettingsChange(session, independent);
        var effective = new AppState();
        effectiveSettings.ApplyTo(effective);
        Require(ReferenceEquals(preview.State, session.State) && !preview.FollowsMain &&
                effective.Theme == "light" && !effective.McpEnabled,
            "changing inheritance duplicated the live workspace or lost its independent preferences");
        var next = catalog.Open(2, independent);
        next.BindPersistence();
        Require(next.State.Theme == "light" && !next.State.McpEnabled && !next.FollowsMain,
            "unfollow did not restore independent settings");
        Require(next.State.MaxTitleLength == 2 && next.State.Papers[0].Title == "long title",
            "reopening with a smaller independent display limit truncated the persisted title");
        var previousInjectionPath = UserInjection.FilePath;
        var injectionPath = Path.Combine(scope.DirectoryPath, "user.json");
        File.WriteAllText(injectionPath, "{\"newPaper.todo.widthDip\":400,\"newPaper.todo.heightDip\":500}");
        UserInjection.LoadStartup(injectionPath);
        var newSlot = catalog.Open(3, catalog.Options);
        Require(newSlot.State.Papers.Count == 1 && newSlot.State.Papers[0].Content.Length == 0 &&
            newSlot.State.Papers[0].Id != main.Papers[0].Id, "new workspace copied main content");
        Require(newSlot.State.Papers[0].Width == 400 && newSlot.State.Papers[0].Height == 500,
            "a new workspace's blank paper must adopt the global initial dimensions");
        // New slots always start with main settings, even when they are
        // immediately independent and are entered from another secondary slot.
        var independentNew = catalog.Options.Normalized();
        independentNew.FollowMainSettings[3] = false;
        var fromMain = catalog.Open(3, independentNew, main);
        var fromSecondary = catalog.Open(3, independentNew);
        Require(!fromMain.FollowsMain && !fromSecondary.FollowsMain &&
                fromMain.State.Theme == "dark" && fromSecondary.State.Theme == "dark" &&
                fromMain.State.MaxTitleLength == 20 && fromSecondary.State.MaxTitleLength == 20 &&
                fromMain.State.McpEnabled && fromSecondary.State.McpEnabled,
            "independent new slot did not use consistent main-workspace initial settings");
        newSlot.State.Papers[0].Width = 360;
        newSlot.State.Papers[0].Height = 420;
        newSlot.BindPersistence();
        newSlot.Store.SaveJsonSync(newSlot.Store.SerializeState(newSlot.State), 5);
        var reopened = catalog.Open(3, catalog.Options);
        Require(reopened.State.Papers[0].Width == 360 && reopened.State.Papers[0].Height == 420,
            "new-paper overrides must not replace a saved workspace's paper dimensions");
        UserInjection.LoadStartup(previousInjectionPath);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference BindRetiredWorkspace(WorkspaceCatalog catalog)
    {
        var session = catalog.Open(2, catalog.Options);
        session.BindPersistence();
        return new WeakReference(session.State);
    }

    private static void WorkspaceSessionRelease()
    {
        using var scope = new Scope();
        var secondary = new StateStore(scope.DirectoryPath, DurableAtomicFileWriter.Shared, 2);
        secondary.SaveJsonSync(secondary.SerializeState(NewState()), 1);
        var catalog = new WorkspaceCatalog(scope.DirectoryPath, DurableAtomicFileWriter.Shared);
        _ = catalog.OpenInitial();
        var retired = BindRetiredWorkspace(catalog);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        Require(!retired.IsAlive, "cached writer retained the entire inactive workspace state");
        var session = catalog.Open(2, catalog.Options);
        session.BindPersistence();
        var incoming = NewState(); incoming.Theme = "light";
        var effective = catalog.AcceptReload(session, incoming);
        StateReloadModels.Apply(session.State, effective);
        Require(Str(J(session.Store.SerializeState(session.State))["theme"]) == "light",
            "reload kept a stale independent-settings projection");
        GC.KeepAlive(catalog);
    }

    private static void WorkspaceFollowingMergeBaseline()
    {
        // A following workspace uses the main title limit, not its dormant
        // independent preference. Both merge inputs must use the same rules.
        using var scope = new Scope();
        var main = scope.Store.Load();
        main.MaxTitleLength = 20;
        scope.Store.SaveJsonSync(scope.Store.SerializeState(main), 2);
        var secondary = new StateStore(scope.DirectoryPath, DurableAtomicFileWriter.Shared, 2);
        var own = NewState();
        own.MaxTitleLength = 6;
        own.Papers[0].Title = "ABCDEFGHIJ";
        secondary.SaveJsonSync(secondary.SerializeState(own), 1);
        var baselineJson = File.ReadAllText(secondary.FilePath);

        var catalog = new WorkspaceCatalog(scope.DirectoryPath, DurableAtomicFileWriter.Shared);
        _ = catalog.OpenInitial();
        var session = catalog.Open(2, catalog.Options);
        session.BindPersistence();
        Require(session.FollowsMain && session.State.MaxTitleLength == 20 &&
                session.State.Papers[0].Title == "ABCDEFGHIJ",
            "Fixture did not retain the full title under inherited settings.");

        var external = J(baselineJson);
        external["papers"]![0]!["title"] = "KLMNOPQRST";
        File.WriteAllText(secondary.FilePath, external.ToJsonString());
        var preview = session.Store.PreviewExternalMerge(session.State, 2, baselineJson);
        Require(preview.State != null && preview.Conflicts is { Count: 0 } &&
                preview.State.Papers[0].Title == "KLMNOPQRST",
            "Dormant title limit created a fake conflict or rejected an external-only edit.");
        Require(Str(J(File.ReadAllText(secondary.FilePath))["papers"]![0]!["title"]) == "KLMNOPQRST",
            "The merge preview unexpectedly rewrote the external document.");
        Console.WriteLine("PASS following workspace uses effective title settings for merge baseline.");
    }

    private static void WorkspaceImageProtection()
    {
        using var scope = new Scope();
        var first = NewState(); first.Papers[0].Content = "![main](i:101)";
        scope.Store.SaveJsonSync(scope.Store.SerializeState(first), 2);
        var second = NewState(); second.Papers[0].Content = "![second](i:202)";
        var store2 = new StateStore(scope.DirectoryPath, DurableAtomicFileWriter.Shared, 2);
        store2.SaveJsonSync(store2.SerializeState(second), 1);
        File.WriteAllText(Path.Combine(scope.DirectoryPath, "dataconflict-a.json"),
            scope.Store.SerializeState(first));
        var archive2 = NewState(); archive2.Papers[0].Content = "![archived](i:303)";
        File.WriteAllText(Path.Combine(scope.DirectoryPath, "data2conflict-a.json"),
            store2.SerializeState(archive2));
        Require(scope.Store.TryCollectProtectedImageIds(first, out var mainIds) &&
            mainIds.Contains("101") && !mainIds.Contains("303"), "main scanned secondary image archives");
        Require(store2.TryCollectProtectedImageIds(second, out var secondaryIds) &&
            secondaryIds.Contains("303") && !secondaryIds.Contains("101"), "secondary scanned main archives");
        Require(store2.TryRefreshBackupFromPrimary() && File.Exists(Path.Combine(scope.DirectoryPath, "data2.backup.json")),
            "secondary backup used main filename");

        var missingImagePath = Path.Combine(scope.DirectoryPath, "note-assets-missing.lmdb");
        using var missingImages = new NoteImageStore(missingImagePath, 2);
        missingImages.Load();
        missingImages.ProtectPersistedImageReferences(second, secondaryIds);
        Require(missingImages.IsWriteDisabled && !File.Exists(missingImagePath) &&
                !missingImages.TryGetEncodedImageBytes("202", out _, out _),
            "missing image database must stay untouched and reject unsafe image writes");
        var missingFailure = CheckImageStoreFailure(missingImages, 2, "ImageStoreMissing", "ImageStoreOperationProtect");

        // An unrelated missing picture is NOT a reason to disable a healthy LMDB.
        using var partialImages = new NoteImageStore(Path.Combine(scope.DirectoryPath, "note-assets-partial.lmdb"));
        partialImages.Load();
        Require(partialImages.ImportBitmapSource("note-a", WorkspaceBitmap(255, 0)).Id == "001",
            "image fixture did not start at the first ID");
        var protectedWithGap = new HashSet<string>(secondaryIds, StringComparer.Ordinal) { "002" };
        partialImages.ProtectPersistedImageReferences(second, protectedWithGap);
        Require(!partialImages.IsWriteDisabled &&
                partialImages.ImportBitmapSource("note-a", WorkspaceBitmap(0, 255)).Id == "003",
            "a dangling image ID was reused or blocked all healthy image imports");

        var missingSource = Throws<InvalidOperationException>(() =>
            missingImages.CopyImageReferencesTo(partialImages, "note-a", second.Papers[0].Content));
        var missingTarget = Throws<InvalidOperationException>(() =>
            partialImages.CopyImageReferencesTo(missingImages, "note-b", MarkdownImageReferences.CreateReference("001")));
        Require(missingSource.Message == missingFailure.Message && missingTarget.Message == missingFailure.Message &&
                !File.Exists(missingImagePath),
            "a cross-workspace copy did not identify the missing database on the failing side");

        // A genuinely new, empty workspace must still be allowed to create its first LMDB.
        var freshImagePath = Path.Combine(scope.DirectoryPath, "note-assets-fresh.lmdb");
        using var freshImages = new NoteImageStore(freshImagePath);
        freshImages.Load();
        var freshStore = new StateStore(scope.DirectoryPath, DurableAtomicFileWriter.Shared, 3);
        var fresh = freshStore.Load();
        Require(freshStore.TryReadProtectedImageIds(fresh, out var freshIds),
            "a new workspace without a saved document did not yield a complete scan");
        freshImages.ProtectPersistedImageReferences(fresh, freshIds);
        Require(!freshImages.IsWriteDisabled &&
                freshImages.ImportBitmapSource("note-a", WorkspaceBitmap(255, 0)).Id == "001" &&
                File.Exists(freshImagePath),
            "a fresh workspace was mistaken for missing historical image data");
        var retained = freshImages.ImportBitmapSource("note-a", WorkspaceBitmap(0, 255));
        freshImages.CollectUnprotectedImages(new HashSet<string> { retained.Id });
        freshImages.Dispose();
        var existingImageBytes = File.ReadAllBytes(freshImagePath);
        using var copiedBeforeRefresh = new NoteImageStore(Path.Combine(scope.DirectoryPath, "copied-before-refresh.lmdb"));
        using var copiedBeforeWrite = new NoteImageStore(Path.Combine(scope.DirectoryPath, "copied-before-write.lmdb"));
        copiedBeforeRefresh.Load();
        copiedBeforeWrite.Load();
        File.Copy(freshImagePath, copiedBeforeRefresh.FilePath);
        File.Copy(freshImagePath, copiedBeforeWrite.FilePath);
        copiedBeforeRefresh.ProtectPersistedImageReferences(fresh, freshIds);
        Require(copiedBeforeRefresh.IsWriteDisabled,
            "a reference refresh enabled writes to an unindexed image library");
        Throws<InvalidOperationException>(() =>
            copiedBeforeWrite.ImportBitmapSource("note-a", WorkspaceBitmap(255, 0)));
        Require(copiedBeforeWrite.IsWriteDisabled &&
                File.ReadAllBytes(copiedBeforeRefresh.FilePath).SequenceEqual(existingImageBytes) &&
                File.ReadAllBytes(copiedBeforeWrite.FilePath).SequenceEqual(existingImageBytes),
            "a missing-store write changed an existing image library before loading it");

        // Damaged records are explicitly abandoned rather than permanently stopping
        // cleanup for all healthy images in the same workspace.
        File.WriteAllText(Path.Combine(scope.DirectoryPath, "data2conflict-broken.json"), "{broken");
        Require(store2.TryCollectProtectedImageIds(second, out var stillProtected) &&
                stillProtected.Contains("303"),
            "a damaged legacy archive disabled the healthy workspace image scan");

        var recoveringStore = new StateStore(scope.DirectoryPath, DurableAtomicFileWriter.Shared, 4);
        File.WriteAllText(recoveringStore.BackupPath, recoveringStore.SerializeState(NewState()));
        File.WriteAllText(recoveringStore.FilePath, "{broken primary");
        var recovered = recoveringStore.Load();
        Require(recoveringStore.NeedsStartupRecoverySave &&
                !recoveringStore.TryCollectProtectedImageIds(recovered, out _) &&
                recoveringStore.TryReadProtectedImageIds(recovered, out var recoveredIds) &&
                recoveredIds.Count == 0,
            "pending recovery must allow read-only inspection while still blocking GC and ID reuse");

        var orphanPath = recoveringStore.FilePath + ".orphaned.test.tmp";
        var orphan = NewState();
        orphan.Papers[0].Content = "![older](i:001)";
        File.WriteAllText(orphanPath, recoveringStore.SerializeState(orphan), Encoding.UTF32);
        Require(recoveringStore.TryReadProtectedImageIds(recovered, out var oldIds) &&
                oldIds.Contains("001"), "read-only recovery scan missed an old image reference");
        var pendingImagePath = Path.Combine(scope.DirectoryPath, "note-assets4.lmdb");
        using var pendingImages = new NoteImageStore(pendingImagePath);
        pendingImages.Load();
        pendingImages.ProtectPersistedImageReferences(recovered, oldIds, recoveryPending: true);
        Require(pendingImages.IsWriteDisabled && pendingImages.NeedsRecoveryProtectionRefresh &&
                !File.Exists(pendingImagePath),
            "a missing image library with a recovery-only reference must stay untouched");
        pendingImages.ProtectPersistedImageReferences(recovered, oldIds);
        Require(pendingImages.IsWriteDisabled && !pendingImages.NeedsRecoveryProtectionRefresh,
            "a surviving image reference must keep the missing library protected after recovery");

        var damagedImagePath = Path.Combine(scope.DirectoryPath, "damaged-images.lmdb");
        File.WriteAllText(damagedImagePath, "{broken image database}");
        using var damagedImages = new NoteImageStore(damagedImagePath);
        damagedImages.Load();
        damagedImages.ProtectPersistedImageReferences(recovered, freshIds, recoveryPending: true);
        Require(damagedImages.IsWriteDisabled && !damagedImages.NeedsRecoveryProtectionRefresh,
            "rechecking image references must not clear a database load failure");
        CheckImageStoreFailure(damagedImages, 1, "ImageStoreInvalidDatabase", "ImageStoreOperationOpen");

        using (var lockedImages = new NoteImageStore(freshImagePath, 3))
        {
            using (var imageLock = new FileStream(freshImagePath, FileMode.Open, FileAccess.Read, FileShare.None))
                lockedImages.Load();
            // Releasing the lock alone cannot rebuild the index. Reopening the workspace does.
            CheckImageStoreFailure(lockedImages, 3, "ImageStoreBusy", "ImageStoreOperationOpen");
            lockedImages.Load();
            lockedImages.ProtectPersistedImageReferences(fresh, freshIds);
            Require(!lockedImages.IsWriteDisabled &&
                    lockedImages.TryGetEncodedImageBytes(retained.Id, out _, out _) &&
                    lockedImages.ImportBitmapSource("note-a", WorkspaceBitmap(255, 0)).Id != retained.Id,
                "reopening after a file lock failed to preserve the index and allow new images");
        }

        File.SetAttributes(freshImagePath, FileAttributes.ReadOnly);
        try
        {
            using var readOnlyImages = new NoteImageStore(freshImagePath, 3);
            readOnlyImages.Load();
            CheckImageStoreFailure(readOnlyImages, 3, "ImageStoreAccessDenied", "ImageStoreOperationOpen");
        }
        finally { File.SetAttributes(freshImagePath, FileAttributes.Normal); }

        using var lockedOrphan = new FileStream(orphanPath, FileMode.Open, FileAccess.Read, FileShare.None);
        Require(!recoveringStore.TryReadProtectedImageIds(recovered, out _),
            "an unreadable recovery source was mistaken for an empty reference set");
        using var uncertain = new NoteImageStore(pendingImagePath);
        uncertain.Load();
        uncertain.ProtectPersistedImageReferences(recovered, null);
        Require(uncertain.IsWriteDisabled && !File.Exists(pendingImagePath),
            "an incomplete scan must not permit recreating a missing image library");
    }

    private static InvalidOperationException CheckImageStoreFailure(
        NoteImageStore store, int workspace, string reasonKey, string operationKey)
    {
        var failure = Throws<InvalidOperationException>(() =>
            store.ImportBitmapSource("note-a", WorkspaceBitmap(255, 0)));
        var details = Strings.Format("ImageStoreFailureDetails", Strings.Get(reasonKey),
            workspace, Strings.Get(operationKey), store.FilePath);
        Require(store.IsWriteDisabled && failure.Message.StartsWith(details, StringComparison.Ordinal),
            "image store failure lost its reason, operation, workspace or path: " + failure.Message);
        if (failure.InnerException is LmdbException native)
            Require(failure.Message.EndsWith(Strings.Format("ImageStoreNativeErrorCode", native.ErrorCode),
                StringComparison.Ordinal), "image store failure lost its LMDB error code");
        return failure;
    }

    private static void WorkspacePluginStores()
    {
        using var scope = new Scope();
        var root = Path.Combine(scope.DirectoryPath, "plugins");
        using (var first = new PaperBodyPluginDataStore(root, 1))
        using (var second = new PaperBodyPluginDataStore(root, 2))
        {
            first.SavePaperState("fixture", "same-paper", 1, "{\"slot\":1}");
            second.SavePaperState("fixture", "same-paper", 1, "{\"slot\":2}");
            first.DetachForWorkspaceSwitch(); second.DetachForWorkspaceSwitch();
            Throws<ObjectDisposedException>(() => first.ReadPaperState("fixture", "same-paper"));
            first.ResumeAfterWorkspaceSwitch();
            Require(J(first.ReadPaperState("fixture", "same-paper").Json)["slot"]!.GetValue<int>() == 1,
                "rollback did not restore cached plugin state");
        }
        using var reopened = new PaperBodyPluginDataStore(root, 2);
        Require(J(reopened.ReadPaperState("fixture", "same-paper").Json)["slot"]!.GetValue<int>() == 2,
            "plugin workspace data was not isolated on disk");
        var fail = true;
        using var failing = new PaperBodyPluginDataStore(Path.Combine(scope.DirectoryPath, "failure"),
            new DurableAtomicFileWriter((stage, _) =>
            {
                if (fail && stage == DurableAtomicWriteStage.BeforeTempOpen) throw new IOException("injected plugin write");
            }));
        failing.SaveRuntimeState("fixture", 1, "{\"kept\":true}");
        Throws<IOException>(failing.DetachForWorkspaceSwitch);
        Require(J(failing.ReadRuntimeState("fixture").Json)["kept"]!.GetValue<bool>(),
            "failed plugin detach discarded unsaved data");
        fail = false; failing.DetachForWorkspaceSwitch(); failing.ResumeAfterWorkspaceSwitch();
    }

    private static void WorkspacePreviewDoesNotAcceptSource()
    {
        using var scope = new Scope();
        var seed = scope.Store.Load();
        seed.Workspaces = new() { Enabled = true, Slots = [1, 2], Active = 1 };
        scope.Store.SaveJsonSync(scope.Store.SerializeState(seed), 2);
        var catalog = new WorkspaceCatalog(scope.DirectoryPath, DurableAtomicFileWriter.Shared);
        var active = catalog.OpenInitial();
        active.BindPersistence();
        active.State.Papers[0].Content = "last saved local";
        active.Store.SaveJsonSync(active.Store.SerializeState(active.State), 3);

        // Another editor changes the source AFTER the outgoing workspace saved.
        var disk = scope.Read();
        disk["papers"]![0]!["content"] = "external editor";
        scope.Write(disk);
        var target = catalog.StoreFor(2);
        target.SaveJsonSync(target.SerializeState(NewState()), 1);
        Require(target.TryRefreshBackupFromPrimary(), "busy target fixture needs a backup");
        var rejected = false;
        using (var busy = new FileStream(target.FilePath, FileMode.Open,
            FileAccess.ReadWrite, FileShare.None))
        {
            try { _ = catalog.Open(2, catalog.Options, main: active.State); }
            catch (IOException) { rejected = true; }
        }
        Require(rejected, "The inaccessible target must not fall back to its backup or initialize empty.");
        Require(active.State.Papers[0].Content != "external editor",
            "previewing a rejected candidate changed the active live state");
        active.Store.SaveJsonSync(active.Store.SerializeState(active.State), 4);
        Require(Str(scope.Read()["papers"]![0]!["content"]) == active.State.Papers[0].Content,
            "candidate failure introduced an external-detection hold on ordinary saves");
    }

    private static void WorkspaceStartupFallback()
    {
        using var scope = new Scope();
        var state = scope.Store.Load();
        state.Workspaces = new() { Enabled = true, Slots = [1, 2, 3], Active = 2 };
        scope.Store.SaveJsonSync(scope.Store.SerializeState(state), 2);
        var path = Path.Combine(scope.DirectoryPath, "data2.json");

        File.WriteAllText(path, "{broken");
        var catalog = new WorkspaceCatalog(scope.DirectoryPath, DurableAtomicFileWriter.Shared,
            (_, time) => time == null ? WorkspaceRecoveryChoice.CreateEmpty : WorkspaceRecoveryChoice.Cancel);
        var rebuilt = catalog.OpenInitial();
        Require(rebuilt.Paths.Number == 2 && catalog.StartupError == null &&
                rebuilt.State.Papers.Count == 1 && rebuilt.State.Papers[0].Content.Length == 0 &&
                rebuilt.Store.NeedsStartupRecoverySave &&
                catalog.Options.Active == 2 && File.ReadAllText(path) == "{broken" &&
                !Directory.GetFiles(scope.DirectoryPath, "data2.failed_load.*.json").Any(),
            "unrecoverable secondary did not stage a blank workspace or wrote it prematurely");

        var returning = new WorkspaceCatalog(scope.DirectoryPath, DurableAtomicFileWriter.Shared,
            (_, time) => time == null ? WorkspaceRecoveryChoice.Fallback : WorkspaceRecoveryChoice.Cancel);
        var returned = returning.OpenInitial();
        Require(returned.Paths.Number == 1 && returning.Options.Active == 1 && returning.StartupError == null &&
                File.ReadAllText(path) == "{broken" &&
                new StateStore(scope.DirectoryPath, DurableAtomicFileWriter.Shared).Load().Workspaces!.Active == 1,
            "explicit startup fallback did not select healthy main or altered corrupt secondary");
        scope.Store.SaveJsonSync(scope.Store.SerializeState(state), 3);

        // Historical files, plugin data and a broken image library are not barriers
        // to creating a workspace whose primary and backup do not exist.
        File.Delete(path);
        var history = Path.Combine(scope.DirectoryPath, "data2conflict-history.json");
        File.WriteAllText(history, "{historical");
        var images = Path.Combine(scope.DirectoryPath, "note-assets2.lmdb");
        File.WriteAllText(images, "{not an image database");
        var pluginDir = Path.Combine(scope.DirectoryPath, "plugins", "data2");
        Directory.CreateDirectory(pluginDir);
        var missing = new WorkspaceCatalog(scope.DirectoryPath, DurableAtomicFileWriter.Shared);
        var blank = missing.OpenInitial();
        Require(blank.Paths.Number == 2 && blank.State.Papers.Count == 1 &&
                blank.State.Papers[0].Content.Length == 0 && missing.StartupError == null &&
                File.ReadAllText(history) == "{historical" &&
                File.ReadAllText(images) == "{not an image database" &&
                Directory.Exists(pluginDir),
            "historical files or unrelated resources prevented blank initialization");

        // A busy data file is not corrupt. Leave the user's selected slot recorded
        // and show the existing fallback notice; retry must load the same data.
        File.WriteAllText(path, scope.Store.SerializeState(NewState()));
        var original = File.ReadAllBytes(path);
        using (var busy = new FileStream(path, FileMode.Open,
            FileAccess.ReadWrite, FileShare.None))
        {
            var blocked = new WorkspaceCatalog(scope.DirectoryPath, DurableAtomicFileWriter.Shared);
            var fallback = blocked.OpenInitial();
            Require(fallback.Paths.Number == 1 && blocked.StartupError != null &&
                    blocked.Options.Active == 2,
                "busy secondary either reset the selected slot or bypassed the access error");
        }
        Require(File.ReadAllBytes(path).SequenceEqual(original), "busy workspace data changed");
        var retried = new WorkspaceCatalog(scope.DirectoryPath, DurableAtomicFileWriter.Shared);
        Require(retried.OpenInitial().Paths.Number == 2 && retried.StartupError == null,
            "retry after releasing the busy data file did not reopen the selected workspace");
    }

    private static int RunWorkspaceRecoveryImageFixture()
    {
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, LiveMarker)))
            throw new InvalidOperationException("Refusing workspace recovery image checks outside isolated fixture.");
        var result = 1;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Dispatcher.InvokeAsync(async () =>
        {
            AppController? controller = null;
            try
            {
                var main = NewState();
                main.UiLanguage = UiLanguages.English;
                main.PaperSkin = PaperSkins.Paper;
                main.DataMergeConflictPolicy = DataMergeConflictPolicies.Internal;
                main.Workspaces = new() { Enabled = true, Slots = [1, 2], Active = 2 };
                var mainWriter = new StateStore();
                mainWriter.SaveJsonSync(mainWriter.SerializeState(main), 1);

                var secondary = new StateStore(AppContext.BaseDirectory, DurableAtomicFileWriter.Shared, 2);
                var restored = NewState();
                restored.Papers[0].Content = "recovered text-only note";
                secondary.SaveJsonSync(secondary.SerializeState(restored), 1);
                Require(secondary.TryRefreshBackupFromPrimary(),
                    "secondary recovery fixture could not create a valid backup");
                File.WriteAllText(secondary.FilePath, "{corrupt secondary");
                var orphanPath = secondary.FilePath + ".orphaned.test.tmp";
                var orphan = NewState();
                orphan.Papers[0].Content = MarkdownImageReferences.CreateReference("041");
                File.WriteAllText(orphanPath, secondary.SerializeState(orphan));
                var imagePath = Path.Combine(AppContext.BaseDirectory, "note-assets2.lmdb");
                if (File.Exists(imagePath)) File.Delete(imagePath);

                controller = new AppController();
                Require(controller.WorkspaceNumber == 2,
                    "startup did not keep the selected secondary workspace");
                var activeStore = Field<StateStore>(controller, "_store");
                var images = Field<NoteImageStore>(controller, "_imageStore");
                Require(activeStore.NeedsStartupRecoverySave &&
                        File.ReadAllText(secondary.FilePath) == "{corrupt secondary" &&
                        File.Exists(orphanPath) && images.IsWriteDisabled && !File.Exists(imagePath),
                    "startup did not protect the orphan's image reference before committing recovery");
                await controller.StartAsync(createDefaultPaper: false);
                Require(!activeStore.NeedsStartupRecoverySave &&
                        activeStore.ReadCommittedWorkspaceState().Papers[0].Content == "recovered text-only note",
                    "secondary startup recovery was not committed by the startup save");
                Require(!File.Exists(orphanPath) && !images.IsWriteDisabled && !File.Exists(imagePath),
                    "the missing image store did not become writable after recovery retired its orphan");
                await ReloadImageProtectionChecks(controller, activeStore, images);
                var asset = images.ImportBitmapSource("note-a", WorkspaceBitmap(181, 73));
                Require(asset.Id == "001" && File.Exists(imagePath) &&
                        images.TryGetEncodedImageBytes(asset.Id, out _, out var bytes) && bytes.Length > 0,
                    "image writes did not work after secondary startup recovery");
                await MergeImageProtectionChecks(controller, activeStore, images, asset.Id);
                Console.WriteLine("PASS secondary startup rechecks missing image protection after recovery cleanup");
                result = 0;
            }
            catch (Exception ex) { result = 1; Console.Error.WriteLine(ex); }
            finally { controller?.Dispose(); app.Shutdown(); }
        });
        app.Run();
        return result;
    }

    private static async Task ReloadImageProtectionChecks(AppController controller, StateStore store, NoteImageStore images)
    {
        var original = File.ReadAllText(store.FilePath);
        var external = J(original);
        var missing = MarkdownImageReferences.CreateReference("005");
        LivePaper(external, "note-a")["content"] = missing;
        File.WriteAllText(store.FilePath, external.ToJsonString());
        Require(controller.PaperCommands.ReloadData(PaperOperationContext.Mcp()).Applied, "image reference reload rejected");
        await Until(() => !controller.IsDataReloading, "image reference reload");
        Require(controller.State.Papers.Single(paper => paper.Id == "note-a").Content.Contains(missing, StringComparison.Ordinal) &&
                images.IsWriteDisabled && !File.Exists(images.FilePath),
            "reload accepted an old image reference without protecting the missing image library");

        File.WriteAllText(store.FilePath, original);
        Require(controller.PaperCommands.ReloadData(PaperOperationContext.Mcp()).Applied, "text-only reload rejected");
        await Until(() => !controller.IsDataReloading, "text-only reload");
        Require(!images.IsWriteDisabled && !File.Exists(images.FilePath),
            "reload did not release missing-store protection after its last reference disappeared");
        Console.WriteLine("PASS explicit reload refreshes missing image library protection in both directions");
    }

    private static async Task MergeImageProtectionChecks(
        AppController controller, StateStore store, NoteImageStore images, string archivedId)
    {
        var acceptedId = images.ImportBitmapSource("note-a", WorkspaceBitmap(83, 171)).Id;
        var keepId = images.ImportBitmapSource("note-a", WorkspaceBitmap(19, 177)).Id;
        var keepIds = new HashSet<string> { keepId };
        images.CollectUnprotectedImages(keepIds);
        images.PrepareReusableImageNumbers(keepIds);
        Require(!images.TryGetAsset(archivedId, out _) && !images.TryGetAsset(acceptedId, out _),
            "merge fixture did not create reusable image numbers");

        var baseline = File.ReadAllText(store.FilePath);
        var external = J(baseline);
        var discardedReference = MarkdownImageReferences.CreateReference(archivedId);
        var acceptedReference = MarkdownImageReferences.CreateReference(acceptedId);
        LivePaper(external, "note-a")["content"] = discardedReference;
        external["papers"]!.AsArray().Add(new JsonObject { ["id"] = "note-merged", ["type"] = "note",
            ["content"] = acceptedReference, ["isVisible"] = false });
        var window = Field<Dictionary<string, PaperWindow>>(controller, "_windows")["note-a"];
        window.EnsureShellBuilt();
        Field<MarkdownTextBox>(window, "_noteBox").Text = "local body wins conflict";
        File.WriteAllText(store.FilePath, external.ToJsonString());
        Require(controller.PaperCommands.MergeData(PaperOperationContext.Mcp(), baseline).Outcome == "pending",
            "image reference merge rejected");
        await Until(() => !controller.IsDataReloading, "image reference merge");
        var result = controller.PaperCommands.GetDataReloadStatus().LastResult;
        Require(result is { Applied: true, Outcome: "conflict", ConflictDiffFile: not null },
            "image reference merge did not resolve and archive the conflict");
        var archive = J(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, result.ConflictDiffFile!)));
        Require(archive["conflicts"]!.AsArray().Any(entry => entry?["external"] is JsonValue value &&
                    value.TryGetValue<string>(out var text) && text == discardedReference) &&
                controller.State.Papers.Single(paper => paper.Id == "note-a").Content == "local body wins conflict" &&
                controller.State.Papers.Single(paper => paper.Id == "note-merged").Content == acceptedReference,
            "merge fixture did not keep one active reference and archive the discarded reference");
        Require(images.ImportBitmapSource("note-a", WorkspaceBitmap(29, 193)).Id == "004",
            "merge let a new image reuse a number referenced by the accepted document or conflict archive");
        Console.WriteLine("PASS merge reserves reusable image numbers referenced by accepted data and conflict archives");
    }

    private static int RunWorkspaceMissingImagesFixture()
    {
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, LiveMarker)))
            throw new InvalidOperationException("Refusing startup fallback checks outside isolated fixture.");
        var result = 1;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Dispatcher.InvokeAsync(async () =>
        {
            AppController? controller = null;
            try
            {
                var main = NewState();
                main.UiLanguage = UiLanguages.English;
                main.PaperSkin = PaperSkins.Paper;
                main.Workspaces = new()
                {
                    Enabled = true, Slots = [1, 2], Active = 2,
                    FollowMainSettings = new() { [2] = false }
                };
                var independent = NewState();
                independent.UiLanguage = UiLanguages.Japanese;
                independent.PaperSkin = PaperSkins.Mica;
                independent.Papers[0].Content = MarkdownImageReferences.CreateReference("999");
                var writer = new StateStore();
                writer.SaveJsonSync(writer.SerializeState(main), 1);
                var secondary = new StateStore(AppContext.BaseDirectory, DurableAtomicFileWriter.Shared, 2);
                secondary.SaveJsonSync(secondary.SerializeState(independent), 1);
                controller = new AppController();
                Require(controller.WorkspaceNumber == 2 &&
                        Field<WorkspaceCatalog>(controller, "_workspaceCatalog").StartupError == null,
                    "missing images incorrectly forced a secondary workspace back to main");
                Require(UiLanguages.EffectiveUiCulture.Name == UiLanguages.Japanese &&
                        controller.State.Papers[0].Content.Contains("i:999", StringComparison.Ordinal),
                    "missing images changed the selected workspace's language or note");
                var images = Field<NoteImageStore>(controller, "_imageStore");
                Require(images.IsWriteDisabled &&
                        !File.Exists(Path.Combine(AppContext.BaseDirectory, "note-assets2.lmdb")) &&
                        !images.TryGetEncodedImageBytes("999", out _, out _),
                    "startup recreated missing image history or claimed that broken image bytes existed");
                await controller.StartAsync(createDefaultPaper: false);
                Require(controller.WorkspaceNumber == 2, "startup discarded selected workspace after rendering");
                Console.WriteLine("PASS startup remains in secondary workspace with missing pictures and no unsafe image writes");
                result = 0;
            }
            catch (Exception ex) { result = 1; Console.Error.WriteLine(ex); }
            finally { controller?.Dispose(); app.Shutdown(); }
        });
        app.Run();
        return result;
    }

    private static int RunWorkspaceFixture(Func<Task> checks)
    {
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, LiveMarker)))
            throw new InvalidOperationException("Refusing workspace checks outside isolated fixture.");
        var result = 1;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Dispatcher.InvokeAsync(async () =>
        {
            try { await checks(); result = 0; }
            catch (Exception ex) { result = 1; Console.Error.WriteLine(ex); }
            finally { app.Shutdown(); }
        });
        app.Run();
        return result;
    }

    private static BitmapSource WorkspaceBitmap(byte red, byte blue) => BitmapSource.Create(
        2, 2, 96, 96, PixelFormats.Bgra32, null,
        new byte[] { blue, 0, red, 255, blue, 0, red, 255, blue, 0, red, 255, blue, 0, red, 255 }, 8);

    private static async Task WorkspaceSettingsInteractionChecks(AppController controller)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var build = typeof(AppController).GetMethod("BuildWorkspaceSettingsPage", flags)!;
        var cancelRename = typeof(AppController).GetMethod("CancelWorkspaceRenameOnPointer", flags)!;
        Grid Page() => (Grid)build.Invoke(controller, null)!;
        StackPanel Options(Grid page) => page.Children.OfType<StackPanel>()
            .Single(column => Grid.GetColumn(column) == 0).Children.OfType<StackPanel>().Single();
        Border Slot(Grid page) => Options(page).Children.OfType<Border>().Single(card =>
            AutomationProperties.GetAutomationId(card) == "WorkspaceSlot2");

        var original = controller.WorkspaceOptions.Normalized();
        var originalName = original.DisplayName(2);
        var page = Page();
        var window = new Window { Content = page, Width = 630, Height = 400, ShowInTaskbar = false };
        window.Show();
        var editingCard = Slot(page);
        var cardControls = LogicalDescendants(editingCard).ToArray();
        var rename = cardControls.OfType<Button>().Single(button =>
            AutomationProperties.GetAutomationId(button) == "WorkspaceRename2");
        var editor = cardControls.OfType<TextBox>().Single();
        async Task<Rect> RenameButtonBoundsAsync()
        {
            await window.Dispatcher.InvokeAsync(window.UpdateLayout, DispatcherPriority.ApplicationIdle);
            return rename.TransformToAncestor(editingCard).TransformBounds(new Rect(rename.RenderSize));
        }

        rename.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var shortNameButton = await RenameButtonBoundsAsync();
        editor.Text = "Weekly plans";
        var mediumNameButton = await RenameButtonBoundsAsync();
        Require(mediumNameButton.Left > shortNameButton.Left,
            $"the save button did not follow the name: {shortNameButton} -> {mediumNameButton}");
        editor.Text = new string('中', 16);
        Require(editor.Text == new string('中', 15), "fullwidth workspace names stop at 15 characters");
        editor.Text = new string('A', 31);
        Require(editor.Text == new string('A', 30), "ASCII workspace names stop at 30 halfwidth characters");
        editor.Text = new string('中', 10) + new string('a', 11);
        Require(editor.Text == new string('中', 10) + new string('a', 10),
            "workspace names enforce the combined halfwidth/fullwidth limit");
        editor.Text = new string('W', 48);
        Require(editor.Text == new string('W', 30), "long paste was not limited to 15 fullwidth units");
        editor.CaretIndex = 0;
        editor.SelectedText = "X";
        Require(editor.Text == new string('W', 30),
            "adding text to a full name must not delete the original suffix");
        var longNameButton = await RenameButtonBoundsAsync();
        Require(longNameButton.Top >= shortNameButton.Bottom,
            $"the save button did not wrap: {shortNameButton} -> {longNameButton}");
        cancelRename.Invoke(controller, [new Border()]);
        Require(editor.Visibility == Visibility.Collapsed &&
                controller.WorkspaceOptions.DisplayName(2) == originalName,
            "clicking outside a workspace name editor saved its draft");

        rename.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        editor.Text = "Confirmed workspace name";
        rename.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => controller.WorkspaceOptions.DisplayName(2) == "Confirmed workspace name",
            "workspace rename confirmation did not save");
        Require(controller.WorkspaceNumber == 1, "renaming a workspace unexpectedly switched it");
        window.Close();

        var card = Slot(Page());
        card.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(
            System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonUpEvent
        });
        Require(controller.WorkspaceNumber == 1, "selecting a workspace card switched without confirmation");
        var confirm = Options(Page()).Children.OfType<Button>().Single();
        Require(confirm.IsEnabled, "selecting a workspace card did not enable switch confirmation");
        confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Until(() => controller.WorkspaceNumber == 2 && !controller.IsWorkspaceSwitching,
            "confirmed settings switch did not reach the selected workspace");
        Require(await controller.SwitchWorkspaceAsync(1), "return after settings switch failed");
        Require(await controller.ChangeWorkspaceConfigurationAsync(original) &&
                controller.WorkspaceOptions.DisplayName(2) == originalName,
            "workspace settings test did not restore the previous name");
        Console.WriteLine("PASS workspace settings: rename cancel/confirm and explicit card switch confirmation");
    }

    private static ContextMenu PaperWorkspaceMenu(PaperWindow paper, bool edge = false) =>
        (ContextMenu)typeof(PaperWindow).GetMethod("BuildPaperContextMenu",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(paper, [edge])!;

    private static MenuItem WorkspaceMenuAction(ItemsControl menu, string id) =>
        ((ItemsControl?)menu.Items.OfType<MenuItem>().SingleOrDefault(item =>
                AutomationProperties.GetAutomationId(item) == "PaperWorkspace") ?? menu)
            .Items.OfType<MenuItem>().Single(item => AutomationProperties.GetAutomationId(item) == id);

    private static async Task WorkspaceCapsuleChecks()
    {
        var state = NewState();
        state.Workspaces = new() { Enabled = true, Slots = [1, 2] };
        state.UseCapsuleMode = state.UseDeepCapsuleMode = state.ExperimentalEdgeCapsuleHoverPreview = true;
        state.UseCapsuleCollapseAll = false;
        state.Papers.RemoveAll(p => p.Id != "note-a");
        state.Papers.Single().IsCollapsed = true;
        // The same paper ID in both workspaces must still have two distinct window lifetimes.
        foreach (var slot in new[] { 1, 2 })
        {
            var store = new StateStore(AppContext.BaseDirectory, DurableAtomicFileWriter.Shared, slot);
            store.SaveJsonSync(store.SerializeState(state), 1);
        }

        using var controller = new AppController();
        await controller.StartAsync(createDefaultPaper: false);
        var windows = Field<Dictionary<string, PaperWindow>>(controller, "_windows");
        var source = windows["note-a"];
        await Until(() => source.IsDeepCapsuleSlotVisible, "source capsule never appeared");
        await Field<Task>(controller, "_coreHistoryBackupTask");
        Require(source.TryGetEdgeCapsuleInteractiveGeometry(out var geometry), "missing source hit bounds");
        var hit = new DeviceScreenPoint(geometry.Bounds.Left + geometry.Bounds.Width / 2,
            geometry.Bounds.Top + geometry.Bounds.Height / 2);
        var host = Field<EdgeCapsuleHost>(source, "_edgeCapsuleHost");
        var input = Field<EdgeCapsuleHostCallbacks>(host, "_callbacks");

        // Enter the actual hover preview, then switch without depending on the desktop cursor
        // staying over it between Dispatcher turns. WorkspacePaperMenuChecks covers the menu route.
        typeof(AppController).GetMethod("OpenOrTransferEdgeCapsulePreview", Private)!
            .Invoke(controller, [source, hit]);
        Require(source.IsEdgeCapsulePreviewOpen && controller.IsEdgeCapsulePreviewOwner(source),
            "workspace switch did not start with a live preview");
        Require(await controller.SwitchWorkspaceAsync(2), "switch with preview open failed");
        var target = windows["note-a"];
        await Until(() => target.IsDeepCapsuleSlotVisible, "destination capsule never appeared");
        input.PointerPressed(hit);
        Require(!input.PointerReleased(hit), "the old capsule accepted a late click");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Require(source.IsClosed && !source.IsDeepCapsulePlaced && !host.IsVisible &&
                Field<EdgeCapsuleHost?>(source, "_edgeCapsuleHost") == null &&
                !source.HasEdgeCapsulePreviewContent, "closed paper retained or recreated its capsule");
        Require(!ReferenceEquals(target, source) && !target.IsClosed && target.IsDeepCapsuleSlotVisible,
            "stale input affected the same-ID destination capsule");

        // Also exercise reentrant arrangement after the host is gone but before dictionary removal.
        target.Closing += (_, _) => controller.ArrangeDeepCapsules();
        Require(await controller.SwitchWorkspaceAsync(1), "return from capsule workspace failed");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Require(target.IsClosed && !target.IsDeepCapsulePlaced && !target.IsDeepCapsuleSlotVisible,
            "reentrant arrangement restored a closing paper's slot");
        Console.WriteLine("PASS workspace capsules: open preview, late click, same-ID switch and reentrant layout");
    }

    private static async Task WorkspacePaperMenuChecks(AppController controller)
    {
        var original = controller.WorkspaceOptions.Normalized();
        var named = original.Normalized();
        named.Slots = [1];
        named.TopBarNamePicker = true;
        Require(await controller.ChangeWorkspaceConfigurationAsync(named), "could not enable the named selector");
        var state = controller.State;
        var savedShortcuts = (state.TopBarShortcutOrder.ToList(), state.TopBarPinnedCount,
            state.HiddenTopBarShortcuts.ToList());
        var windows = Field<Dictionary<string, PaperWindow>>(controller, "_windows");
        var paper = windows["note-a"];
        paper.EnsureShellBuilt();
        var savedWidth = paper.Width;
        controller.SetTopBarShortcutHidden(PaperTopBarShortcuts.Workspace, false);
        controller.MoveTopBarShortcut(PaperTopBarShortcuts.Workspace, pinned: true, destinationIndex: 0);
        paper.Width = Math.Max(savedWidth, 520);
        paper.Show();
        paper.UpdateLayout();
        await Dispatcher.Yield(DispatcherPriority.Background);
        var button = Field<Button>(paper, "_workspaceButton");

        MenuItem WorkspaceEntry(ContextMenu menu) => menu.Items.OfType<MenuItem>().Single(item =>
            AutomationProperties.GetAutomationId(item) == "PaperWorkspace");
        bool HasWorkspace(ContextMenu menu) => menu.Items.OfType<MenuItem>().Any(item =>
            AutomationProperties.GetAutomationId(item) == "PaperWorkspace");
        void RequireComplete(ItemsControl choices)
        {
            var slots = controller.WorkspaceOptions.SlotNumbers;
            var expected = slots.Select(n => "SwitchWorkspace" + n)
                .Concat(slots.Select(n => "MoveToWorkspace" + n)).Append("CreateWorkspace");
            Require(choices.Items.OfType<MenuItem>()
                    .Select(AutomationProperties.GetAutomationId).Where(id => !string.IsNullOrEmpty(id))
                    .SequenceEqual(expected),
                "workspace menu must expose switch, move and creation exactly once in every container");
            foreach (var slot in slots)
            {
                var current = slot == controller.WorkspaceNumber;
                foreach (var prefix in new[] { "SwitchWorkspace", "MoveToWorkspace" })
                {
                    var item = WorkspaceMenuAction(choices, prefix + slot);
                    Require(item.IsEnabled == !current &&
                            AutomationProperties.GetName(item) == controller.WorkspaceOptions.DisplayName(slot),
                        "workspace targets lost their full names or current-workspace disabled state");
                }
            }
            Require(WorkspaceMenuAction(choices, "CreateWorkspace").IsEnabled == (slots.Count < 5),
                "workspace creation did not respect the five-workspace limit");
        }

        Require(button.IsVisible && !HasWorkspace(PaperWorkspaceMenu(paper)),
            "expanded paper duplicated its visible title-bar workspace shortcut");
        RequireComplete(WorkspaceEntry(PaperWorkspaceMenu(paper, edge: true)));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var selector = Field<List<WeakReference<ContextMenu>>>(paper, "_themedContextMenus")
            .Select(reference => reference.TryGetTarget(out var menu) ? menu : null)
            .OfType<ContextMenu>().Last(menu => menu.IsOpen);
        await Until(() => selector.ActualWidth > 0, "named selector did not open");
        RequireComplete(selector);
        WorkspaceMenuAction(selector, "CreateWorkspace").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Until(() => controller.WorkspaceOptions.ContainsSlot(4) && !controller.IsWorkspaceSwitching,
            "named creation did not register the restored workspaces and create the next slot");
        Require(controller.WorkspaceNumber == 1 && ReferenceEquals(controller.State, state) &&
                selector.IsOpen && selector.IsKeyboardFocusWithin,
            "named creation switched workspace, closed the selector or lost its focus");
        RequireComplete(selector);
        selector.IsOpen = false;
        await Dispatcher.Yield(DispatcherPriority.Background);

        controller.MoveTopBarShortcut(PaperTopBarShortcuts.Workspace, pinned: false, destinationIndex: 0);
        Require(!button.IsVisible, "menu placement left the workspace button visible");
        var overflow = PaperWorkspaceMenu(paper);
        var workspace = WorkspaceEntry(overflow);
        RequireComplete(workspace);
        overflow.PlacementTarget = paper;
        overflow.IsOpen = true;
        await Until(() => overflow.ActualWidth > 0, "workspace submenu did not open");
        workspace = WorkspaceEntry(overflow);
        workspace.IsSubmenuOpen = true;
        WorkspaceMenuAction(workspace, "CreateWorkspace").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Until(() => controller.WorkspaceOptions.ContainsSlot(5) && !controller.IsWorkspaceSwitching,
            "submenu create action did not add a workspace");
        Require(controller.WorkspaceNumber == 1 && overflow.IsOpen && workspace.IsSubmenuOpen,
            "submenu creation switched workspaces or dismissed the menu");
        RequireComplete(workspace);
        overflow.IsOpen = false;
        await Dispatcher.Yield(DispatcherPriority.Background);

        var full = controller.WorkspaceOptions.Normalized();
        full.Slots = [1, 2, 3, 4, 5];
        full.Names[2] = "完整工作区名称";
        Require(await controller.ChangeWorkspaceConfigurationAsync(full), "could not fill the named selector");
        RequireComplete(WorkspaceEntry(PaperWorkspaceMenu(paper)));
        RequireComplete(WorkspaceEntry(PaperWorkspaceMenu(paper, edge: true)));
        controller.MoveTopBarShortcut(PaperTopBarShortcuts.Workspace, pinned: true, destinationIndex: 0);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        selector = Field<List<WeakReference<ContextMenu>>>(paper, "_themedContextMenus")
            .Select(reference => reference.TryGetTarget(out var menu) ? menu : null)
            .OfType<ContextMenu>().Last(menu => menu.IsOpen);
        RequireComplete(selector);
        selector.IsOpen = false;
        await Dispatcher.Yield(DispatcherPriority.Background);

        // Actual overflow, not the saved pin setting, determines menu availability.
        state.TopBarPinnedCount = PaperTopBarShortcuts.All.Count;
        paper.UpdateTopBarNewPaperButtons();
        paper.Width = Math.Max(paper.MinWidth, 160);
        paper.UpdateLayout();
        await Dispatcher.Yield(DispatcherPriority.Background);
        Require(!button.IsVisible && HasWorkspace(PaperWorkspaceMenu(paper)),
            "a narrow paper lost its pinned workspace action instead of moving it into the menu");
        controller.SetTopBarShortcutHidden(PaperTopBarShortcuts.Workspace, true);
        Require(!HasWorkspace(PaperWorkspaceMenu(paper, edge: true)),
            "edge workspace fallback ignored the explicit Hide preference");

        state.TopBarShortcutOrder = savedShortcuts.Item1;
        state.TopBarPinnedCount = savedShortcuts.Item2;
        state.HiddenTopBarShortcuts = savedShortcuts.Item3;
        paper.Width = savedWidth;
        paper.UpdateTopBarNewPaperButtons();
        WorkspaceMenuAction(PaperWorkspaceMenu(paper, edge: true), "SwitchWorkspace2")
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Until(() => controller.WorkspaceNumber == 2 && !controller.IsWorkspaceSwitching,
            "workspace submenu switch action did not switch the full workspace");
        Require(await controller.SwitchWorkspaceAsync(1) &&
                await controller.ChangeWorkspaceConfigurationAsync(original),
            "workspace menu test could not restore its original workspace");
        Console.WriteLine("PASS workspace menus: visible-entry deduplication, edge fallback, shared actions and creation");
    }

    private static async Task WorkspacePaperMoveChecks(AppController controller)
    {
        var catalog = Field<WorkspaceCatalog>(controller, "_workspaceCatalog");
        var source = Field<StateStore>(controller, "_store");
        var target = catalog.StoreFor(2);
        var writerField = typeof(StateStore).GetField("_atomicWriter", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var sourceWriter = writerField.GetValue(source);
        var targetWriter = writerField.GetValue(target);
        var windows = Field<Dictionary<string, PaperWindow>>(controller, "_windows");
        var note = controller.State.Papers.Single(paper => paper.Id == "note-a");
        var noteWindow = windows[note.Id];
        noteWindow.EnsureShellBuilt();
        note.Title = "Move note";
        var image = controller.ImageStore.ImportBitmapSource(note.Id, WorkspaceBitmap(129, 63));
        Require(controller.ImageStore.TryGetEncodedImageBytes(image.Id, out _, out var expectedImage),
            "move fixture image was not saved");
        var editor = Field<MarkdownTextBox>(noteWindow, "_noteBox");
        const string findQuery = "pending move draft";
        Require(!controller.GetBuiltInFindMatches(findQuery).Any(hit => hit.PaperId == note.Id),
            "Move fixture already contains the draft search text.");
        editor.Text = $"pending move draft\n![first|65%](i:{image.Id})\n![second](i:{image.Id})";
        Require(controller.GetBuiltInFindMatches(findQuery).Any(hit => hit.PaperId == note.Id && hit.Match.Offset == 0),
            "Workspace search missed a live Markdown edit before the move committed it.");
        var expectedContent = editor.PersistentText;
        var linked = controller.State.Papers.Single(paper => paper.Id == "todo").Items[0];
        linked.LinkPaper(note.Id);
        controller.PaperBodyPlugins.DataStore.SavePaperState("fixture", note.Id, 7, "{\"move\":true}");
        var originalTarget = target.ReadCommittedWorkspaceState();
        var originalTargetIds = originalTarget.Papers.Select(paper => paper.Id).ToArray();
        Require(originalTargetIds.Contains(note.Id), "move fixture must collide with an existing target ID");

        void RequireSourceRetained(string stage)
        {
            Require(controller.State.Papers.Contains(note) && !noteWindow.IsClosed &&
                    note.Content == expectedContent && editor.PersistentText == expectedContent &&
                    linked.LinkedPaperId == note.Id && controller.WorkspaceNumber == 1,
                stage + " changed the original paper, draft, links or current workspace");
            Require(target.ReadCommittedWorkspaceState().Papers.Select(paper => paper.Id)
                    .SequenceEqual(originalTargetIds), stage + " left a visible destination copy");
        }
        try
        {
            writerField.SetValue(target, new DurableAtomicFileWriter((stage, path) =>
            {
                if (stage == DurableAtomicWriteStage.BeforeTempOpen && path == target.FilePath)
                    throw new IOException("injected destination move failure");
            }));
            Require(!await controller.MovePaperToWorkspaceAsync(note, 2), "target-write failure was reported as success");
            RequireSourceRetained("target-write failure");
            writerField.SetValue(target, targetWriter);

            var sourceWrites = 0;
            writerField.SetValue(source, new DurableAtomicFileWriter((stage, path) =>
            {
                if (stage == DurableAtomicWriteStage.BeforeReplace && path == source.FilePath && ++sourceWrites == 2)
                    throw new IOException("injected source move failure");
            }));
            Require(!await controller.MovePaperToWorkspaceAsync(note, 2), "source-write failure was reported as success");
            Require(sourceWrites == 2, "source fault did not reach the post-destination commit");
            RequireSourceRetained("source-write failure");
        }
        finally
        {
            writerField.SetValue(source, sourceWriter);
            writerField.SetValue(target, targetWriter);
        }

        var staleVersion = Field<long>(controller, "_saveVersion");
        var staleSource = source.SerializeState(controller.State);
        var staleTarget = target.SerializeState(target.ReadCommittedWorkspaceState());
        WorkspaceMenuAction(PaperWorkspaceMenu(noteWindow, edge: true), "MoveToWorkspace2")
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Until(() => !controller.State.Papers.Contains(note) && !controller.IsWorkspaceSwitching,
            "move submenu did not transfer the paper");
        await source.SaveJsonAsync(staleSource, staleVersion);
        await target.SaveJsonAsync(staleTarget, staleVersion);
        Require(controller.WorkspaceNumber == 1 && noteWindow.IsClosed && linked.LinkedPaperId == null &&
                !source.ReadCommittedWorkspaceState().Papers.Any(paper => paper.Id == note.Id),
            "successful move failed to save/close its source or switched workspaces");
        Require(await controller.SwitchWorkspaceAsync(2), "could not enter the move destination");
        var moved = controller.State.Papers.Single(paper => paper.Title == note.Title);
        var movedImages = MarkdownImageReferences.Enumerate(moved.Content).ToArray();
        Require(moved.Id != note.Id && movedImages.Length == 2 &&
                movedImages[0].ImageId == movedImages[1].ImageId && movedImages[0].Label == "first|65%" &&
                controller.ImageStore.TryGetEncodedImageBytes(movedImages[0].ImageId, out var movedAsset, out var bytes) &&
                movedAsset.NoteId == moved.Id && bytes.SequenceEqual(expectedImage),
            "move lost/recompressed images, duplicate references, metadata or the new paper ownership");
        Require(controller.State.Papers.Single(paper => paper.Id == note.Id).Content ==
                originalTarget.Papers.Single(paper => paper.Id == note.Id).Content,
            "move overwrote the existing destination paper on an ID collision");
        var pluginState = controller.PaperBodyPlugins.DataStore.ReadPaperState("fixture", moved.Id);
        Require(pluginState.Version == 7 && J(pluginState.Json)["move"]!.GetValue<bool>() &&
                J(controller.PaperBodyPlugins.DataStore.ReadPaperState("fixture", note.Id).Json)["slot"]!.GetValue<int>() == 2,
            "move lost the remapped plugin state or overwrote existing destination state");

        var todo = controller.State.Papers.Single(paper => paper.Id == "todo");
        todo.Title = "Move todo";
        todo.Items[0].LinkPaper(moved.Id);
        todo.Items[1].LinkPath(Path.Combine(AppContext.BaseDirectory, "example.exe"));
        var pathLink = todo.Items[1].LinkedPath;
        Require(await controller.MovePaperToWorkspaceAsync(todo, 1) && controller.WorkspaceNumber == 2,
            "moving a todo switched the current workspace or failed");
        Require(await controller.SwitchWorkspaceAsync(1), "could not return after todo transfer");
        var movedTodo = controller.State.Papers.Single(paper => paper.Title == todo.Title);
        Require(movedTodo.Items[0].LinkedPaperId == null && movedTodo.Items[1].LinkedPath == pathLink,
            "moving a todo retained a cross-workspace paper link or lost its file/program link");

        // A recovered destination with no image references must initialize its missing
        // image library before a note with images is transferred into it.
        var target3 = Field<WorkspaceCatalog>(controller, "_workspaceCatalog").StoreFor(3);
        var recoveredTarget = NewState();
        recoveredTarget.Papers[0].Content = "destination recovery content";
        recoveredTarget.Zoom = OverallFontScales.Maximum;
        File.WriteAllText(target3.FilePath, target3.SerializeRawState(recoveredTarget));
        Require(target3.TryRefreshBackupFromPrimary(), "transfer recovery fixture could not create a backup");
        File.WriteAllText(target3.FilePath, "{corrupt transfer destination");
        var targetImagesPath = Path.Combine(AppContext.BaseDirectory, "note-assets3.lmdb");
        if (File.Exists(targetImagesPath)) File.Delete(targetImagesPath);
        var transferPaper = controller.CreatePaper(PaperTypes.Note)!;
        var transferImage = controller.ImageStore.ImportBitmapSource(transferPaper.Id, WorkspaceBitmap(83, 171));
        Require(controller.ImageStore.TryGetEncodedImageBytes(transferImage.Id, out _, out var sourceBytes),
            "transfer recovery source image was not stored");
        var transferWindow = Field<Dictionary<string, PaperWindow>>(controller, "_windows")[transferPaper.Id];
        transferWindow.EnsureShellBuilt();
        Field<MarkdownTextBox>(transferWindow, "_noteBox").Text =
            MarkdownImageReferences.CreateReference(transferImage.Id);

        var recoveryWriter = writerField.GetValue(target3);
        FileStream? readbackLock = null;
        try
        {
            writerField.SetValue(target3, new DurableAtomicFileWriter((stage, path) =>
            {
                if (stage == DurableAtomicWriteStage.AfterReplace && path == target3.FilePath &&
                    readbackLock == null)
                    readbackLock = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }));
            Require(!await controller.MovePaperToWorkspaceAsync(transferPaper, 3) && readbackLock != null,
                "transfer did not reach a destination recovery readback failure");
        }
        finally
        {
            readbackLock?.Dispose();
            writerField.SetValue(target3, recoveryWriter);
        }
        var targetAfterFailedReadback = target3.ReadCommittedWorkspaceState();
        Require(controller.State.Papers.Contains(transferPaper) &&
                !targetAfterFailedReadback.Papers.Any(paper => paper.Id == transferPaper.Id) &&
                targetAfterFailedReadback.Papers.Any(paper => paper.Content == "destination recovery content") &&
                !File.Exists(targetImagesPath),
            "a failed recovery readback left a transferred paper or image store in the destination");

        Require(await controller.MovePaperToWorkspaceAsync(transferPaper, 3),
            "retrying the image move after recovery failed");
        var recoveredAfterMove = target3.ReadCommittedWorkspaceState();
        Require(recoveredAfterMove.Zoom == recoveredTarget.Zoom,
            $"transfer recovery changed destination zoom from {recoveredTarget.Zoom} to {recoveredAfterMove.Zoom}");
        Require(recoveredAfterMove.Papers.Any(paper => paper.Content == "destination recovery content"),
            "transfer recovery lost destination content");
        var movedImagePaper = recoveredAfterMove.Papers.Single(paper => paper.Id == transferPaper.Id);
        var movedImageReference = MarkdownImageReferences.Enumerate(movedImagePaper.Content).Single();
        using (var verifiedImages = new NoteImageStore(targetImagesPath))
        {
            verifiedImages.Load();
            Require(!verifiedImages.IsWriteDisabled &&
                    verifiedImages.TryGetEncodedImageBytes(movedImageReference.ImageId, out var copiedAsset, out var movedBytes) &&
                    copiedAsset.NoteId == movedImagePaper.Id && movedBytes.SequenceEqual(sourceBytes),
                "image transfer did not initialize the recovered destination library safely");
        }
        Console.WriteLine("PASS workspace moves: draft, ID collision, image/plugin data, links, recovery and write failures");
    }

    private static async Task WorkspaceLiveChecks()
    {
        var directory = AppContext.BaseDirectory;
        var mainStore = new StateStore();
        var main = NewState();
        main.Theme = "dark"; main.UiLanguage = "en-US";
        main.McpEnabled = main.McpAllowFullWrites = true;
        main.ExperimentalTodoReminders = true;
        main.Workspaces = new() { Enabled = true, Slots = [1, 2, 3, 4, 5], Names = new() { [2] = "11" } };
        var second = NewState();
        second.Theme = "light"; second.UiLanguage = "ja-JP";
        second.McpEnabled = second.McpAllowFullWrites = false;
        second.ExperimentalTodoReminders = false; // Exercise stopping a reminder when leaving inherited settings.
        second.Papers.Single(p => p.Id == "todo").Items[0].ReminderAt = DateTimeOffset.Now.AddDays(1);
        // Reuse IDs deliberately: a slot boundary must not reuse old windows, undo or bitmaps.
        string imageId;
        byte[] mainImage;
        using (var images = new NoteImageStore())
        {
            images.Load();
            imageId = images.ImportBitmapSource("note-a", WorkspaceBitmap(255, 0)).Id;
            Require(images.TryGetEncodedImageBytes(imageId, out _, out mainImage!), "main image not stored");
        }
        byte[] secondImage;
        using (var images = new NoteImageStore(Path.Combine(directory, "note-assets2.lmdb")))
        {
            images.Load();
            var id = images.ImportBitmapSource("note-a", WorkspaceBitmap(0, 255)).Id;
            Require(id == imageId, "fixture must exercise identical cross-workspace asset IDs");
            Require(images.TryGetEncodedImageBytes(id, out _, out secondImage!), "secondary image not stored");
        }
        main.Papers[0].Content = $"main\n![image](i:{imageId})";
        second.Papers[0].Content = $"second\n![image](i:{imageId})";
        mainStore.SaveJsonSync(mainStore.SerializeState(main), 1);
        var store2 = new StateStore(directory, DurableAtomicFileWriter.Shared, 2);
        store2.SaveJsonSync(store2.SerializeState(second), 1);
        var pluginRoot = Path.Combine(directory, "plugins");
        using (var data = new PaperBodyPluginDataStore(pluginRoot, 1))
            data.SavePaperState("fixture", "note-a", 1, "{\"slot\":1}");
        using (var data = new PaperBodyPluginDataStore(pluginRoot, 2))
            data.SavePaperState("fixture", "note-a", 1, "{\"slot\":2}");

        var controller = new AppController();
        try
        {
            await controller.StartAsync(createDefaultPaper: false);
            var windows = Field<Dictionary<string, PaperWindow>>(controller, "_windows");
            foreach (var window in windows.Values) window.EnsureShellBuilt();
            await Dispatcher.Yield(DispatcherPriority.Background);
            controller.PaperCommands.ReloadData(PaperOperationContext.Mcp());
            await Until(() => !controller.IsDataReloading, "initial reload did not settle");
            Require(controller.PaperCommands.GetDataReloadStatus().LastResult != null,
                "fixture did not establish a previous-workspace reload result");
            var oldWindow = windows["note-a"];
            using (var cancellation = new CancellationTokenSource())
            {
                var dialog = new PaperExportProgressWindow(oldWindow, "Export", 3, cancellation);
                dialog.Show();
                dialog.Report(1);
                var panel = (StackPanel)dialog.Content;
                var bar = panel.Children.OfType<ProgressBar>().Single();
                Require(bar.Value == 1 && bar.Maximum == 3, "batch export progress did not advance");
                dialog.Close();
                Require(cancellation.IsCancellationRequested && dialog.IsVisible &&
                        !panel.Children.OfType<Button>().Single().IsEnabled,
                    "closing the export dialog must request cancellation and wait for cleanup");
                dialog.Finish();
                Require(!dialog.IsVisible, "export dialog stayed visible after cleanup");
            }
            controller.SetPaperExportActive(true);
            controller.SetPaperExportActive(true);
            Require(!await controller.SwitchWorkspaceAsync(2) && controller.WorkspaceNumber == 1,
                "export must keep its source workspace active");
            controller.SetPaperExportActive(false);
            Require(!await controller.SwitchWorkspaceAsync(2) && controller.WorkspaceNumber == 1,
                "another export still holds the workspace");
            controller.SetPaperExportActive(false);
            Require(!controller.IsPaperExportActive, "last export did not release the workspace");
            var oldStore = Field<StateStore>(controller, "_store");
            var draft = $"saved draft\n![image](i:{imageId})";
            var editor = Field<MarkdownTextBox>(oldWindow, "_noteBox");
            editor.Text = draft;
            // The existing editor adds a trailing caret-anchor line after a final image.
            // Compare persisted bytes to the actual editor text, not an unnormalized fixture.
            var expectedDraft = editor.PersistentText;
            Require(expectedDraft.Replace("\r\n", "\n").TrimEnd('\n') == draft,
                "unexpected fixture editor normalization: " + JsonSerializer.Serialize(expectedDraft));
            var previousMcp = new McpCommandService(controller, controller.PaperCommands);
            // Emulate the persistent stdio MCP bridge: each pipe request reaches the CURRENT
            // adapter, while the calling bridge holds the workspace token from its first query.
            var boundPipeName = "PaperTodo-workspace-binding-" + Guid.NewGuid().ToString("N");
            using var boundPipe = new McpApiHost(Dispatcher.CurrentDispatcher,
                request => new McpCommandService(controller, controller.PaperCommands).ExecutePipeBound(request),
                boundPipeName);
            boundPipe.Start();
            var oldBridge = new McpPipeClient(boundPipeName);
            _ = await oldBridge.InvokeAsync("get_data_reload_status", new { }, CancellationToken.None);
            var originalScript = controller.State.TopBarScript;
            controller.State.TopBarScript = "!ps5\nStart-Sleep -Seconds 60";
            try { controller.RunTopBarScript(oldWindow); }
            finally { controller.State.TopBarScript = originalScript; }
            // Create a real idle session without making all later fixture switches inherit it.
            ScriptExecutionService.EnsurePersistentScriptProcessForSettings(new AppState
            {
                UsePersistentPowerShellProcess = true, PreferPowerShell7 = false, HideScriptRunWindow = true
            });
            var activeScripts = (Dictionary<Guid, Process>)typeof(ScriptExecutionService)
                .GetField("ActiveScriptProcesses", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            var persistentScripts = (Dictionary<string, Process>)typeof(ScriptExecutionService)
                .GetField("PersistentScriptProcesses", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            using var runningScript = Process.GetProcessById(activeScripts.Values.Single().Id);
            using var idleSession = Process.GetProcessById(persistentScripts.Values.Single().Id);
            controller.SaveNow(); // deliberately leave an asynchronous ordinary write queued
            Require(controller.State.Papers.Single(p => p.Id == "note-a").Content == expectedDraft,
                "ordinary save did not commit the fixture editor");
            var stopNotices = 0;
            Require(await WithWorkspaceFailureDialog(() => controller.CycleWorkspaceAsync(), dialog =>
            {
                stopNotices++;
                Require(controller.WorkspaceNumber == 2 && runningScript.HasExited && idleSession.HasExited,
                    "script stop notice appeared before target activation or source process termination");
                Require(FailureDialogNodes(dialog).OfType<TextBlock>().Any(block =>
                    block.Text == Strings.Get("WorkspaceScriptsAndSessionsStoppedMessage")),
                    "workspace notice did not distinguish stopped scripts and closed idle sessions");
                ClickFailureAction(dialog, "CommonOk");
            }, "WorkspaceScriptsStoppedTitle"), "first cycle failed");
            await Dispatcher.Yield(DispatcherPriority.Background);
            Require(stopNotices == 1 && !Application.Current.Windows.OfType<Window>().Any(window =>
                    window.IsVisible && window.Title == Strings.Get("WorkspaceScriptsStoppedTitle")),
                "successful workspace switch repeated its script stop notice");
            Require(controller.WorkspaceNumber == 2 && oldWindow.IsClosed && !ReferenceEquals(oldWindow, windows["note-a"]),
                "workspace switch reused the old paper window");
            Require(controller.State.Theme == "dark" && controller.State.McpEnabled &&
                UiLanguages.EffectiveUiCulture.Name == "en-US", "default inheritance missing");
            var switchedStatus = controller.PaperCommands.GetDataReloadStatus();
            Require(switchedStatus.LastResult == null && switchedStatus.LastAttemptAt == null,
                "workspace switch retained the previous workspace's explicit reload history");
            var savedDraft = Str(J(File.ReadAllText(mainStore.FilePath))["papers"]![0]!["content"]);
            Require(savedDraft == expectedDraft,
                "pending editor text was lost on departure: " + JsonSerializer.Serialize(savedDraft));
            Throws<McpApiException>(() => previousMcp.Execute(JsonSerializer.SerializeToElement(new { method = "list_papers" })));
            var currentMcp = new McpCommandService(controller, controller.PaperCommands);
            Require(currentMcp.Execute(JsonSerializer.SerializeToElement(new { method = "list_papers" })) != null,
                "new-workspace MCP adapter could not read current papers");
            var staleRejected = false;
            try { _ = await oldBridge.InvokeAsync("reload_data", new { }, CancellationToken.None); }
            catch (Exception ex) when (ex.Message.Contains("workspace_changed", StringComparison.Ordinal))
            {
                staleRejected = true;
            }
            Require(staleRejected, "a new pipe request from the old MCP bridge retargeted the new workspace");
            // An EXPLICIT new-workspace status query renews the binding through the
            // private pipe envelope. It never retries a write that already failed above.
            var refreshed = await oldBridge.InvokeAsync("get_data_reload_status", new { }, CancellationToken.None);
            Require(refreshed.Deserialize<DataReloadStatus>()?.WorkspaceNumber == 2,
                "stale MCP bridge did not explicitly observe the new workspace");
            var accepted = await oldBridge.InvokeAsync("reload_data", new { }, CancellationToken.None);
            Require(accepted.Deserialize<DataReloadResult>()?.Outcome is "applied" or "unchanged",
                "status acknowledgement did not renew the bridge's workspace lease");
            await Until(() => !controller.IsDataReloading, "MCP bridge renewed reload");
            var newBridge = new McpPipeClient(boundPipeName);
            _ = await newBridge.InvokeAsync("get_setting", new { id = "appearance.theme" }, CancellationToken.None);
            Console.WriteLine("PASS MCP bridge rejects stale writes and rebinds after explicit workspace status");
            Require(controller.ImageStore.TryGetEncodedImageBytes(imageId, out _, out var bytes2) && bytes2.SequenceEqual(secondImage),
                "new workspace decoded old image bytes");
            Require(J(controller.PaperBodyPlugins.DataStore.ReadPaperState("fixture", "note-a").Json)["slot"]!.GetValue<int>() == 2,
                "plugin per-paper state did not switch");
            var stale = mainStore.SerializeState(main);
            oldStore.SaveJsonAsync(stale, 1).GetAwaiter().GetResult();
            Require(J(File.ReadAllText(mainStore.FilePath))["workspaces"]!["active"]!.GetValue<int>() == 2,
                "old asynchronous writer reverted main catalog");
            var workspaceStatus = controller.PaperCommands.GetDataReloadStatus();
            Require(workspaceStatus.WorkspaceNumber == 2 && workspaceStatus.DataFileName == "data2.json" &&
                workspaceStatus.FollowsMainSettings && !workspaceStatus.IsReloading &&
                workspaceStatus.LastResult?.Applied == true && workspaceStatus.LastAttemptAt != null,
                "post-rebind status does not identify the actual reload target");
            Require(!controller.PublicSettings.Get("appearance.theme").Writable, "inherited setting advertised writable");

            Throws<PaperSettingsException>(() => controller.PublicSettings.Set("appearance.theme", JsonSerializer.SerializeToElement("light")));
            controller.SaveNow(sync: true);
            Require(Str(J(File.ReadAllText(store2.FilePath))["theme"]) == "light", "inherited settings saved over dormant settings");

            // Catalog-only edits must not flush the active secondary's core data.
            var secondaryStore = Field<WorkspaceCatalog>(controller, "_workspaceCatalog").StoreFor(2);
            var secondaryWriterField = typeof(StateStore).GetField("_atomicWriter",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var originalSecondaryWriter = (IDurableAtomicFileWriter)secondaryWriterField.GetValue(secondaryStore)!;
            var beforeCatalogEdit = File.ReadAllBytes(store2.FilePath);
            var earlierSlots = controller.WorkspaceOptions.SlotNumbers.ToArray();
            try
            {
                secondaryWriterField.SetValue(secondaryStore, new DurableAtomicFileWriter((stage, path) =>
                {
                    if (stage == DurableAtomicWriteStage.BeforeTempOpen && path == secondaryStore.FilePath)
                        throw new IOException("Catalog update must not save secondary content.");
                }));
                var changedMembership = controller.WorkspaceOptions.Normalized();
                changedMembership.Slots = earlierSlots.Contains(5)
                    ? earlierSlots.Where(n => n != 5).ToList()
                    : earlierSlots.Append(5).OrderBy(n => n).ToList();
                Require(await controller.ChangeWorkspaceConfigurationAsync(changedMembership),
                    "secondary catalog-only update triggered a secondary save");
                Require(File.ReadAllBytes(store2.FilePath).SequenceEqual(beforeCatalogEdit),
                    "secondary catalog-only update unexpectedly modified its document");
            }
            finally { secondaryWriterField.SetValue(secondaryStore, originalSecondaryWriter); }
            var restoredMembership = controller.WorkspaceOptions.Normalized();
            restoredMembership.Slots = earlierSlots.ToList();
            Require(await controller.ChangeWorkspaceConfigurationAsync(restoredMembership),
                "secondary catalog-only restoration failed");

            // A follow toggle changes only the effective software settings. It must not
            // destroy editors, image handles, plugin state or the workspace binding.
            var followingWindow = windows["note-a"];
            var followingState = controller.State;
            var followingImages = controller.ImageStore;
            var followingPluginData = controller.PaperBodyPlugins.DataStore;
            var followingBinding = controller.WorkspaceBindingToken;
            Require(Field<DispatcherTimer?>(controller, "_todoReminderTimer")?.IsEnabled == true,
                "pending secondary reminder was not scheduled under main settings");
            var independent = controller.WorkspaceOptions.Normalized(); independent.FollowMainSettings[2] = false;
            Require(await controller.ChangeWorkspaceConfigurationAsync(independent), "unfollow failed");
            Require(Field<DispatcherTimer?>(controller, "_todoReminderTimer") == null,
                "unfollowing left the secondary reminder scheduled despite its disabled local setting");
            Require(ReferenceEquals(controller.State, followingState) &&
                    ReferenceEquals(windows["note-a"], followingWindow) && !followingWindow.IsClosed &&
                    ReferenceEquals(controller.ImageStore, followingImages) &&
                    ReferenceEquals(controller.PaperBodyPlugins.DataStore, followingPluginData) &&
                    controller.WorkspaceBindingToken == followingBinding,
                "unfollow rebuilt the workspace instead of updating its settings");
            Require(controller.State.Theme == "light" && !controller.State.McpEnabled &&
                UiLanguages.EffectiveUiCulture.Name == "ja-JP" && controller.PublicSettings.Get("appearance.theme").Writable,
                "independent software settings/language did not activate");
            var following = controller.WorkspaceOptions.Normalized(); following.FollowMainSettings[2] = true;
            Require(await controller.ChangeWorkspaceConfigurationAsync(following), "refollow failed");
            Require(Field<DispatcherTimer?>(controller, "_todoReminderTimer")?.IsEnabled == true,
                "refollowing did not reschedule the existing secondary reminder");
            Require(controller.State.Theme == "dark" && controller.State.McpEnabled, "refollow did not reapply main settings");
            Require(ReferenceEquals(controller.State, followingState) &&
                    ReferenceEquals(windows["note-a"], followingWindow) && !followingWindow.IsClosed &&
                    controller.WorkspaceBindingToken == followingBinding,
                "refollow unnecessarily recreated the active workspace");
            Require(await controller.SwitchWorkspaceAsync(1), "return to main failed");
            // The second slot has already been accepted and normalized. Re-entering
            // an unchanged workspace must succeed without writing its content file.
            var secondWriterField = typeof(StateStore).GetField("_atomicWriter",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var storedSecond = Field<WorkspaceCatalog>(controller, "_workspaceCatalog").StoreFor(2);
            var previousSecondWriter = (IDurableAtomicFileWriter)secondWriterField.GetValue(storedSecond)!;
            try
            {
                secondWriterField.SetValue(storedSecond, new DurableAtomicFileWriter((stage, path) =>
                {
                    if (stage == DurableAtomicWriteStage.BeforeTempOpen && path == storedSecond.FilePath)
                        throw new IOException("Healthy target should not be rewritten on entry.");
                }));
                Require(await controller.SwitchWorkspaceAsync(2),
                    "re-entering an unchanged secondary unexpectedly saved its core data");
            }
            finally { secondWriterField.SetValue(storedSecond, previousSecondWriter); }
            Require(await controller.SwitchWorkspaceAsync(1), "return after healthy read-only entry failed");
            Require(controller.ImageStore.TryGetEncodedImageBytes(imageId, out _, out var bytes1) && bytes1.SequenceEqual(mainImage),
                "main image changed across roundtrip");
            Require(J(controller.PaperBodyPlugins.DataStore.ReadPaperState("fixture", "note-a").Json)["slot"]!.GetValue<int>() == 1,
                "leaving a workspace deleted its plugin state");

            var clickPaper = windows["note-a"];
            clickPaper.EnsureShellBuilt();
            var cycleButton = Field<Button>(clickPaper, "_workspaceButton");
            Require(cycleButton.Visibility == Visibility.Visible &&
                Field<TextBlock>(clickPaper, "_workspaceNumberBadge").Text == "1", "wrong top-bar badge");
            cycleButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Until(() => controller.WorkspaceNumber == 2 && !controller.IsWorkspaceSwitching, "top-bar click did not switch");
            Require(await controller.SwitchWorkspaceAsync(1), "return after actual button event failed");
            await WorkspaceSettingsInteractionChecks(controller);

            await WorkspaceMainCatalogSingleWriteChecks(controller);
            await WorkspaceRollbackChecks(controller, directory);

            // Restore can legitimately expand a saved capsule when the effective
            // settings hide todo-linked papers from capsules. That UI change must
            // persist, while a healthy unchanged target must still avoid writes.
            var beforeRestoreOptions = controller.WorkspaceOptions.Normalized();
            var localThirdOptions = controller.WorkspaceOptions.Normalized();
            localThirdOptions.FollowMainSettings[3] = false;
            Require(await controller.ChangeWorkspaceConfigurationAsync(localThirdOptions),
                "restore mutation fixture could not enable independent third-slot settings");
            var thirdState = NewState();
            thirdState.UseCapsuleMode = true;
            thirdState.EnableTodoPaperLinks = true;
            thirdState.HideLinkedPapersFromCapsules = true;
            thirdState.Papers[0].IsCollapsed = true;
            thirdState.Papers[1].Items[0].RestoreQuickLaunch("note-a", null, false);
            var thirdDataPath = Path.Combine(directory, "data3.json");
            var thirdStore = Field<WorkspaceCatalog>(controller, "_workspaceCatalog").StoreFor(3);
            File.WriteAllText(thirdDataPath, thirdStore.SerializeState(thirdState));
            var restoreWriterField = typeof(StateStore).GetField("_atomicWriter",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            var originalRestoreWriter = (IDurableAtomicFileWriter)restoreWriterField.GetValue(thirdStore)!;
            var restorationWrites = 0;
            try
            {
                restoreWriterField.SetValue(thirdStore, new DurableAtomicFileWriter((stage, path) =>
                {
                    if (stage == DurableAtomicWriteStage.BeforeTempOpen && path == thirdStore.FilePath)
                        restorationWrites++;
                }));
                Require(await controller.SwitchWorkspaceAsync(3), "restore mutation fixture could not enter slot 3");
                Require(!controller.State.Papers[0].IsCollapsed && restorationWrites == 1 &&
                        !J(File.ReadAllText(thirdDataPath))["papers"]![0]!["isCollapsed"]!.GetValue<bool>(),
                    "presentation expanded a blocked capsule without saving its new state exactly once");
            }
            finally { restoreWriterField.SetValue(thirdStore, originalRestoreWriter); }
            Require(await controller.SwitchWorkspaceAsync(1), "restore mutation fixture could not return to main");
            Require(await controller.ChangeWorkspaceConfigurationAsync(beforeRestoreOptions),
                "restore mutation fixture could not restore follow settings");

            // Missing images remain a local rendering failure, not a reason to reject
            // an otherwise valid workspace. Nor may a missing LMDB be replaced on entry.
            var fourthDataPath = Path.Combine(directory, "data4.json");
            var fourthState = NewState();
            fourthState.Papers[0].Content = MarkdownImageReferences.CreateReference("999");
            File.WriteAllText(fourthDataPath, store2.SerializeState(fourthState));
            var fourthImagesPath = Path.Combine(directory, "note-assets4.lmdb");
            Require(!File.Exists(fourthImagesPath), "missing-image switch fixture unexpectedly has an LMDB");
            Require(await controller.SwitchWorkspaceAsync(4) && controller.WorkspaceNumber == 4 &&
                    controller.State.Papers[0].Content.Contains("i:999", StringComparison.Ordinal) &&
                    controller.ImageStore.IsWriteDisabled && !File.Exists(fourthImagesPath),
                "missing pictures blocked workspace entry or created an unsafe image database");
            Require(!controller.ImageStore.TryGetEncodedImageBytes("999", out _, out _),
                "missing image incorrectly rendered as available");
            Require(await controller.SwitchWorkspaceAsync(1), "return after missing-image switch failed");

            // Locked-target dismissal is covered by WorkspaceFailureChecks.
            var busyFifthPath = Path.Combine(directory, "data5.json");

            // With no usable source, blank initialization requires an explicit choice.
            var initialPaper = new PaperData();
            var initialArea = WindowWorkAreaHelper.WorkAreaFor(new Rect(
                initialPaper.X, initialPaper.Y, initialPaper.Width, initialPaper.Height));
            var initialHeight = Math.Floor(initialArea.Height - 40);
            controller.ApplyUserInjection(new PaperInjectionPatch
            {
                ExpectedRevision = UserInjection.Read().Revision,
                Set = new Dictionary<string, JsonElement>
                {
                    ["newPaper.todo.widthDip"] = JsonSerializer.SerializeToElement(400),
                    ["newPaper.todo.heightDip"] = JsonSerializer.SerializeToElement(initialHeight)
                }
            });
            File.WriteAllText(busyFifthPath, "{invalid target");
            Require(await WithWorkspaceFailureDialog(() => controller.SwitchWorkspaceAsync(5),
                    dialog => ClickFailureAction(dialog, "HistoryRecoveryCreate"), "HistoryRecoveryTitle") &&
                    controller.WorkspaceNumber == 5 &&
                    controller.State.Papers.Count == 1 && controller.State.Papers[0].Content.Length == 0,
                "unrecoverable fifth workspace did not initialize blank");
            var freshPaper = controller.State.Papers.Single();
            var freshWindow = windows[freshPaper.Id];
            freshWindow.UpdateLayout();
            Require(freshPaper.Width == 400 && Math.Abs(freshPaper.Height - initialHeight) <= 1 &&
                    Math.Abs(freshWindow.ActualWidth - 400) <= 1 &&
                    Math.Abs(freshWindow.ActualHeight - initialHeight) <= 1,
                "first workspace presentation must keep injected initial dimensions beyond the ordinary restore margin");
            freshWindow.Width = 360;
            freshWindow.Height = 420;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Require(await controller.SwitchWorkspaceAsync(1), "return after explicit rebuild failed");
            Require(await controller.SwitchWorkspaceAsync(5) &&
                    controller.State.Papers.Single().Id == freshPaper.Id &&
                    controller.State.Papers[0].Width == 360 && controller.State.Papers[0].Height == 420,
                "returning to the initialized workspace must preserve the user's resized paper");
            Require(await controller.SwitchWorkspaceAsync(1), "return after initialized workspace size check failed");
            controller.ApplyUserInjection(new PaperInjectionPatch
            {
                ExpectedRevision = UserInjection.Read().Revision,
                Remove = ["newPaper.todo.widthDip", "newPaper.todo.heightDip"]
            });
            File.WriteAllText(busyFifthPath, "{invalid target");
            File.Delete(Path.Combine(directory, "data5.backup.json"));
            var fifthRecovered = NewState();
            fifthRecovered.Papers[0].Content = "automatically recovered fifth";
            File.WriteAllText(busyFifthPath + ".tmp", store2.SerializeState(fifthRecovered));
            Require(await controller.SwitchWorkspaceAsync(5) && controller.WorkspaceNumber == 5 &&
                    controller.State.Papers[0].Content == "automatically recovered fifth" &&
                    !File.Exists(busyFifthPath + ".tmp") &&
                    !Directory.GetFiles(directory, "data5.failed_load.*.json").Any(),
                "complete fifth-workspace temp was not automatically recovered");
            Require(!controller.ImageStore.IsWriteDisabled &&
                    controller.ImageStore.ImportBitmapSource("note-a", WorkspaceBitmap(19, 177)).Id == "001" &&
                    File.Exists(Path.Combine(directory, "note-assets5.lmdb")),
                "a recovered secondary with no image references left its missing image library write-disabled");
            var fifthPath = Path.Combine(directory, "data5.json");
            var fifthId = controller.State.Papers[0].Id;
            var reduced = controller.WorkspaceOptions.Normalized(); reduced.Slots = [1, 2, 3];
            Require(await controller.ChangeWorkspaceConfigurationAsync(reduced) && controller.WorkspaceNumber == 1,
                "removing a slot did not return an excluded active workspace to main");
            Require(File.Exists(fifthPath) && Str(J(File.ReadAllText(fifthPath))["papers"]![0]!["id"]) == fifthId,
                "removing a slot unexpectedly deleted its data");
            Require(await controller.CycleWorkspaceAsync() && controller.WorkspaceNumber == 2, "cycle to2 failed");
            Require(await controller.CycleWorkspaceAsync() && controller.WorkspaceNumber == 3, "cycle to3 failed");
            Require(await controller.CycleWorkspaceAsync() && controller.WorkspaceNumber == 1, "cycle did not wrap at the last active slot");

            // New also picks up complete files restored during this session.
            var catalog = Field<WorkspaceCatalog>(controller, "_workspaceCatalog");
            var fourthBytes = File.ReadAllBytes(fourthDataPath);
            var fifthBytes = File.ReadAllBytes(fifthPath);
            Require(await controller.CreateWorkspaceAsync() == 0 && controller.WorkspaceNumber == 1 &&
                    controller.WorkspaceOptions.SlotNumbers.SequenceEqual([1, 2, 3, 4, 5]) &&
                    fourthBytes.SequenceEqual(File.ReadAllBytes(fourthDataPath)) &&
                    fifthBytes.SequenceEqual(File.ReadAllBytes(fifthPath)),
                "fully occupied slots should reappear without creating or rewriting a workspace");
            Require(await controller.ChangeWorkspaceConfigurationAsync(reduced),
                "could not remove the rediscovered slots for the deletion fixture");
            catalog.DeleteInactiveSlotFiles(4);
            catalog.DeleteInactiveSlotFiles(5);

            // Only existing workspaces and one create action occupy the row.
            // Creating a slot never switches away and reuses the first missing number.
            ContentPresenter TraySegmentHost(MenuItem item) =>
                LogicalDescendants((DependencyObject)item.Header).OfType<ContentPresenter>().Single();
            Border[] SegmentTiles(ContentPresenter host) =>
                LogicalDescendants((DependencyObject)host.Content).OfType<Border>()
                    .Where(border => border.Child is TextBlock or System.Windows.Shapes.Path || border.Child == null)
                    .ToArray();
            ContextMenu TrayForCreate()
            {
                var menu = controller.CreateTrayMenu();
                controller.RebuildTrayMenu(menu);
                return menu;
            }
            Border[] TraySlots(ContextMenu menu)
            {
                var workspaceItem = menu.Items.OfType<MenuItem>().Single(item =>
                    AutomationProperties.GetAutomationId(item) == "TrayWorkspaceSelector");
                return SegmentTiles(TraySegmentHost(workspaceItem));
            }
            void ClickTraySlot(Border tile) => tile.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(
                System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left)
            {
                RoutedEvent = UIElement.MouseLeftButtonDownEvent
            });

            var originalWorkspaceState = controller.State;
            var threeSlotMenu = TrayForCreate();
            var threeTiles = TraySlots(threeSlotMenu);
            var workspaceRow = threeSlotMenu.Items.OfType<MenuItem>().Single(item =>
                AutomationProperties.GetAutomationId(item) == "TrayWorkspaceSelector");
            var paperRow = threeSlotMenu.Items.OfType<MenuItem>().Single(item =>
                AutomationProperties.GetAutomationId(item) == "TrayPaperToolbar");
            Require(threeSlotMenu.Items.IndexOf(workspaceRow) < threeSlotMenu.Items.IndexOf(paperRow),
                "tray workspace selector must precede the paper-creation row");
            Require(threeTiles.Length == 4 &&
                    ((TextBlock)threeTiles[0].Child).Text == "1" &&
                    ((TextBlock)threeTiles[1].Child).Text == "2" &&
                    ((TextBlock)threeTiles[2].Child).Text == "3" &&
                    threeTiles[3].Child is System.Windows.Shapes.Path { Data: not null } &&
                    AutomationProperties.GetAutomationId(threeTiles[3]) == "TrayCreateWorkspace",
                "tray must show existing workspaces and one create action without empty slots");
            threeSlotMenu.IsOpen = true;
            await Until(() => threeSlotMenu.ActualWidth > 0, "tray create menu did not finish layout");
            threeSlotMenu.Focus();
            Require(!await controller.SwitchWorkspaceAsync(2) && controller.WorkspaceNumber == 1,
                "an open menu must still block a workspace window handoff");
            ClickTraySlot(threeTiles[3]);
            await Until(() => controller.WorkspaceOptions.ContainsSlot(4) && !controller.IsWorkspaceSwitching,
                "tray plus did not create workspace 4");
            Require(controller.WorkspaceNumber == 1 && ReferenceEquals(controller.State, originalWorkspaceState),
                "creating a tray workspace changed the active workspace or its state");
            Require(threeSlotMenu.IsOpen && threeSlotMenu.IsKeyboardFocusWithin &&
                    ((TextBlock)TraySlots(threeSlotMenu)[3].Child).Text == "4",
                "creating a workspace dismissed the tray, lost focus or left stale slots");
            threeSlotMenu.IsOpen = false;

            var fourTiles = TraySlots(TrayForCreate());
            Require(((TextBlock)fourTiles[3].Child).Text == "4" &&
                    fourTiles[4].Child is System.Windows.Shapes.Path,
                "tray plus did not move to the next vacant position");
            ClickTraySlot(fourTiles[4]);
            await Until(() => controller.WorkspaceOptions.ContainsSlot(5) && !controller.IsWorkspaceSwitching,
                "tray plus did not create workspace 5");
            Require(controller.WorkspaceNumber == 1 &&
                    TraySlots(TrayForCreate()).All(tile => tile.Child is TextBlock),
                "five full workspace slots still showed a create action or switched workspaces");

            var withGap = controller.WorkspaceOptions.Normalized();
            withGap.Slots.Remove(4);
            Require(await controller.ChangeWorkspaceConfigurationAsync(withGap),
                "could not remove an intermediate slot for tray gap test");
            var gapTiles = TraySlots(TrayForCreate());
            Require(gapTiles[^1].Child is System.Windows.Shapes.Path &&
                    ((TextBlock)gapTiles[3].Child).Text == "5",
                "tray did not offer to reuse the first missing workspace number");
            ClickTraySlot(gapTiles[^1]);
            await Until(() => controller.WorkspaceOptions.ContainsSlot(4) && !controller.IsWorkspaceSwitching,
                "tray plus did not reuse the missing workspace number");
            Require(controller.WorkspaceNumber == 1 && ReferenceEquals(controller.State, originalWorkspaceState),
                "recreating an intermediate workspace unexpectedly switched workspace");

            var cancelMenu = TrayForCreate();
            var selector = cancelMenu.Items.OfType<MenuItem>().Single(item =>
                AutomationProperties.GetAutomationId(item) == "TrayWorkspaceSelector");
            var segmentHost = TraySegmentHost(selector);
            cancelMenu.IsOpen = true;
            await Until(() => cancelMenu.ActualWidth > 0 && selector.ActualWidth > 0,
                "tray workspace menu did not finish layout");
            var menuWidth = cancelMenu.ActualWidth;
            ClickTraySlot(TraySlots(cancelMenu)[1]);
            Require(controller.WorkspaceNumber == 1,
                "tray workspace choice switched without confirmation");
            var cancelActions = LogicalDescendants((DependencyObject)segmentHost.Content).OfType<Button>().ToArray();
            Require(cancelActions.Length == 2, "tray did not offer switch and cancel actions");
            cancelMenu.UpdateLayout();
            Require(Math.Abs(cancelMenu.ActualWidth - menuWidth) < 1 && cancelActions.All(button =>
            {
                var bounds = button.TransformToAncestor(cancelMenu).TransformBounds(new Rect(button.RenderSize));
                return button.IsVisible && bounds.Left >= 0 && bounds.Right <= cancelMenu.ActualWidth &&
                    bounds.Top >= 0 && bounds.Bottom <= cancelMenu.ActualHeight;
            }), "workspace confirmation widened the menu or clipped an action button");
            cancelActions[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(controller.WorkspaceNumber == 1 && segmentHost.Content is Border,
                "cancelling the tray workspace choice switched or retained the confirmation");
            cancelMenu.IsOpen = false;

            var settingsMenu = TrayForCreate();
            settingsMenu.IsOpen = true;
            await Until(() => settingsMenu.ActualWidth > 0, "workspace settings menu did not open");
            var settingsRow = settingsMenu.Items.OfType<MenuItem>().Single(item =>
                AutomationProperties.GetAutomationId(item) == "TrayWorkspaceSelector");
            var settingsLink = LogicalDescendants((DependencyObject)settingsRow.Header).OfType<Border>().Single(item =>
                AutomationProperties.GetAutomationId(item) == "TrayWorkspaceSettings");
            settingsLink.RaiseEvent(new System.Windows.Input.KeyEventArgs(
                System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(settingsLink)!,
                0, System.Windows.Input.Key.Enter)
            {
                RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent
            });
            await Until(() => !settingsMenu.IsOpen &&
                    Field<Window?>(controller, "_settingsWindow") is { IsVisible: true },
                "tray workspace heading did not open settings and dismiss the menu");
            Require(Field<object>(controller, "_settingsPage").ToString() == "Workspaces",
                "tray workspace heading opened the wrong settings page");
            Field<Window>(controller, "_settingsWindow").Close();
            await Dispatcher.Yield(DispatcherPriority.Background);
            await WorkspacePaperMenuChecks(controller);
            await WorkspacePaperMoveChecks(controller);
            await WorkspacePluginBodyMoveChecks(controller);

            Console.WriteLine("PASS workspace WPF: cycle, editor flush, ID collision, inheritance, language, plugin data, failures and slot retention");
        }
        finally { controller.Dispose(); }
    }

    private static async Task WorkspacePluginBodyMoveChecks(AppController controller)
    {
        const string id = "tests.workspace-body-move";
        var registry = controller.PaperBodyPlugins;
        var descriptors = Field<Dictionary<string, PaperBodyPluginDescriptor>>(registry, "_descriptors");
        var loaded = Field<System.Collections.IDictionary>(registry, "_loadedNativeByDirectory");
        var path = Path.Combine(registry.PluginRoot, id);
        var manifest = new PaperBodyPluginManifest
        {
            Id = id, Kind = "native", ApiVersion = "2.3", StateVersion = 3,
            DirectoryPath = path, MaxPaperInstances = 0, Permissions = [PaperTodoPermissionNames.PapersRead]
        };
        var descriptor = new PaperBodyPluginDescriptor(id, "Workspace body move", "", new Version(1, 0),
            "2.3", 3, PaperBodyPluginKind.Native, PaperBodyCapabilities.None,
            new HashSet<string> { PaperTodoPermissionNames.PapersRead },
            path, path, "fixture", typeof(WorkspaceMoveBodyProbe), manifest);
        var loadedType = typeof(PaperBodyPluginRegistry).GetNestedType("LoadedNativePlugin", BindingFlags.NonPublic)!;
        loaded[path] = Activator.CreateInstance(loadedType, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null, [path, descriptor, null], null)!;
        descriptors[id] = descriptor;
        var source = Field<StateStore>(controller, "_store");
        var target = Field<WorkspaceCatalog>(controller, "_workspaceCatalog").StoreFor(2);
        var writerField = typeof(StateStore).GetField("_atomicWriter", Private)!;
        var sourceWriter = writerField.GetValue(source);
        var targetWriter = writerField.GetValue(target);
        try
        {
            var paper = controller.CreatePaper(PaperTypes.Note)!;
            var window = Field<Dictionary<string, PaperWindow>>(controller, "_windows")[paper.Id];
            window.SwitchPaperBodyProvider(id);
            var host = Field<PaperBodyHost>(window, "_paperBodyHost");
            var originalTargetIds = target.ReadCommittedWorkspaceState().Papers.Select(item => item.Id).ToArray();

            void QueueBeforeDispatcherDrain(WorkspaceMoveBodyProbe.Session body, string json)
            {
                // The UI waits for callback acceptance without pumping its queued
                // Background flush. A no-op Commit must not hide this boundary.
                Task.Run(() => body.Context.SaveStateJson(json)).GetAwaiter().GetResult();
                Require(Field<System.Collections.IDictionary>(window, "_pendingPluginStates").Count == 1 &&
                        !JsonNode.DeepEquals(J(registry.DataStore.ReadPaperState(id, paper.Id).Json), J(json)),
                    "plugin move fixture did not retain an accepted, not-yet-drained background save");
            }

            void RequireRestored(WorkspaceMoveBodyProbe.Session previous, string expected)
            {
                Require(previous.Disposed && host.Current is WorkspaceMoveBodyProbe.Session restored &&
                        !ReferenceEquals(previous, restored) &&
                        JsonNode.DeepEquals(J(restored.Context.StateJson), J(expected)) &&
                        controller.State.Papers.Contains(paper) && !window.IsClosed && window.IsVisible &&
                        controller.WorkspaceNumber == 1 &&
                        target.ReadCommittedWorkspaceState().Papers.Select(item => item.Id).SequenceEqual(originalTargetIds),
                    "failed plugin move lost the accepted state, source body/window, or target rollback");
                previous.Context.SaveStateJson("{\"late\":true}");
                Require(JsonNode.DeepEquals(J(registry.DataStore.ReadPaperState(id, paper.Id).Json), J(expected)),
                    "the detached body context could overwrite the restored source state");
            }

            await Field<Task>(controller, "_coreHistoryBackupTask");
            var body = (WorkspaceMoveBodyProbe.Session)host.Current!;
            QueueBeforeDispatcherDrain(body, "{\"pending\":1}");
            writerField.SetValue(target, new DurableAtomicFileWriter((stage, file) =>
            {
                if (stage == DurableAtomicWriteStage.BeforeTempOpen && file == target.FilePath)
                    throw new IOException("injected plugin destination move failure");
            }));
            var move = controller.MovePaperToWorkspaceAsync(paper, 2);
            Require(move.IsCompleted && !await move, "plugin destination fault did not run before the Dispatcher drain");
            RequireRestored(body, "{\"pending\":1}");
            writerField.SetValue(target, targetWriter);

            await Field<Task>(controller, "_coreHistoryBackupTask");
            body = (WorkspaceMoveBodyProbe.Session)host.Current!;
            QueueBeforeDispatcherDrain(body, "{\"pending\":2}");
            body.DisposeStateJson = "{\"final\":2}";
            var sourceWrites = 0;
            writerField.SetValue(source, new DurableAtomicFileWriter((stage, file) =>
            {
                if (stage == DurableAtomicWriteStage.BeforeReplace && file == source.FilePath && ++sourceWrites == 2)
                    throw new IOException("injected plugin source move failure");
            }));
            move = controller.MovePaperToWorkspaceAsync(paper, 2);
            Require(move.IsCompleted && !await move && sourceWrites == 2,
                "plugin source fault did not reach the post-target save");
            RequireRestored(body, "{\"final\":2}");
            writerField.SetValue(source, sourceWriter);

            await Field<Task>(controller, "_coreHistoryBackupTask");
            body = (WorkspaceMoveBodyProbe.Session)host.Current!;
            QueueBeforeDispatcherDrain(body, "{\"pending\":3}");
            body.DisposeStateJson = "{\"final\":3}";
            var lateWrites = 0;
            writerField.SetValue(target, new DurableAtomicFileWriter((stage, file) =>
            {
                if (stage == DurableAtomicWriteStage.BeforeReplace && file == target.FilePath)
                {
                    body.Context.SaveStateJson("{\"late\":true}");
                    lateWrites++;
                }
            }));
            move = controller.MovePaperToWorkspaceAsync(paper, 2);
            Require(move.IsCompleted && await move && body.Disposed && lateWrites == 1 && window.IsClosed &&
                    controller.WorkspaceNumber == 1 && !controller.State.Papers.Contains(paper),
                "successful plugin move did not end the old body lease or preserve the active workspace");
            using var targetData = new PaperBodyPluginDataStore(registry.PluginRoot, 2);
            var copied = targetData.ReadPaperState(id, paper.Id);
            Require(copied.Version == 3 && JsonNode.DeepEquals(J(copied.Json), J("{\"final\":3}")),
                "successful plugin move lost Dispose's final state or accepted a late old-context save");
            Console.WriteLine("PASS workspace plugin move: accepted pending state, final Dispose save, failure restore and stale lease fence");
        }
        finally
        {
            writerField.SetValue(source, sourceWriter);
            writerField.SetValue(target, targetWriter);
            loaded.Remove(path);
            descriptors.Remove(id);
        }
    }
}

public sealed class WorkspaceMoveBodyProbe : IPaperBodyPlugin
{
    public IPaperBodySession Create(PaperBodyContext context)
    {
        if (context.Workspace.GetPaper(context.PaperId) == null)
            throw new InvalidOperationException("A restored body could not read its source paper.");
        return new Session(context);
    }

    public sealed class Session(PaperBodyContext context) : IPaperBodySession
    {
        public PaperBodyContext Context { get; } = context;
        public FrameworkElement View { get; } = new TextBlock();
        public string? DisposeStateJson { get; set; }
        public bool Disposed { get; private set; }
        public void Dispose()
        {
            Disposed = true;
            if (DisposeStateJson != null) Context.SaveStateJson(DisposeStateJson);
        }
    }
}

using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using PaperTodo;

internal static class Program
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
    private const string FixtureMarker = ".papertodo-lifecycle-fixture";
    private const string FixtureSkipped = "LIFECYCLE_FIXTURE_SKIPPED";
    private static readonly string[] Cases = ["native-free-queue-review", "native-free-queues", "startup", "missing-monitor", "master-queue-transfer", "master-queue-cancel", "master-queue-drag-preparation", "master-queue-drop-handoff", "master-queue-membership", "master-queue-mutations", "master-queue-hide", "master-queue-hidden-retains-collapse", "master-queue-disconnect", "master-queue-merge", "master-queue-merge-collapsed", "master-queue-lightweight-handoff", "controller-hide-create-reentry", "controller-hide-show-reentry", "controller-zorder-create-reentry", "controller-close-delete-reentry", "todo-visibility", "real-exit", "early-expand", "edge-expand-foreground", "expanded-paper-display-recovery", "cancel-prewarm", "real-exit-scripts", "early-exit", "todo-context-menu", "todo-history", "editor-switch", "standalone-studio", "studio-foreground", "editor-resume", "image-export", "paper-bottom-bar", "paper-bindings", "plugin-capsule-preview", "shortcut-input"];

    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 3 && args[0] is "--studio-foreground-launcher" or "--studio-foreground-signal")
        {
            var mutex = args[1]; var pipe = args[2];
            if (!File.Exists(Path.Combine(AppContext.BaseDirectory, FixtureMarker)))
                throw new InvalidOperationException("Refusing to use a non-fixture data directory.");
            if (args[0] == "--studio-foreground-launcher")
                return ExpandedEditorChecks.RunForegroundLauncher(mutex, pipe);
            using var instance = new SingleInstanceHelper(mutex, pipe);
            if (instance.TryAcquire()) throw new InvalidOperationException("Foreground fixture primary is absent.");
            return instance.SignalPrimaryInstance(["--studio"]);
        }
        // A renamed apphost launches this same fixture assembly as a plain app.
        // Production can then reopen its captured executable without test arguments.
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "PaperTodo.BindingTarget")
        {
            var targetApp = new Application();
            return targetApp.Run(new Window
            {
                Title = "PaperTodo binding fixture", Width = 360, Height = 260,
                Left = SystemParameters.WorkArea.Left + 80,
                Top = SystemParameters.WorkArea.Top + 100
            });
        }
        if (args is ["--sleep-child"])
        {
            Console.WriteLine("ready");
            Thread.Sleep(60_000); // test process ignores EOF; must be killed after the shared grace period
            return 0;
        }
        if (args is ["--fixture", var fixtureName] && Cases.Contains(fixtureName))
        {
            if (!File.Exists(Path.Combine(AppContext.BaseDirectory, FixtureMarker)))
                throw new InvalidOperationException("Refusing to use a non-fixture data directory.");
            // Ordinary fixtures must finish their assertions. Expected application exits
            // acknowledge completion inside the fixture, before its awaiter may be stopped.
            var result = 1;
            var expectsProductExit = fixtureName.StartsWith("real-exit") || fixtureName == "early-exit";
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Dispatcher.InvokeAsync(async () =>
            {
                try { await RunFixture(fixtureName, () => result = 0); result = 0; }
                catch (Exception ex) { result = 1; Console.Error.WriteLine(ex); }
                finally
                {
                    // Successful exit fixtures must be shut down by the product itself.
                    if (result != 0 || !expectsProductExit) app.Shutdown();
                }
            });
            app.Exit += (_, _) => Console.WriteLine("WPF_EXIT_COMPLETED");
            app.Run();
            return result;
        }
        try
        {
            var cases = args is ["--case", var caseName] && Cases.Contains(caseName)
                ? [caseName]
                : args.Length == 0 ? Cases
                : throw new ArgumentException("Use --case with a lifecycle fixture name; measurements moved to tools/PaperTodo.DesktopBenchmarks.");
            PaperBottomBarChecks.CheckLayout();
            var passed = 0;
            foreach (var name in cases) if (RunIsolated(name)) passed++;
            Console.WriteLine($"PASS {passed} lifecycle fixtures (isolated data); SKIP {cases.Length - passed}");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static bool RunIsolated(string name)
    {
        var fixture = Path.Combine(Path.GetTempPath(), "PaperTodo.LifecycleChecks", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(fixture);
        try
        {
            // Never point the real controller at a user's data directory. Each process owns a
            // fresh copy of just these test binaries, no installed plugins or existing state.
            CopyBinaries(AppContext.BaseDirectory, fixture);
            File.WriteAllText(Path.Combine(fixture, FixtureMarker), "owned test data");
            var start = ChildStart(fixture);
            start.ArgumentList.Add("--fixture"); start.ArgumentList.Add(name);
            using var child = Process.Start(start)!;
            var output = child.StandardOutput.ReadToEndAsync();
            var error = child.StandardError.ReadToEndAsync();
            if (!child.WaitForExit(30_000))
            {
                child.Kill(entireProcessTree: true); child.WaitForExit();
                throw new TimeoutException("Lifecycle fixture timed out: " + name);
            }
            var text = output.GetAwaiter().GetResult();
            Console.Write(text); Console.Error.Write(error.GetAwaiter().GetResult());
            Require(child.ExitCode == 0, name + " failed");
            if (text.Split('\n').Any(line => line.Trim() == FixtureSkipped))
            {
                Console.WriteLine("SKIP lifecycle " + name + " (not validated)");
                return false;
            }
            if (name.StartsWith("real-exit") || name == "early-exit")
            {
                using var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixture, "data.json")));
                var paper = saved.RootElement.GetProperty("papers")[0];
                Require(paper.GetProperty("content").GetString() == (name == "early-exit" ? "short note 0" : "pending editor text at exit"), "last editor change was lost");
                Require(paper.GetProperty("isVisible").GetBoolean(), "hiding for exit persisted as a user hide");
                Require(text.Contains("WPF_EXIT_COMPLETED"), "normal WPF exit event was skipped");
                foreach (var childLine in text.Split('\n').Where(value => value.StartsWith("SCRIPT_CHILD ")))
                {
                    var id = int.Parse(childLine["SCRIPT_CHILD ".Length..]);
                    Require(ProcessHasExited(id), "script survived real application exit");
                }
            }
            Console.WriteLine("PASS lifecycle " + name);
            return true;
        }
        finally { try { Directory.Delete(fixture, recursive: true); } catch { } }
    }

    internal static ProcessStartInfo ChildStart(string directory)
    {
        var executable = Path.Combine(directory, "PaperTodo.LifecycleChecks.exe");
        return new ProcessStartInfo(executable)
        {
            UseShellExecute = false, WorkingDirectory = directory,
            RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = true, CreateNoWindow = true
        };
    }

    private static void CopyBinaries(string source, string target)
    {
        foreach (var file in Directory.EnumerateFiles(source))
        {
            var extension = Path.GetExtension(file);
            if (extension is ".exe" or ".dll" or ".pdb" || file.EndsWith(".deps.json") || file.EndsWith(".runtimeconfig.json"))
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
        }
        foreach (var locale in new[] { "en", "ja", "ko", "runtimes" })
        {
            var directory = Path.Combine(source, locale);
            if (!Directory.Exists(directory)) continue;
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(target, Path.GetRelativePath(source, file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination);
            }
        }
    }

    private static async Task RunFixture(string name, Action completeExpectedExit)
    {
        if (name == "standalone-studio")
        {
            await ExpandedEditorChecks.RunStandalone();
            return;
        }
        if (name == "studio-foreground")
        {
            if (!await ExpandedEditorChecks.RunCrossProcessForeground()) Console.WriteLine(FixtureSkipped);
            return;
        }
        if (name == "image-export")
        {
            await NoteImageExportChecks.Run();
            return;
        }
        if (name == "editor-resume")
        {
            await ExpandedEditorResumeChecks.Run();
            return;
        }
        if (name == "editor-switch")
        {
            await ExpandedEditorChecks.Run();
            return;
        }
        if (name == "todo-visibility")
        {
            await TodoVisibilityChecks.Run();
            return;
        }

        if (name == "todo-history")
        {
            await TodoHistoryChecks.Run();
            return;
        }

        const int count = 5;
        var state = new AppState
        {
            TelemetryEnabled = false, EnableAnimations = true,
            UseCapsuleMode = true, UseDeepCapsuleMode = true,
            ExperimentalEdgeCapsuleHoverPreview = name != "shortcut-input",
            UsePersistentPowerShellProcess = false, McpEnabled = false
        };
        var area = SystemParameters.WorkArea;
        for (var i = 0; i < count; i++)
            state.Papers.Add(new PaperData
            {
                Id = "fixture-" + i, Type = PaperTypes.Note, Content = "short note " + i,
                IsVisible = true, IsCollapsed = true, X = area.Left + 60, Y = area.Top + 60,
                Width = 300, Height = 240, CapsuleSide = DeepCapsuleSides.Right
            });
        if (name.StartsWith("master-queue-merge"))
        {
            state.Papers[2].CapsuleSide = DeepCapsuleSides.Left;
            state.Papers[3].CapsuleSide = DeepCapsuleSides.Left;
            if (name == "master-queue-merge-collapsed")
                state.CapsuleCollapseAllActiveQueues["|" + DeepCapsuleSides.Left] = true;
        }
        if (name == "missing-monitor")
            state.Papers.Add(new PaperData
            {
                Id = "missing-screen", Type = PaperTypes.Note, Content = "keep my coordinates",
                IsVisible = true, IsCollapsed = false, X = 1_000_000, Y = 100, Width = 300, Height = 240
            });
        if (name == "master-queue-membership")
            MasterQueueMembershipChecks.Prepare(state);
        if (name == "master-queue-drop-handoff")
            state.CapsuleCollapseAllActiveQueues["|" + DeepCapsuleSides.Right] = true;
        if (name == "master-queue-lightweight-handoff")
        {
            state.PaperSkin = PaperSkins.Acrylic;
        }
        if (name.StartsWith("controller-"))
            state.CapsuleCollapseAllActiveQueues["|" + DeepCapsuleSides.Right] = true;
        if (name is "todo-context-menu" or "paper-bindings")
            TodoContextMenuChecks.Prepare(state);
        if (name == "paper-bindings")
        {
            state.ExperimentalWindowTethering = true;
            state.TopBarPinnedCount = 1;
        }
        if (name == "edge-expand-foreground")
            EdgeExpandForegroundChecks.Prepare(state);
        if (name == "expanded-paper-display-recovery")
            ExpandedPaperDisplayRecoveryChecks.Prepare(state);
        if (name == "paper-bottom-bar") PaperBottomBarChecks.Prepare(state);
        if (name == "native-free-queues") NativeFreeQueueChecks.Prepare(state);
        if (name == "native-free-queue-review") NativeFreeQueueReviewChecks.Prepare(state);
        var store = new StateStore();
        store.SaveJsonSync(store.SerializeState(state), 1);
        var controller = new AppController();
        var windows = (Dictionary<string, PaperWindow>)Field(controller, "_windows");
        var cache = MarkdownEdgePreviewPreload.For(Dispatcher.CurrentDispatcher);
        var children = new List<(Process Process, int Id)>();
        try
        {
            await controller.StartAsync(createDefaultPaper: false);
            await Dispatcher.CurrentDispatcher.InvokeAsync(static () => { }, DispatcherPriority.Render);
            var visible = windows.Values.Count(window => window.HasVisibleSurface);
            if (name == "paper-bottom-bar")
            {
                PaperBottomBarChecks.Run(controller, windows);
                return;
            }
            if (name == "plugin-capsule-preview")
            {
                await PluginCapsulePreviewChecks.Run(controller, windows["fixture-0"]);
                return;
            }
            if (name == "native-free-queues")
            {
                await NativeFreeQueueChecks.Run(controller, windows, store);
                return;
            }
            if (name == "native-free-queue-review")
            {
                await NativeFreeQueueReviewChecks.Run(controller, windows, store);
                return;
            }
            if (name == "edge-expand-foreground")
            {
                await EdgeExpandForegroundChecks.Run(controller, windows);
                return;
            }
            if (name == "expanded-paper-display-recovery")
            {
                await ExpandedPaperDisplayRecoveryChecks.Run(controller, windows);
                return;
            }
            if (name == "todo-context-menu")
            {
                await TodoContextMenuChecks.Run(controller, windows);
                return;
            }
            if (name == "paper-bindings")
            {
                await TodoContextMenuChecks.RunBindings(controller, windows);
                return;
            }
            if (name == "missing-monitor")
            {
                Require(!windows.ContainsKey("missing-screen"),
                    "ambiguous off-screen paper was restored before the one-shot monitor grace");
                Require(visible == count,
                    "known-monitor capsules waited for an unrelated missing display");
                Require(controller.State.Papers.Single(paper => paper.Id == "missing-screen").X == 1_000_000,
                    "startup overwrote ambiguous coordinates before the grace period");

                await Until(
                    () => windows.TryGetValue("missing-screen", out var missing) &&
                          missing.HasVisibleSurface,
                    "one-shot missing-monitor recovery");
                Require(controller.State.Papers.Single(paper => paper.Id == "missing-screen").X != 1_000_000,
                    "off-screen paper was not rescued after the bounded grace period");
                Require(windows.Values.Count(window => window.HasVisibleSurface) == count + 1,
                    "bounded off-screen rescue hid or duplicated an already-restored paper");
            }
            if (name == "master-queue-drop-handoff")
            {
                MasterQueueDropHandoffChecks.Run(controller);
                return;
            }
            if (name == "master-queue-lightweight-handoff")
            {
                await MasterMaterialHandoffChecks.Run(controller, windows);
                return;
            }
            if (name == "controller-hide-create-reentry")
            {
                await ControllerReentrancyChecks.HideDuringCreate(controller, windows);
                return;
            }
            if (name == "controller-hide-show-reentry")
            {
                await ControllerReentrancyChecks.HideDuringShow(controller, windows);
                return;
            }
            if (name == "controller-zorder-create-reentry")
            {
                await ControllerReentrancyChecks.ZOrderDuringCreate(controller, windows);
                return;
            }
            if (name == "controller-close-delete-reentry")
            {
                await ControllerReentrancyChecks.CloseDuringDelete(controller, windows);
                return;
            }
            if (name == "master-queue-drag-preparation")
            {
                MasterQueueDragPreparationChecks.Run(controller);
                await Until(() => windows.Values.All(window => !window.IsCollapseAllRetracted),
                    "master drag cancelled during layout restored presentation");
                return;
            }
            if (name == "master-queue-hidden-retains-collapse")
            {
                await MasterQueueMembershipChecks.RunVisibilityRetention(controller, windows, store);
                return;
            }
            if (name == "master-queue-hide")
            {
                var margin = controller.DeepCapsuleStartTopMarginForQueue("", EdgeCapsuleEdge.Right);
                Require(controller.TryBeginMasterCapsuleQueueTransfer(
                    "", EdgeCapsuleEdge.Right, margin, out var transfer),
                    "hide fixture transfer did not start");
                controller.HideAllPapers();
                Require(controller.State.Papers.All(paper => !paper.IsVisible),
                    "hide during master transfer did not hide the papers");
                Require(Application.Current.Windows.Cast<Window>().All(window => !window.IsVisible),
                    "hide during master transfer left a master or paper surface visible");
                Require(controller.State.CapsuleCollapseAllActiveQueues.Count == 0,
                    "hide during master transfer persisted temporary collapse");
                Require(!controller.CommitMasterCapsuleQueueTransfer(transfer, new DeviceScreenPoint(100, 100)),
                    "hidden master transfer could still commit after lifecycle cancellation");
                return;
            }
            if (name == "master-queue-disconnect")
            {
                MasterQueueMonitorChecks.Run(controller);
                MasterQueueMonitorChecks.RunFloatingZOrder(controller);
                return;
            }
            if (name == "master-queue-membership")
            {
                await MasterQueueMembershipChecks.RunMembership(controller, windows, store);
                return;
            }
            if (name == "master-queue-mutations")
            {
                await MasterQueueMembershipChecks.RunMutations(controller, windows, store);
                return;
            }
            if (name == "master-queue-cancel")
            {
                controller.SetDeepCapsuleStartTopMargin("", EdgeCapsuleEdge.Right, 80);
                var originalMargin = controller.DeepCapsuleStartTopMarginForQueue("", EdgeCapsuleEdge.Right);
                controller.SaveNow(sync: true);
                controller.SetDeepCapsuleStartTopMargin("", EdgeCapsuleEdge.Right, originalMargin + 20);
                Require(controller.TryBeginMasterCapsuleQueueTransfer(
                    "", EdgeCapsuleEdge.Right, originalMargin, out var cancelled),
                    "cancellable master transfer did not start");
                Require(windows.Values.All(window => window.IsCollapseAllRetracted),
                    "temporary source retraction did not reach the presenters");
                controller.SaveNow(sync: true); // native modal dragging permits unrelated saves
                var duringDrag = store.Load();
                Require(duringDrag.CapsuleCollapseAllActiveQueues.Count == 0,
                    "saving during master drag persisted temporary retraction");
                Require(Math.Abs(duringDrag.DeepCapsuleQueueStartTopMargins["|" + DeepCapsuleSides.Right] - originalMargin) < 0.01,
                    "saving during master drag persisted the preceding vertical preview");
                controller.CancelMasterCapsuleQueueTransfer(cancelled);
                Require(controller.State.Papers.Select(paper => paper.Id).SequenceEqual(
                    Enumerable.Range(0, count).Select(i => "fixture-" + i)),
                    "cancelling master transfer changed paper order");
                Require(controller.State.Papers.All(paper => paper.CapsuleSide == DeepCapsuleSides.Right),
                    "cancelling master transfer changed queue membership");
                await Until(() => windows.Values.All(window => !window.IsCollapseAllRetracted),
                    "cancelled master queue restored presentation");
                Require(controller.TryBeginMasterCapsuleQueueTransfer(
                    "", EdgeCapsuleEdge.Right, originalMargin, out var repeated),
                    "cancelled master drag stranded the transfer gate");
                controller.CancelMasterCapsuleQueueTransfer(cancelled); // late completion from the old native loop
                Require(windows.Values.All(window => window.IsCollapseAllRetracted),
                    "old transfer cancellation canceled the newer transfer");
                Require(!controller.CommitMasterCapsuleQueueTransfer(cancelled, new DeviceScreenPoint(100, 100)),
                    "old transfer committed over a newer transfer");
                controller.CancelMasterCapsuleQueueTransfer(repeated);
                await Until(() => windows.Values.All(window => !window.IsCollapseAllRetracted),
                    "repeated master queue restored presentation");
                Require(controller.State.DeepCapsuleQueueStartTopMargins.TryGetValue(
                        "|" + DeepCapsuleSides.Right, out var restoredMargin) &&
                        Math.Abs(restoredMargin - originalMargin) < 0.01,
                    "cancelling master transfer lost the existing source anchor");
                MasterQueueMembershipChecks.RunAbsentMarginCancellation(controller, store);
                return;
            }
            if (name.StartsWith("master-queue-merge"))
            {
                var targetCollapsed = name == "master-queue-merge-collapsed";
                // The source is expanded in both cases; an existing target owns its collapse state.
                var sourceMargin = controller.DeepCapsuleStartTopMarginForQueue("", EdgeCapsuleEdge.Right);
                Require(controller.TryBeginMasterCapsuleQueueTransfer(
                    "", EdgeCapsuleEdge.Right, sourceMargin, out var transfer),
                    "merge transfer did not start");
                Require(WindowWorkAreaHelper.TryGetMonitorGeometryForDevice(null, out var monitor),
                    "merge monitor geometry");
                var drop = new DeviceScreenPoint(monitor.WorkArea.Left + 10, monitor.WorkArea.Top + 100);
                double? haloCenterY = null;
                if (targetCollapsed)
                {
                    controller.PreviewFreeMasterQueueDropGhost(transfer, drop);
                    var ghost = typeof(AppController).GetField("_nativeQueueDropGhost", Private)!.GetValue(controller);
                    var haloWindow = (Window)typeof(EdgeCapsuleQueueDropGhost).GetField("_window", Private)!.GetValue(ghost)!;
                    Require(WindowNative.TryGetWindowDeviceBounds(haloWindow, out var bounds), "folded merge halo bounds");
                    haloCenterY = monitor.DeviceYToLocalDip(bounds.Top + bounds.Height / 2.0);
                }
                Require(controller.CommitMasterCapsuleQueueTransfer(transfer, drop),
                    "master transfer into existing queue did not commit");
                controller.EndFreeMasterQueueDropGhost();
                if (haloCenterY is { } previewY)
                {
                    var targetMaster = controller.MasterCapsuleForQueue("", EdgeCapsuleEdge.Left)!;
                    Require(Math.Abs(previewY - targetMaster.AnchorTop - PaperLayoutDefaults.CapsuleHeight / 2) <= 1 / monitor.DpiScaleY,
                        "folded merge halo must be centered on the actual master landing");
                }
                var expectedOrder = new[] { "fixture-2", "fixture-3", "fixture-0", "fixture-1", "fixture-4" };
                Require(controller.State.Papers.Select(paper => paper.Id).SequenceEqual(expectedOrder),
                    "merge did not append source members in their original order");
                Require(controller.State.Papers.All(paper => paper.CapsuleSide == DeepCapsuleSides.Left),
                    "merge left source members behind");
                await Until(() => windows.Values.All(window => window.IsCollapseAllRetracted == targetCollapsed),
                    "merged queue retained target collapse state");
                controller.SaveNow(sync: true);
                var saved = store.Load();
                Require(saved.Papers.Select(paper => paper.Id).SequenceEqual(expectedOrder),
                    "merged member order did not survive persistence");
                Require(saved.CapsuleCollapseAllActiveQueues.Values.Any(active => active) == targetCollapsed,
                    "merged collapse state did not survive persistence");
                return;
            }
            if (name == "master-queue-transfer")
            {
                var sourceMargin = controller.DeepCapsuleStartTopMarginForQueue(
                    "",
                    EdgeCapsuleEdge.Right);
                Require(
                    controller.TryCreateMasterQueueFloatingDragHostOptions(
                        "",
                        EdgeCapsuleEdge.Right,
                        "▾",
                        count.ToString(),
                        out var floatingOptions),
                    "master queue did not create a floating drag presentation");
                Require(
                    floatingOptions.Shape.Kind == EdgeCapsuleSurfaceKind.FloatingFree &&
                    Math.Abs(
                        floatingOptions.Shape.WindowWidthDip -
                        PaperLayoutDefaults.CapsuleWidth) < 0.01 &&
                    floatingOptions.Icon == "▾" &&
                    floatingOptions.Label == count.ToString(),
                    "master queue drag does not reuse the ordinary FloatingFree capsule shape");
                Require(
                    controller.TryBeginMasterCapsuleQueueTransfer(
                        "",
                        EdgeCapsuleEdge.Right,
                        sourceMargin,
                        out var transfer),
                    "master queue transfer did not start");
                Require(
                    windows.Values.All(window => window.IsCollapseAllRetracted),
                    "master drag did not temporarily retract the source queue");
                Require(
                    controller.State.CapsuleCollapseAllActiveQueues.Count == 0,
                    "temporary master-drag retraction changed persistent collapse state");

                Require(
                    WindowWorkAreaHelper.TryGetMonitorGeometryForDevice(
                        null,
                        out var monitor),
                    "master transfer test monitor");
                var drop = new DeviceScreenPoint(
                    monitor.WorkArea.Left + Math.Max(1, monitor.WorkArea.Width / 4),
                    monitor.WorkArea.Top + Math.Max(1, monitor.WorkArea.Height / 3));
                var rightDrop = new DeviceScreenPoint(
                    monitor.WorkArea.Left + Math.Max(1, monitor.WorkArea.Width * 3 / 4),
                    drop.Y);
                Require(
                    MasterCapsuleQueueTransferPolicy.TryResolveTarget(
                        rightDrop,
                        "",
                        EdgeCapsuleEdge.Left,
                        count + 1,
                        controller.DeepCapsuleGap,
                        out var rightTarget) &&
                    rightTarget.Edge == EdgeCapsuleEdge.Right,
                    "master transfer did not resolve the target monitor's right half to the right queue");
                Require(
                    MasterCapsuleQueueTransferPolicy.TryResolveTarget(
                        drop,
                        "",
                        EdgeCapsuleEdge.Right,
                        count + 1,
                        controller.DeepCapsuleGap,
                        out var leftTarget) &&
                    leftTarget.Edge == EdgeCapsuleEdge.Left,
                    "master transfer did not resolve the target monitor's left half to the left queue");
                Require(
                    controller.CommitMasterCapsuleQueueTransfer(
                        transfer,
                        drop),
                    "master queue transfer did not commit");

                var expectedMonitor =
                    WindowWorkAreaHelper.NormalizeQueueMonitorDeviceName(
                        monitor.DeviceName);
                Require(
                    controller.State.Papers.Take(count).All(paper =>
                        paper.CapsuleSide == DeepCapsuleSides.Left &&
                        string.Equals(
                            paper.CapsuleMonitorDeviceName,
                            expectedMonitor,
                            StringComparison.Ordinal)),
                    "master transfer did not move every queue member to the target monitor/edge");
                Require(
                    controller.State.CapsuleCollapseAllActiveQueues.Count == 0,
                    "temporary master-drag retraction leaked into the committed queue");

                Require(
                    MasterCapsuleQueueTransferPolicy.TryResolveTarget(
                        drop,
                        "",
                        EdgeCapsuleEdge.Right,
                        count + 1,
                        controller.DeepCapsuleGap,
                        out var target),
                    "master transfer target policy did not resolve");
                Require(
                    Math.Abs(
                        controller.DeepCapsuleStartTopMarginForQueue(
                            expectedMonitor,
                            EdgeCapsuleEdge.Left) -
                        target.StartTopMargin) < 0.01,
                    "master transfer did not preserve the drop height as the new queue anchor");
                await Until(
                    () => windows.Values.All(window => window.IsDeepCapsuleSlotVisible),
                    "master-transferred queue presentation");
                return;
            }
            if (name == "early-exit")
            {
                controller.Exit();
                Require(!controller.IsRunning, "early application exit did not complete");
                completeExpectedExit();
                return;
            }
            if (name == "cancel-prewarm")
            {
                controller.HideAllPapers();
                await (Task)Field(controller, "_startupShellPrewarmTask");
                await Until(() => cache.PendingCount == 0, "cancelled preview drain");
                Require(windows.Values.All(window => !window.HasVisibleSurface) && cache.ArtifactCount == 0,
                    "deferred startup resurrected a hidden surface or its cache");
                return;
            }
            if (name == "early-expand")
            {
                windows["fixture-0"].ActivateFromEdgeShortcut();
                Require(windows["fixture-0"].IsShellBuilt && windows["fixture-0"].HasExpandedPaperSurface,
                    "early demand did not construct and show the selected paper");
            }
            await Until(() => windows.Values.All(window => window.IsShellBuilt), "shell drain");
            // A hidden edge anchor legitimately defers optional preload while its paper is
            // expanded. Startup correctness is not defined by the cache's pending count.
            if (name == "early-expand")
            {
                var first = windows["fixture-0"];
                var editor = Field(first, "_noteBox");
                editor.GetType().GetProperty("Text")!.SetValue(editor, "edited during startup");
                first.CommitPendingNoteContentForSave();
                await Dispatcher.CurrentDispatcher.InvokeAsync(static () => { }, DispatcherPriority.ApplicationIdle);
                Require(first.HasExpandedPaperSurface &&
                    controller.State.Papers.Single(paper => paper.Id == "fixture-0").Content == "edited during startup",
                    "startup completion withdrew the requested paper or lost its edit");
            }
            if (name == "shortcut-input")
            {
                // Exercise the real dispatcher, editor and Mini surface without injecting system-wide keystrokes.
                var dispatch = typeof(AppController).GetMethod("OnGlobalHotkeyInvoked", Private)!;
                async Task InvokeShortcut(string id, string keys, int elapsed = 0)
                {
                    Require(ShortcutGesture.TryParse(keys, out var gesture), "fixture shortcut");
                    dispatch.Invoke(controller, [id, gesture, Environment.TickCount64 - elapsed]);
                    // Queue behind the hotkey but ahead of any release it posts at the same priority.
                    if (elapsed > 0)
                        await Dispatcher.CurrentDispatcher.InvokeAsync(() =>
                            Require(windows.Values.All(w => !w.IsEdgeCapsulePreviewOpen && !controller.IsEdgeCapsulePreviewOwner(w)),
                                "released hold opened a transient preview"), DispatcherPriority.Input);
                    await Dispatcher.CurrentDispatcher.InvokeAsync(static () => { }, DispatcherPriority.ApplicationIdle);
                }

                await InvokeShortcut(GlobalShortcutCatalog.NewNote, "Ctrl+Alt+N");
                var note = controller.State.Papers.Single(p => !p.Id.StartsWith("fixture-"));
                var window = windows[note.Id];
                var editor = (MarkdownTextBox)Field(window, "_noteBox");
                Require(editor.IsKeyboardFocusWithin && !editor.IsPreviewMode,
                    $"new note focus: active={window.IsActive}, visible={window.IsVisible}, showActivated={window.ShowActivated}, " +
                    $"preview={editor.IsPreviewMode}, focused={Keyboard.FocusedElement?.GetType().Name}");
                TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, Keyboard.FocusedElement, "a"));
                window.CommitPendingNoteContentForSave();
                Require(note.Content == "a", "first character was lost without a mouse click");

                await InvokeShortcut("preview.right.1", "Ctrl+Alt+1");
                Require(windows.Values.Count(w => w.IsEdgeCapsulePreviewOpen) == 1 && editor.IsKeyboardFocusWithin,
                    "shortcut must preview without hover or taking editor focus");
                await InvokeShortcut("preview.right.1", "Ctrl+Alt+1");
                Require(windows.Values.All(w => !w.IsEdgeCapsulePreviewOpen) && editor.IsKeyboardFocusWithin,
                    "second tap must dismiss the preview without taking focus");

                controller.State.HoldEdgeShortcutToPreview = true;
                // Simulate release after the threshold but before the first preview frame.
                await InvokeShortcut("edge.right.1", "Ctrl+Alt+1", elapsed: 205);
                Require(controller.State.Papers.Where(p => p.Id.StartsWith("fixture-")).All(p => p.IsCollapsed) &&
                        windows.Values.All(w => !w.IsEdgeCapsulePreviewOpen) && editor.IsKeyboardFocusWithin,
                    "late release incorrectly launched a paper");
                await InvokeShortcut("preview.right.1", "Ctrl+Alt+1", elapsed: 205);
                Require(windows.Values.All(w => !w.IsEdgeCapsulePreviewOpen),
                    "released dedicated hold left a preview open");

                // Hiding a paper cancels interactions even when the same editor survives.
                Keyboard.ClearFocus();
                Require(editor.IsPreviewMode && !editor.IsKeyboardFocusWithin, "editor did not leave edit mode");
                window.FocusNewNoteFromShortcut();
                window.CancelCurrentPaperBodyInteractions();
                await Dispatcher.CurrentDispatcher.InvokeAsync(static () => { }, DispatcherPriority.ApplicationIdle);
                Require(editor.IsPreviewMode && !editor.IsKeyboardFocusWithin,
                    "a cancelled shortcut stole focus back into the editor");

                await InvokeShortcut("edge.right.1", "Ctrl+Alt+1");
                Require(controller.State.Papers.Count(p => p.Id.StartsWith("fixture-") && !p.IsCollapsed) == 1,
                    "short tap did not launch exactly one capsule");
                return;
            }
            if (name == "startup")
                Require(windows.Count == count && windows.Values.All(window => window.HasVisibleSurface),
                    "startup did not restore the requested visible papers");
            if (name == "real-exit-scripts")
            {
                var registry = (IDictionary)typeof(ScriptExecutionService).GetField("PersistentScriptProcesses", Private)!.GetValue(null)!;
                for (var i = 0; i < 3; i++)
                {
                    var start = ChildStart(AppContext.BaseDirectory);
                    start.ArgumentList.Add("--sleep-child");
                    var process = Process.Start(start)!;
                    children.Add((process, process.Id));
                    Console.WriteLine("SCRIPT_CHILD " + process.Id);
                    Require(await process.StandardOutput.ReadLineAsync() == "ready", "script fixture did not start");
                    registry.Add("fixture-script-" + i, process);
                }
            }
            if (name.StartsWith("real-exit"))
            {
                var editor = Field(windows["fixture-0"], "_noteBox");
                editor.GetType().GetProperty("Text")!.SetValue(editor, "pending editor text at exit");
                controller.Exit();
                Require(!controller.IsRunning, "application exit did not complete");
                Require(children.All(child => ProcessHasExited(child.Id)),
                    "script survived product exit before fixture cleanup");
                completeExpectedExit();
                return;
            }
            var surfaces = Application.Current.Windows.Cast<Window>().ToArray();
            controller.Dispose();
            Require(surfaces.All(window => !window.IsVisible), "visible surfaces remained after dispose");
        }
        finally
        {
            controller.Dispose();
            foreach (var (process, id) in children)
            {
                try
                {
                    using var remaining = Process.GetProcessById(id);
                    if (!remaining.HasExited) remaining.Kill(entireProcessTree: true);
                }
                catch { }
                finally { process.Dispose(); }
            }
        }
    }

    private static bool ProcessHasExited(int id)
    {
        try { using var process = Process.GetProcessById(id); return process.HasExited; }
        catch (ArgumentException) { return true; }
    }

    private static object Field(object target, string name) =>
        target.GetType().GetField(name, Private)?.GetValue(target) ??
        target.GetType().GetProperty(name, Private)?.GetValue(target) ??
        throw new MissingMemberException(target.GetType().FullName, name);
    private static async Task Until(Func<bool> ready, string name)
    {
        var started = Stopwatch.GetTimestamp();
        while (!ready())
        {
            if (Stopwatch.GetElapsedTime(started).TotalSeconds > 12) throw new TimeoutException(name);
            await Task.Delay(10);
        }
    }
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}


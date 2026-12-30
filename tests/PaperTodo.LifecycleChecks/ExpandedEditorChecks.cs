using System;
using System.IO;
using System.Text;
using System.Windows.Media.Imaging;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit.Search;
using PaperTodo;

internal static class ExpandedEditorChecks
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static async Task RunStandalone()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "studio-files");
        Directory.CreateDirectory(root);
        var recovery = new StandaloneStudioRecovery(Path.Combine(root, "recovery"));
        var mainPath = Path.Combine(AppContext.BaseDirectory, "data.json");
        var mainBytes = Encoding.UTF8.GetBytes("{\"papers\":[{\"content\":\"private paper\"}],\"theme\":\"dark\",\"noteTextBold\":true}");
        File.WriteAllBytes(mainPath, mainBytes);
        var defaultImages = Path.Combine(AppContext.BaseDirectory, "note-assets.lmdb");
        File.WriteAllText(defaultImages, "must remain untouched");
        var settings = StandaloneStudioSettings.Load();
        Check(settings.Theme == "dark" && settings.NoteTextBold && settings.Papers.Count == 0,
            "Standalone settings loaded papers or lost main-workspace preferences");
        var note = Path.Combine(root, "Note.MD");
        const string original = "- first\n- second";
        File.WriteAllText(note, original, new UTF8Encoding(false));
        var initialRenderMode = settings.MarkdownRenderMode;
        settings.MarkdownRenderMode = MarkdownRenderModes.Off;
        var window = new StandaloneStudioWindow(settings, recovery);
        window.Show();
        var launch = StartupCommand.Parse(["--studio", "--standalone", "--file", note]);
        Check(launch.Kind == StartupCommandKind.Studio && launch.Standalone && launch.FilePath == note,
            "The standalone file command did not preserve its path or select standalone Studio");
        window.Initialize(launch.FilePath);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(window.Editor.Text == original && !window.Document.IsDirty, "Opening changed file text");
        var semanticField = typeof(StandaloneStudioWindow).GetField("_semantics", Private)!;
        var semantics = (MarkdownSemanticDocument)semanticField.GetValue(window)!;
        Check(window.Editor.MarkdownRenderMode == MarkdownRenderModes.Off && !semantics.HasCurrentSnapshot,
            "Opening a standalone Markdown file in Off built an unnecessary semantic snapshot");
        var refreshAppearance = typeof(StandaloneStudioWindow).GetMethod("RefreshAppearance", Private)!;
        foreach (var mode in new[] { MarkdownRenderModes.Basic, MarkdownRenderModes.Full, MarkdownRenderModes.Off, initialRenderMode })
        {
            settings.MarkdownRenderMode = mode;
            refreshAppearance.Invoke(window, null);
            Check(ReferenceEquals(semanticField.GetValue(window), semantics) &&
                semantics.HasCurrentSnapshot == (mode != MarkdownRenderModes.Off) &&
                window.Editor.Text == original && !window.Document.IsDirty,
                "Standalone Studio mode switch retained an unwanted snapshot, replaced the semantic owner or changed source");
        }
        window.Editor.CaretOffset = window.Editor.Text.Length;
        window.Editor.Select(window.Editor.Text.Length, 0);
        window.Editor.TextArea.Focus();
        ApplicationCommands.Find.Execute(null, window.Editor.TextArea);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var search = Descendants<SearchPanel>(window).Single();
        var searchBox = Descendants<TextBox>(search).First();
        searchBox.Text = "no matching text";
        searchBox.Focus();
        Check(searchBox.IsKeyboardFocused, "Search box did not receive keyboard focus");
        RaiseKey(searchBox, Key.Enter);
        RaiseKey(searchBox, Key.Back);
        Check(window.Editor.Text == original && !window.Document.IsDirty,
            "Search input modified the Markdown document");
        search.Close();
        window.Editor.TextArea.Focus();
        RaiseKey(window.Editor.TextArea, Key.Enter);
        Check(window.Editor.Text == original + "\n- ",
            "Markdown continuation changed the file's LF line endings");
        window.Editor.Undo();
        window.Editor.Document.Insert(window.Editor.Text.Length, "\nnew content");
        var changed = window.Editor.Text;
        ChooseNext(Strings.Get("StudioSaveAndOpen"));
        window.ActivateDocument(note);
        Check(window.Editor.Text == changed && window.Document.SavedText == changed && File.ReadAllText(note) == changed,
            "Save-and-open of the same path reinstalled a stale candidate");

        // Simulate the external edit only after saving and reopening the same path.
        var save = typeof(StandaloneStudioWindow).GetMethod("SaveDocument", Private)!;
        var external = changed.ToUpperInvariant();
        var timestamp = File.GetLastWriteTimeUtc(note);
        File.WriteAllText(note, external, new UTF8Encoding(false));
        File.SetLastWriteTimeUtc(note, timestamp);
        Check((bool)save.Invoke(window, null)! && File.ReadAllText(note) == external,
            "Saving an unmodified editor overwrote another program's changes");

        var imagePath = Path.Combine(root, "image.png");
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32,
            null, new byte[] { 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255, 0, 0, 255, 255 }, 8)));
        using (var stream = File.Create(imagePath)) encoder.Save(stream);
        window.Editor.Select(2, 3);
        var dropTarget = typeof(StandaloneStudioWindow).GetMethod("TryGetImageDropTarget", Private)!;
        var startRect = window.Editor.GetRectFromCharacterIndex(0, false);
        var dropPoint = window.Editor.TextArea.TextView.TranslatePoint(
            new Point(startRect.X + 0.1, startRect.Y + startRect.Height / 2), window.Editor);
        object[] targetArgs = [dropPoint, 0, Rect.Empty];
        Check((bool)dropTarget.Invoke(window, targetArgs)! && (int)targetArgs[1] == 0,
            "Image drop hit testing did not resolve the pointer's document position");
        typeof(StandaloneStudioWindow).GetMethod("ShowImageDropCaret", Private)!.Invoke(window, [targetArgs[2]]);
        Check(window.Editor.Text == changed && window.Editor.SelectionStart == 2 && window.Editor.SelectionLength == 3,
            "Image drag preview changed the document or its selection");
        typeof(StandaloneStudioWindow).GetMethod("HideImageDropCaret", Private)!.Invoke(window, null);
        var drop = typeof(StandaloneStudioWindow).GetMethod("DropImageData", Private)!;
        var droppedImage = new DataObject(DataFormats.FileDrop, new[] { imagePath });
        drop.Invoke(window, [droppedImage, new Point(-1, -1)]);
        Check(window.Editor.Text == changed, "An image dropped outside the body was inserted");
        drop.Invoke(window, [droppedImage, dropPoint]);
        Check(window.Editor.Text.StartsWith("![", StringComparison.Ordinal) && window.Editor.Text.EndsWith(changed, StringComparison.Ordinal),
            "Image drop used the old caret or replaced the existing selection");
        Check(window.Editor.IsImageReferenceLineForSemanticPresentation(window.Editor.Document.GetLineByNumber(1)),
            "The Markdown image marker fast path missed a standalone file-path reference");
        window.Editor.Undo();
        Check(window.Editor.Text == changed, "Image drop did not undo as one edit");

        // Without a bitmap the same PaperTodo-looking text is ordinary literal file source.
        var sourceOnly = new DataObject(DataFormats.UnicodeText, "![literal](i:123)");
        var sourcePaste = new DataObjectPastingEventArgs(sourceOnly, false, DataFormats.UnicodeText)
            { RoutedEvent = DataObject.PastingEvent };
        window.Editor.RaiseEvent(sourcePaste);
        Check(!sourcePaste.CommandCancelled && sourcePaste.DataObject == sourceOnly && window.Editor.Text == changed,
            "File Markdown paste consumed or rewrote a literal PaperTodo-looking reference without image bytes");
        var copiedImage = new DataObject(DataFormats.UnicodeText, "![image|100%](i:123)");
        ClipboardHelper.AddImageFormats(copiedImage, encoder.Frames[0]);
        window.Editor.Select(window.Editor.Text.Length, 0);
        var imagePaste = new DataObjectPastingEventArgs(copiedImage, false, DataFormats.UnicodeText)
            { RoutedEvent = DataObject.PastingEvent };
        window.Editor.RaiseEvent(imagePaste);
        Check(imagePaste.CommandCancelled && window.Editor.Text.Contains("file:", StringComparison.Ordinal) &&
              !window.Editor.Text.Contains("i:123", StringComparison.Ordinal) && Directory.GetFiles(recovery.AssetsDirectory).Length > 0,
            "Copied PaperTodo image was pasted as an unusable database reference");
        window.Editor.Undo();
        Check(window.Editor.Text == changed, "Copied image paste did not undo as one edit");
        window.Editor.CaretOffset = window.Editor.Text.Length;
        window.Editor.Select(window.Editor.Text.Length, 0);
        Check(window.Editor.InsertImagesFromFiles([imagePath]) == 1, "Temporary image import failed");
        window.PreserveForSessionEnding();
        var scene = recovery.Load()!;
        Check(scene.Text == window.Editor.Text && Directory.GetFiles(recovery.AssetsDirectory).Length > 0,
            "Recovery did not retain both text and temporary images");
        ChooseNext(Strings.Get("CommonCancel"));
        Check(!(bool)save.Invoke(window, null)! && window.Document.IsDirty && window.Editor.Text == scene.Text &&
              File.ReadAllText(note) == external && Directory.GetFiles(recovery.AssetsDirectory).Length > 0 &&
              (!Directory.Exists(Path.Combine(root, "Note.assets")) || Directory.GetFiles(Path.Combine(root, "Note.assets")).Length == 0),
            "Canceling an external edit conflict changed the file, draft or published images");
        ChooseNext(Strings.Get("StudioOverwrite"));
        Check((bool)save.Invoke(window, null)! && File.ReadAllText(note) == window.Editor.Text && !window.Document.IsDirty,
            "Confirmed overwrite did not publish the edited document");
        Check(!window.Editor.Text.Contains(recovery.RootDirectory, StringComparison.OrdinalIgnoreCase) &&
              window.Editor.Text.Contains(".assets/", StringComparison.Ordinal) &&
              Directory.GetFiles(Path.Combine(root, "Note.assets")).Length > 0,
            "Saved Markdown still depended on temporary image files");
        window.Editor.Undo();
        Check(window.Editor.Text == changed, "Saving images added a separate undo step");
        window.Editor.Redo();
        Check((bool)save.Invoke(window, null)!, "Redo image save failed");

        // Reference-style images store their URL in a later definition. Mixed inline
        // and reference syntax must publish every temporary image, in source URL order.
        var source = new StandaloneStudioImages(recovery.AssetsDirectory) { DocumentPath = note };
        foreach (var markdown in new[] { "![x](pics/a(1).png)", "![x](pics/a(1).png \"caption\")" })
            Check(source.TryParseReference(markdown, out var reference) &&
                  reference.ImageId == Path.Combine(root, "pics", "a(1).png"),
                "Local image syntax included a title in its path or lost balanced parentheses");
        var imported = source.ImportImageFiles(StandaloneStudioImages.OwnerId, [imagePath, imagePath]);
        var first = new Uri(imported[0].Id).AbsoluteUri;
        var second = new Uri(imported[1].Id).AbsoluteUri;
        using (var prepared = source.PrepareSave($"![a][img]\n![b]({second})\n![a again][img]\n\n[img]: {first}", note))
        {
            Check(!prepared.Text.Contains("file:", StringComparison.OrdinalIgnoreCase) &&
                  prepared.Text.Contains("[img]: Note.assets/", StringComparison.Ordinal),
                "Mixed reference/inline image save left a temporary URL");
        }

        window.Editor.Document.Insert(window.Editor.Text.Length, "\nunsaved");
        var unsaved = window.Editor.Text;
        ChooseNext(Strings.Get("CommonCancel"));
        window.Close();
        Check(window.IsVisible && window.Document.IsDirty && window.Editor.Text == unsaved && recovery.HasSnapshot,
            "Canceling close discarded the edit or its recovery scene");
        Check((bool)save.Invoke(window, null)!, "Saving after canceled close failed");
        window.Close();
        Check(!recovery.HasSnapshot, "Normal close retained a stale recovery scene");

        // The file's final image is adjacent to EOF, not a paper-note structural anchor.
        // Its relative path must still resolve to actual image data in the rendered window.
        const string tailText = "Title\r\n![tail](image.png)";
        var tailPath = Path.Combine(root, "tail-image.md");
        File.WriteAllText(tailPath, tailText, new UTF8Encoding(false));
        settings.MarkdownRenderMode = MarkdownRenderModes.Full;
        var tailWindow = new StandaloneStudioWindow(settings,
            new StandaloneStudioRecovery(Path.Combine(root, "tail-recovery")));
        tailWindow.Show();
        tailWindow.Initialize(tailPath);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var imageLine = tailWindow.Editor.Document.GetLineByNumber(2);
        object?[] imageArgs = [imageLine, null, null];
        Check(tailWindow.Editor.Text == tailText && !tailWindow.Document.IsDirty &&
            (bool)typeof(MarkdownTextBox).GetMethod("TryGetImageReferenceForLine", Private)!.Invoke(tailWindow.Editor, imageArgs)! &&
            imageArgs[2] is NoteImageAsset asset && asset.Id == imagePath,
            "Opening a file with a final relative image added an anchor or lost its image data");
        Check((bool)save.Invoke(tailWindow, null)! &&
            File.ReadAllBytes(tailPath).SequenceEqual(new UTF8Encoding(false).GetBytes(tailText)),
            "Saving a trailing-image file changed the original source or line endings");
        tailWindow.Close();
        settings.MarkdownRenderMode = initialRenderMode;

        // Saving source must retain imported bytes even when Markdown currently treats
        // their references as code (including an unfinished fence) or as an ordinary link.
        var literalRecovery = new StandaloneStudioRecovery(Path.Combine(root, "literal-recovery"));
        var literalImages = new StandaloneStudioImages(literalRecovery.AssetsDirectory);
        var literalAsset = literalImages.ImportImageFiles(StandaloneStudioImages.OwnerId, [imagePath]).Single();
        var literalUri = new Uri(literalAsset.Id).AbsoluteUri;
        var literalReference = literalImages.CreateReference(literalAsset.Id);
        var outsideReference = "![outside](" + new Uri(imagePath).AbsoluteUri + ")";
        var literalText = $"{literalReference}\n{outsideReference}\n\n```md\n{literalReference}\n```\n" +
            $"`{literalReference}`\n{literalReference[1..]}\n\n```\n{literalReference}\n![paper](i:123)";
        var literalPath = Path.Combine(root, "literal-note.md");
        var literalDocument = StandaloneStudioDocument.New();
        literalDocument.Text = literalText;
        using (var prepared = literalImages.PrepareSave(literalText, literalPath))
        {
            literalDocument.Save(literalPath, prepared.Text);
            prepared.Committed = true;
        }
        literalRecovery.Save(literalDocument);
        literalRecovery.Discard();
        var publishedImages = Directory.GetFiles(Path.Combine(root, "literal-note.assets"));
        Check(!File.Exists(literalAsset.Id) && publishedImages.Length == 1 &&
              File.ReadAllBytes(publishedImages[0]).SequenceEqual(File.ReadAllBytes(imagePath)),
            "Closing a saved source document lost its imported image or published duplicate copies");
        var publishedUrl = "literal-note.assets/" + Path.GetFileName(publishedImages[0]);
        Check(File.ReadAllText(literalPath) == literalText.Replace(literalUri, publishedUrl, StringComparison.Ordinal),
            "Saving source left a temporary image URL or changed an unrelated file/database reference");

        foreach (var extension in new[] { ".txt", ".html" })
        {
            var textPath = Path.Combine(root, "source" + extension);
            const string literal = "![literal](i:123)";
            File.WriteAllText(textPath, literal, new UTF8Encoding(false));
            var textWindow = new StandaloneStudioWindow(settings, recovery);
            textWindow.Show();
            textWindow.Initialize(textPath);
            Check(textWindow.Editor.Text == literal && !textWindow.Document.IsDirty,
                "Plain text acquired a Markdown image anchor newline");
            textWindow.Editor.Text = "prefixsuffix";
            textWindow.Editor.Select(6, 0);
            var data = new DataObject(DataFormats.UnicodeText, literal);
            var paste = new DataObjectPastingEventArgs(data, false, DataFormats.UnicodeText) { RoutedEvent = DataObject.PastingEvent };
            textWindow.Editor.RaiseEvent(paste);
            Check(!paste.CommandCancelled && (string)paste.DataObject.GetData(DataFormats.UnicodeText) == literal,
                "Plain-text paste rewrote an internal image-looking sequence");
            var plainImagePaste = new DataObjectPastingEventArgs(copiedImage, false, DataFormats.UnicodeText)
                { RoutedEvent = DataObject.PastingEvent };
            textWindow.Editor.RaiseEvent(plainImagePaste);
            Check(!plainImagePaste.CommandCancelled && textWindow.Editor.Text == "prefixsuffix",
                "Plain text imported a bitmap instead of retaining its clipboard text");
            Check((bool)save.Invoke(textWindow, null)!, "Plain text save failed");
            textWindow.Close();
        }

        var recovered = StandaloneStudioDocument.New();
        recovered.Text = "recover this";
        recovery.Save(recovered);
        Directory.CreateDirectory(recovery.AssetsDirectory);
        var protectedImage = Path.Combine(recovery.AssetsDirectory, "retained.png");
        File.Copy(imagePath, protectedImage);
        var restoreWindow = new StandaloneStudioWindow(settings, recovery);
        restoreWindow.Show();
        _ = Dispatcher.CurrentDispatcher.BeginInvoke((Action)(() =>
            Application.Current.Windows.OfType<Window>().Single(dialog => dialog.Owner == restoreWindow).Close()), DispatcherPriority.Background);
        restoreWindow.Initialize(null);
        Check(!restoreWindow.IsVisible && recovery.Load()!.Text == "recover this" && File.Exists(protectedImage),
            "Canceling recovery discarded the previous document or its images");
        recovery.Discard();
        Check(File.ReadAllBytes(mainPath).SequenceEqual(mainBytes) && File.ReadAllText(defaultImages) == "must remain untouched",
            "Standalone mode modified the normal workspace or image database");
        Theme.SettingsOverride = null;
        Theme.Invalidate();

        void ChooseNext(string action) => Dispatcher.CurrentDispatcher.BeginInvoke((Action)(() =>
        {
            var dialog = Application.Current.Windows.OfType<Window>().Single(candidate => candidate.Owner == window);
            var button = Descendants<Button>(dialog).Single(button => Equals(button.Content, action));
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }), DispatcherPriority.Background);

        void RaiseKey(UIElement target, Key key) => target.RaiseEvent(new KeyEventArgs(
            Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), Environment.TickCount, key)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    }

    internal static async Task<bool> RunCrossProcessForeground()
    {
        var state = new AppState { TelemetryEnabled = false, EnableAnimations = false,
            McpEnabled = false, UsePersistentPowerShellProcess = false };
        var store = new StateStore();
        store.SaveJsonSync(store.SerializeState(state), 1);
        using var controller = new AppController();
        await controller.StartAsync(createDefaultPaper: false);
        controller.OpenStudio();
        var studio = Application.Current.Windows.OfType<ExpandedEditorWindow>().Single();
        var studioHwnd = new WindowInteropHelper(studio).Handle;
        var name = "PaperTodo-studio-foreground-" + Guid.NewGuid().ToString("N");
        using var primary = new SingleInstanceHelper(name, name);
        Check(primary.TryAcquire(), "Foreground fixture could not own its isolated mutex");
        var received = 0;
        // Same dispatch boundary as App: the pipe callback reaches the real UI thread
        // and product startup command. Random names cannot target an installed instance.
        primary.StartListener(args => Application.Current.Dispatcher.Invoke(() =>
        {
            var before = WindowNative.ForegroundWindow;
            var result = controller.ExecuteStartupCommand(StartupCommand.Parse(args));
            received++;
            Console.WriteLine($"FOREGROUND receive={received} before=0x{before:X} after=0x{WindowNative.ForegroundWindow:X}");
            return result;
        }));
        var start = Program.ChildStart(AppContext.BaseDirectory);
        start.ArgumentList.Add("--studio-foreground-launcher");
        start.ArgumentList.Add(name); start.ArgumentList.Add(name);
        using var launcher = Process.Start(start) ?? throw new InvalidOperationException("No foreground launcher");
        var errors = launcher.StandardError.ReadToEndAsync();
        var cursorSaved = WindowNative.TryGetCursorScreenPosition(out var cursor);
        var policyRead = SystemParametersInfo(0x2000, 0, out var foregroundLockTimeout, 0);
        Console.WriteLine($"FOREGROUND environment OS={Environment.OSVersion} interactive={Environment.UserInteractive} " +
            $"session={Process.GetCurrentProcess().SessionId} primary={Environment.ProcessId} launcher={launcher.Id} " +
            $"target=0x{studioHwnd:X} lockTimeout={(policyRead ? foregroundLockTimeout.ToString() : "unknown")} " +
            $"debugger={Debugger.IsAttached}");
        try
        {
            var ready = (await launcher.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5)))?.Split(' ');
            Check(ready is { Length: 4 } && ready[0] == "READY", "Launcher did not publish its native HWND and input point");
            var launcherHwnd = new IntPtr(long.Parse(ready![1], CultureInfo.InvariantCulture));
            var point = new Point(double.Parse(ready[2], CultureInfo.InvariantCulture), double.Parse(ready[3], CultureInfo.InvariantCulture));
            foreach (var minimized in new[] { false, true })
            {
                if (minimized) studio.WindowState = WindowState.Minimized;
                // Real input must belong to another process before it starts the secondary.
                // Do not grant foreground permission or force the target's Z order in this test.
                try
                {
                    LifecycleInput.MoveCursor(point);
                    if (!LifecycleInput.IsMouseTarget(launcherHwnd, point))
                    {
                        Console.WriteLine("SKIP studio cross-process foreground: launcher is not a real desktop mouse target (not validated)");
                        return false;
                    }
                    LifecycleInput.LeftClick();
                }
                catch (InvalidOperationException ex)
                {
                    Console.WriteLine("SKIP studio cross-process foreground: native input unavailable (not validated): " + ex.Message);
                    return false;
                }
                if (!await WaitForForeground(() => WindowNative.ForegroundWindow == launcherHwnd))
                {
                    Console.WriteLine($"SKIP studio cross-process foreground: launcher never acquired native foreground " +
                        $"(actual=0x{WindowNative.ForegroundWindow:X}, launcher=0x{launcherHwnd:X}; not validated)");
                    return false;
                }
                var expected = received + 1;
                LifecycleInput.KeyChord(0x77); // F8; the foreground process starts the secondary in its native key handler.
                var launched = await launcher.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
                Check(launched == "LAUNCH_FOREGROUND", "Launcher lost foreground before starting the secondary: " + launched);
                var delivered = await launcher.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
                Console.WriteLine("FOREGROUND " + delivered);
                Check(delivered?.EndsWith(" exit=0", StringComparison.Ordinal) == true, "Secondary did not deliver the command");
                Check(await WaitForForeground(() => received == expected), "The primary did not execute the forwarded command");
                var activated = await WaitForForeground(() => WindowNative.ForegroundWindow == studioHwnd);
                Console.WriteLine($"FOREGROUND result minimized={minimized} target=0x{studioHwnd:X} " +
                    $"actual=0x{WindowNative.ForegroundWindow:X} state={studio.WindowState} received={received}");
                Check(activated && studio.WindowState != WindowState.Minimized &&
                      Application.Current.Windows.OfType<ExpandedEditorWindow>().Count() == 1,
                    "Forwarded --studio did not foreground the existing window" + (minimized ? " after minimization" : ""));
            }
            Console.WriteLine("PASS studio real cross-process foreground: existing and minimized window");
            return true;
        }
        finally
        {
            if (!launcher.HasExited)
            {
                await launcher.StandardInput.WriteLineAsync("exit");
                try { await launcher.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)); }
                catch (TimeoutException) { launcher.Kill(entireProcessTree: true); await launcher.WaitForExitAsync(); }
            }
            Console.Error.Write(await errors);
            if (cursorSaved)
                try { LifecycleInput.MoveCursor(new Point(cursor.X, cursor.Y)); } catch (InvalidOperationException) { }
        }
    }

    internal static int RunForegroundLauncher(string mutex, string pipe)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var area = SystemParameters.WorkArea;
        var window = new Window { Title = "PaperTodo foreground launcher", Left = area.Left + 8, Top = area.Top + 8,
            Width = 240, Height = 150, Content = new Border { Background = Brushes.DimGray,
                Child = new TextBlock { Text = "F8: launch --studio", Margin = new Thickness(12) } } };
        var busy = false;
        window.PreviewKeyDown += async (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.F8 || busy) return;
            e.Handled = true; busy = true;
            try
            {
                if (WindowNative.ForegroundWindow != new WindowInteropHelper(window).Handle)
                { Console.WriteLine("LAUNCH_NOT_FOREGROUND"); return; }
                Console.WriteLine("LAUNCH_FOREGROUND"); Console.Out.Flush();
                var start = Program.ChildStart(AppContext.BaseDirectory);
                start.ArgumentList.Add("--studio-foreground-signal");
                start.ArgumentList.Add(mutex); start.ArgumentList.Add(pipe);
                using var secondary = Process.Start(start) ?? throw new InvalidOperationException("No secondary process");
                var errors = secondary.StandardError.ReadToEndAsync();
                await secondary.WaitForExitAsync();
                Console.Error.Write(await errors);
                Console.WriteLine($"SIGNAL pid={secondary.Id} exit={secondary.ExitCode}"); Console.Out.Flush();
            }
            catch (Exception ex) { Console.WriteLine("LAUNCH_FAILED " + ex.Message); Console.Out.Flush(); }
            finally { busy = false; }
        };
        window.Show();
        app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            var point = window.PointToScreen(new Point(20, 20));
            Console.WriteLine(FormattableString.Invariant($"READY {new WindowInteropHelper(window).Handle.ToInt64()} {point.X} {point.Y}"));
            Console.Out.Flush();
        }));
        _ = Task.Run(async () => { await Console.In.ReadLineAsync(); await app.Dispatcher.InvokeAsync(app.Shutdown); });
        app.Run();
        return 0;
    }

    private static async Task<bool> WaitForForeground(Func<bool> condition)
    {
        var until = Stopwatch.StartNew();
        while (!condition() && until.Elapsed < TimeSpan.FromSeconds(3)) await Task.Delay(20);
        return condition();
    }

    [DllImport("user32.dll")]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out uint value, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowDisplayAffinity(IntPtr hwnd, out uint affinity);

    internal static void CheckCaptureExclusion(Window window, bool excluded)
    {
        // Compare against the native result on this same HWND. A session without
        // display affinity support cannot verify capture exclusion.
        var hwnd = new WindowInteropHelper(window).Handle;
        var readable = GetWindowDisplayAffinity(hwnd, out var actual);
        WindowCaptureExclusion.Apply(window, excluded);
        if (GetWindowDisplayAffinity(hwnd, out var expected) && (!excluded || expected != 0))
            Check(readable && actual == expected, "Studio window missed the paper capture preference");
    }

    internal static async Task Run()
    {
        var state = new AppState
        {
            TelemetryEnabled = false,
            EnableAnimations = false,
            UseCapsuleMode = true,
            UseDeepCapsuleMode = false,
            McpEnabled = false,
            UsePersistentPowerShellProcess = false,
            Papers =
            [
                new() { Id = "editor-a", Type = PaperTypes.Note, Title = "First",
                    Content = "# First\nOriginal editor content", IsVisible = true,
                    X = 120, Y = 90, Width = 330, Height = 280 },
                new() { Id = "editor-b", Type = PaperTypes.Note, Title = "Second",
                    Content = "# Second\nDifferent editor", IsVisible = true,
                    IsCollapsed = true, X = 470, Y = 95, Width = 370, Height = 310 },
                new() { Id = "editor-todo", Type = PaperTypes.Todo, Title = "Tasks",
                    IsVisible = false, X = 250, Y = 460, Width = 320, Height = 290,
                    Items = [new() { Id = "task-a", Text = "Keep the same HWND" },
                        new() { Id = "task-b", Text = "Delete the selected rows", Order = 1 },
                        new() { Id = "task-c", Text = "Keep the unselected row", Order = 2 }] }
            ]
        };
        var store = new StateStore();
        store.SaveJsonSync(store.SerializeState(state), 1);
        using var controller = new AppController();
        await controller.StartAsync(createDefaultPaper: false);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        var windows = (Dictionary<string, PaperWindow>)Member(controller, "_windows");
        var a = windows["editor-a"];
        var b = windows["editor-b"];
        var bottomBar = (FrameworkElement)Member(a, "_bottomBar");
        var desktopBarMargin = bottomBar.Margin;
        var before = controller.State.Papers.ToDictionary(
            paper => paper.Id, paper => (paper.X, paper.Y, paper.Width, paper.Height));

        var toolbar = typeof(PaperWindow).GetField("_editorMarkdownToolbar", Private)!;
        var timer = typeof(PaperWindow).GetField("_editorStatisticsTimer", Private)!;
        Check(toolbar.GetValue(a) == null && timer.GetValue(a) == null &&
              typeof(PaperWindow).GetField("_editorSidebarButton", Private)!.GetValue(a) == null,
            "Desktop paper allocated Studio controls before the first visit");
        var initialVisibility = controller.State.Papers.ToDictionary(p => p.Id, p => p.IsVisible);
        controller.State.HidePapersInCapture = true;
        controller.OpenStudio();
        var empty = Application.Current.Windows.OfType<ExpandedEditorWindow>().Single();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(empty.CurrentPaperId == null && empty.IsSidebarOpen && controller.State.Papers.Count == 3,
            "Opening Studio created a placeholder or did not offer its paper list");
        Check(controller.State.Papers.All(p => p.IsVisible == initialVisibility[p.Id]) && !empty.Topmost,
            "Opening empty Studio changed desktop paper visibility or pinned the window");
        CheckCaptureExclusion(empty, true);
        empty.WindowState = WindowState.Minimized;
        controller.OpenStudio();
        Check(Application.Current.Windows.OfType<ExpandedEditorWindow>().Count() == 1 &&
              empty.WindowState != WindowState.Minimized,
            "Repeated Studio command created another window or failed to restore it");
        empty.UpdateLayout();
        var initialList = (ListBox)Member(empty, "_editorPaperList");
        var firstItem = Descendants<Button>(initialList).First(item =>
            Descendants<TextBlock>(item).Any(label => label.Text == "First"));
        firstItem.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        controller.OpenExpandedEditorFor(a);
        var host = a.ExpandedEditorHostWindow
            ?? throw new InvalidOperationException("Editor host did not open");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        var hwnd = new WindowInteropHelper(host).Handle;
        Check(hwnd != IntPtr.Zero && host.IsVisible, "No visible taskbar editor window");
        Check(a.IsExpandedEditorHosted && !a.IsVisible, "The original paper remained visible alongside the editor");
        controller.State.HidePapersInCapture = false;
        typeof(AppController).GetMethod("RefreshCaptureExclusion", Private)!.Invoke(controller, null);
        CheckCaptureExclusion(host, false);
        a.SetExpandedEditorSidebarOpen(true);
        host.UpdateLayout();
        Check(bottomBar.Margin.Left > desktopBarMargin.Left && bottomBar.Margin.Bottom > desktopBarMargin.Bottom,
            "The shared bottom bar overlaps the Studio sidebar or word-count footer");
        var firstToolbar = (Border)Member(a, "_editorMarkdownToolbar");
        Check(firstToolbar.IsVisible && timer.GetValue(a) != null, "First visit did not initialize Markdown tools");
        var livePaperList = (ListBox)Member(host, "_editorPaperList");
        var paperB = controller.State.Papers.Single(p => p.Id == "editor-b");
        controller.State.Papers.Single(p => p.Id == "editor-a").AlwaysOnTop = true;
        a.RefreshEffectiveTopmost();
        Check(host.Topmost, "Pin button only modified the hidden PaperWindow");
        controller.State.Papers.Single(p => p.Id == "editor-a").AlwaysOnTop = false;
        a.RefreshEffectiveTopmost();
        Check(!host.Topmost, "Unpin did not update the visible editor host");
        controller.State.Papers.Single(p => p.Id == "editor-a").AlwaysOnTop = true;
        a.RefreshEffectiveTopmost();

        // Route the same sidebar button click a user makes, starting with keyboard
        // focus on that button; activation alone is not proof of text input ownership.
        var secondItem = Descendants<Button>(livePaperList).First(item =>
            Descendants<TextBlock>(item).Any(label => label.Text == "Second"));
        secondItem.Focus();
        secondItem.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var secondEditor = (MarkdownTextBox)Member(b, "_noteBox");
        Check(secondEditor.IsKeyboardFocusWithin,
            "Sidebar switch did not transfer keyboard focus to the new document");
        var focused = System.Windows.Input.Keyboard.FocusedElement as UIElement
            ?? throw new InvalidOperationException("Sidebar switch left no keyboard target");
        var beforeInput = secondEditor.Text;
        var input = new System.Windows.Input.TextCompositionEventArgs(
            System.Windows.Input.Keyboard.PrimaryDevice,
            new System.Windows.Input.TextComposition(System.Windows.Input.InputManager.Current, focused, "A中文"))
        { RoutedEvent = System.Windows.Input.TextCompositionManager.TextInputEvent };
        focused.RaiseEvent(input);
        Check(secondEditor.Text.Contains("A中文") &&
              ((MarkdownTextBox)Member(a, "_noteBox")).Text == "# First\nOriginal editor content",
            "Text input after sidebar switch did not reach only the new document");
        secondEditor.Undo();
        Check(secondEditor.Text == beforeInput, "Undo after switching targeted the wrong document");
        Check(ReferenceEquals(host, b.ExpandedEditorHostWindow), "Sidebar replaced the editor host");
        Check(new WindowInteropHelper(host).Handle == hwnd, "Switching papers changed the editor HWND");
        Check(host.CurrentPaperId == "editor-b", "Sidebar did not select the second paper");
        Check(a.Topmost, "Collapsing the prior paper lost its pin state");
        Check(bottomBar.Margin == desktopBarMargin,
            "The old paper retained Studio insets after its shell returned to the desktop");
        Check(controller.State.Papers.Single(p => p.Id == "editor-a").IsCollapsed && a.IsVisible,
            "Switching away from an expanded paper did not collapse its desktop surface");
        Check(secondEditor.ShowLineNumbers && !((MarkdownTextBox)Member(a, "_noteBox")).ShowLineNumbers,
            "Line numbers did not follow the active editor presentation");
        controller.State.Papers.Single(p => p.Id == "editor-a").AlwaysOnTop = false;
        a.RefreshEffectiveTopmost();
        host.WindowState = WindowState.Minimized;
        Check(controller.ApplyPaperPresentation(paperB, PaperPresentationAction.Activate, true) &&
              host.WindowState != WindowState.Minimized &&
              ReferenceEquals(b.ExpandedEditorHostWindow, host),
            "Plugin Activate did not restore and focus the editor's real window");
        Check(host.IsActive && !a.IsActive,
            "Sidebar switch incorrectly activated the previous desktop paper");

        controller.HideAllPapers();
        Check(host.IsVisible && b.IsExpandedEditorHosted && paperB.IsVisible && !a.IsVisible,
            "Hide All hid the editor or its authoritative paper");
        controller.ExecuteStartupCommand(new StartupCommand(StartupCommandKind.Toggle));
        Check(host.IsVisible && b.IsExpandedEditorHosted && a.IsVisible,
            "Global toggle failed to restore desktop papers independently of the editor");
        controller.ExecuteStartupCommand(new StartupCommand(StartupCommandKind.Toggle));
        Check(host.IsVisible && b.IsExpandedEditorHosted && !a.IsVisible,
            "Global toggle incorrectly included the editor in desktop visibility");
        controller.ShowAllPapers();

        host.WindowState = WindowState.Minimized;
        controller.OpenLinkedPaper("editor-b");
        Check(host.WindowState != WindowState.Minimized && b.IsExpandedEditorHosted,
            "Linked paper navigation targeted the hidden desktop window");
        host.WindowState = WindowState.Minimized;
        Check(ReferenceEquals(controller.OpenBuiltInFindTarget("editor-b"), b) &&
              host.WindowState != WindowState.Minimized,
            "Global find target navigation failed to restore the editor host");

        // Global interaction lock protects desktop papers, never the currently borrowed editor.
        SetGlobalPaperLock(controller, locked: true);
        var desktopShield = (Border)Member(a, "_advancedLockShield");
        var hostedShield = (Border)Member(b, "_advancedLockShield");
        Check(desktopShield.Visibility == Visibility.Visible &&
              hostedShield.Visibility == Visibility.Collapsed,
            "Desktop lock hid editor controls or failed to protect a desktop paper");
        var editorKey = new System.Windows.Input.KeyEventArgs(
            System.Windows.Input.Keyboard.PrimaryDevice,
            PresentationSource.FromVisual(host),
            Environment.TickCount,
            System.Windows.Input.Key.G)
        {
            RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent
        };
        ((UIElement)Member(b, "_shell")).RaiseEvent(editorKey);
        Check(!editorKey.Handled, "Desktop lock intercepted a normal key in the editor");

        Check(b.IsExpandedEditorSidebarOpen && !controller.State.Papers.Single(p => p.Id == "editor-b").IsCollapsed,
            "Switch did not preserve sidebar presentation or expand the borrowed capsule");
        // A normal Ctrl+F, context-menu command, or keyboard input must still be owned
        // by B's original PaperWindow even though its visual now lives in the editor host.
        secondEditor.Text = "# Changed from the shared editor";
        controller.CommitPendingMarkdownContentsForSave();
        Check(controller.State.Papers.Single(p => p.Id == "editor-b").Content ==
              "# Changed from the shared editor", "Editor changes did not reach the authoritative paper");

        controller.SwitchExpandedEditorPaper(b, "editor-todo");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var todo = windows["editor-todo"];
        Check(host.CurrentPaperId == "editor-todo" && todo.IsExpandedEditorHosted,
            "Todo visual did not replace the Markdown visual");
        Check(new WindowInteropHelper(host).Handle == hwnd, "Todo switch changed the WPF HWND");
        var todoShield = (Border)Member(todo, "_advancedLockShield");
        Check(hostedShield.Visibility == Visibility.Visible &&
              desktopShield.Visibility == Visibility.Visible &&
              todoShield.Visibility == Visibility.Collapsed,
            "Switching papers under global lock did not restore desktop protection and free the editor");
        Check(!b.IsExpandedEditorHosted && controller.State.Papers.Single(p => p.Id == "editor-b").IsCollapsed,
            "Leaving B did not restore its desktop capsule state");

        // Sweep selection focuses the borrowed shell. Backspace must delete rows
        // through that input route and still form one undoable list edit.
        Check(toolbar.GetValue(todo) == null && timer.GetValue(todo) == null,
            "Todo Studio allocated Markdown-only tools");
        var todoData = controller.State.Papers.Single(p => p.Id == "editor-todo");
        var todoShell = (Grid)Member(todo, "_shell");
        typeof(PaperWindow).GetMethod("SelectTodoRange", Private)!.Invoke(todo, ["task-a", "task-b"]);
        typeof(PaperWindow).GetMethod("FocusTodoSweepSelectionHost", Private)!.Invoke(todo, null);
        Check(ReferenceEquals(Keyboard.FocusedElement, todoShell),
            "Studio row selection did not focus its visible shell");
        var undo = (List<List<PaperItem>>)Member(todo, "_undoStack");
        var historyBefore = undo.Count;
        var backspace = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(host),
            Environment.TickCount, Key.Back) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        todoShell.RaiseEvent(backspace);
        todoShell.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(host),
            Environment.TickCount, Key.Back) { RoutedEvent = Keyboard.PreviewKeyUpEvent });
        Check(backspace.Handled && todoData.Items.Select(item => item.Id).SequenceEqual(["task-c"]) &&
              undo.Count == historyBefore + 1,
            "Studio Backspace did not delete the selected rows as one history step");
        typeof(PaperWindow).GetMethod("Undo", Private)!.Invoke(todo, null);
        Check(todoData.Items.Select(item => item.Id).SequenceEqual(["task-a", "task-b", "task-c"]),
            "One undo did not restore the Studio row selection deletion");

        // The editor's ordered shortcut itself performs return, independently of ×.
        var todoModeButton = (Button)Member(todo, "_editorModeButton");
        todoModeButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(!todo.IsExpandedEditorHosted && controller.State.Papers.Single(p => p.Id == "editor-todo").IsVisible,
            "Return did not restore the selected paper as an ordinary paper");
        Check(todoShield.Visibility == Visibility.Visible && desktopShield.Visibility == Visibility.Visible,
            "Returning from editor did not reapply global desktop lock");
        SetGlobalPaperLock(controller, locked: false);
        Check(todoShield.Visibility == Visibility.Collapsed &&
              hostedShield.Visibility == Visibility.Collapsed &&
              desktopShield.Visibility == Visibility.Collapsed,
            "Unlocking desktop papers failed after an editor handoff");

        controller.OpenExpandedEditorFor(b);
        var pluginHost = b.ExpandedEditorHostWindow!;
        Check(controller.ApplyPaperPresentation(paperB, PaperPresentationAction.Collapse, true) &&
              !b.IsExpandedEditorHosted && !pluginHost.IsVisible && paperB.IsCollapsed,
            "Plugin Collapse left a borrowed body inside the editor HWND");

        controller.OpenExpandedEditorFor(a);
        Check(ReferenceEquals(firstToolbar, toolbar.GetValue(a)), "Reopening Studio rebuilt the Markdown toolbar");
        var close = (Button)Member(a, "_closeButton");
        close.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var collapsedPaper = controller.State.Papers.Single(p => p.Id == "editor-a");
        Check(collapsedPaper.IsVisible && collapsedPaper.IsCollapsed &&
              !a.IsExpandedEditorHosted, "Far-right editor × did not collapse the paper to a capsule");

        controller.OpenExpandedEditorFor(todo);
        var systemCloseHost = todo.ExpandedEditorHostWindow!;
        systemCloseHost.Close(); // WPF OnClosing: Alt+F4 / taskbar close
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(!todo.IsExpandedEditorHosted && !systemCloseHost.IsVisible &&
              controller.State.Papers.Single(p => p.Id == "editor-todo").IsCollapsed,
            "System Close must complete once and collapse the selected paper");

        foreach (var p in controller.State.Papers)
            Check(before[p.Id] == (p.X, p.Y, p.Width, p.Height),
                "Editor switch wrote temporary dimensions into the desktop paper: " + p.Id);

        // The editor keeps edge access even when ordinary expanded desktop papers hide it.
        controller.State.UseDeepCapsuleMode = true;
        controller.State.ShowDeepCapsuleWhileExpanded = false;
        controller.ArrangeDeepCapsules(animate: false);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(a.IsDeepCapsuleSlotVisible, "Edge capsule scenario did not start with a visible capsule");
        controller.OpenExpandedEditorFor(a);
        var edgeHost = a.ExpandedEditorHostWindow!;
        controller.ArrangeDeepCapsules(animate: false);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(a.IsDeepCapsuleSlotVisible && !a.IsVisible,
            "Opening or rearranging the editor removed its edge capsule");
        edgeHost.WindowState = WindowState.Minimized;
        var capsulePoint = new DeviceScreenPoint(1, 100);
        typeof(PaperWindow).GetMethod("OnEdgeCapsulePointerPressed", Private)!.Invoke(a, [capsulePoint]);
        typeof(PaperWindow).GetMethod("OnEdgeCapsulePointerReleased", Private)!.Invoke(a, [capsulePoint]);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(edgeHost.WindowState != WindowState.Minimized && edgeHost.IsActive && !a.IsVisible &&
              ((MarkdownTextBox)Member(a, "_noteBox")).IsKeyboardFocusWithin &&
              WindowNative.KeyboardFocusWindow == new WindowInteropHelper(edgeHost).Handle,
            "Clicking the retained capsule did not restore editor input focus");
        edgeHost.WindowState = WindowState.Minimized;
        a.ActivateFromEdgeShortcut();
        Check(edgeHost.WindowState != WindowState.Minimized && !a.IsVisible,
            "Edge shortcut exposed the hidden desktop owner");
        controller.SwitchExpandedEditorPaper(a, "editor-b");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(collapsedPaper.IsCollapsed && a.IsDeepCapsuleSlotVisible && b.IsDeepCapsuleSlotVisible,
            "Switching the editor lost the previous or current edge capsule");
        edgeHost.Close();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

        for (var i = 0; i < 200; i++)
            controller.State.Papers.Add(new PaperData
            {
                Id = "list-" + i, Type = PaperTypes.Note, Title = "List note " + i, IsVisible = false
            });
        controller.OpenExpandedEditorFor(a);
        controller.OpenExpandedEditorFor(b);
        var listHost = a.ExpandedEditorHostWindow!;
        var otherHost = b.ExpandedEditorHostWindow!;
        a.SetExpandedEditorSidebarOpen(true);
        b.SetExpandedEditorSidebarOpen(true);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var list = (ListBox)Member(listHost, "_editorPaperList");
        Check(!ReferenceEquals(list, Member(otherHost, "_editorPaperList")),
            "Independent editor windows shared the same sidebar");
        list.ScrollIntoView(list.Items[150]);
        listHost.UpdateLayout();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var scroll = Descendants<ScrollViewer>(list).First();
        var offset = scroll.VerticalOffset;
        Check(offset > 0 && Descendants<Button>(list).Count() < 100,
            "Long paper list created every row instead of virtualizing the viewport");
        var visibleRow = Descendants<Button>(list).First(item => item.IsVisible);
        visibleRow.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        list = (ListBox)Member(listHost, "_editorPaperList");
        scroll = Descendants<ScrollViewer>(list).First();
        Check(listHost.CurrentPaperId!.StartsWith("list-") && Math.Abs(scroll.VerticalOffset - offset) < 1,
            "Switching a paper reset the sidebar scroll position");
        Check(otherHost.CurrentPaperId == "editor-b", "One editor's navigation changed another editor");
        listHost.ActivateEditor();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        controller.OpenStudio();
        Check(listHost.IsActive &&
              Application.Current.Windows.OfType<ExpandedEditorWindow>().Count() == 2,
            "Studio command did not restore the most recently used window");
        var browsed = listHost.CurrentPaper!;
        var nextHidden = listHost.CurrentPaperId == "list-0" ? "list-1" : "list-0";
        controller.SwitchStudioPaper(listHost, nextHidden);
        var last = listHost.CurrentPaper!;
        Check(last.PaperId == nextHidden && !browsed.IsExpandedEditorHosted,
            "Switching hidden papers did not return the previous editor");
        listHost.Close();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        foreach (var hidden in new[] { browsed, last })
        {
            var data = controller.State.Papers.Single(p => p.Id == hidden.PaperId);
            Check(!data.IsVisible && !data.IsCollapsed && !hidden.IsVisible && !hidden.IsDeepCapsuleSlotVisible,
                "Browsing or closing a hidden paper created a desktop capsule");
        }
        otherHost.CloseWithoutPaperAction();
        controller.State.Papers.RemoveAll(p => p.Id.StartsWith("list-"));
        controller.State.UseCapsuleMode = false;
        controller.State.EnableTodoPaperLinks = true;
        controller.OpenStudio();
        var newDocumentHost = Application.Current.Windows.OfType<ExpandedEditorWindow>().Single();
        newDocumentHost.UpdateLayout();
        var newNote = Descendants<Button>(newDocumentHost).First(button =>
            Descendants<TextBlock>(button).Any(label => label.Text == Strings.Get("TrayNewNote")));
        newNote.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(controller.State.Papers.Count == 4 && newDocumentHost.CurrentPaper is { IsExpandedEditorHosted: true } &&
              controller.State.Papers.Last().Type == PaperTypes.Note,
            "New Note in empty Studio did not create and select exactly one real paper");
        await CheckBorrowedInputCoordinates(controller, newDocumentHost);
    }

    private static async Task CheckBorrowedInputCoordinates(AppController controller, ExpandedEditorWindow host)
    {
        var paper = host.CurrentPaper!;
        var shell = (Grid)Member(paper, "_shell");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Check(new WindowInteropHelper(paper).Handle == IntPtr.Zero,
            "New Studio note unexpectedly created the hidden desktop HWND");

        typeof(PaperWindow).GetMethod("ShowBuiltInFind", Private)!.Invoke(paper, null);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var popup = (Popup)Member(paper, "_findPopup");
        var find = (Border)Member(paper, "_findHost");
        var screenOrigin = find.PointToScreen(new Point());
        var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent };
        find.RaiseEvent(down);
        var anchor = (Point)Member(paper, "_findDragPopupStart");
        Check(down.Handled && (shell.PointToScreen(anchor) - screenOrigin).Length < 1,
            "Find drag did not anchor the popup in its visible Studio surface");
        find.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent });
        typeof(PaperWindow).GetMethod("HideBuiltInFind", Private)!.Invoke(paper, [false]);

        var association = (Button)Member(paper, "_windowBindingButton");
        down = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent };
        association.RaiseEvent(down);
        Check(down.Handled && new WindowInteropHelper(paper).Handle == IntPtr.Zero,
            "Association drag required the hidden desktop window instead of its visible handle");
        typeof(PaperWindow).GetMethod("EndTopBarDragGesture", Private)!.Invoke(paper, [false]);

        // A user-dragged rectangle is relative to its old target. Reopening in
        // either presentation must start from that presentation's default position.
        popup.PlacementRectangle = new Rect(80, 60, 0, 0);
        host.ReturnToPaper();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        typeof(PaperWindow).GetMethod("ShowBuiltInFind", Private)!.Invoke(paper, null);
        Check(popup.PlacementRectangle.IsEmpty && ReferenceEquals(popup.PlacementTarget, Member(paper, "_paperChrome")),
            "Find retained a Studio drag rectangle after returning to the desktop");
        popup.PlacementRectangle = new Rect(40, 30, 0, 0);
        controller.OpenExpandedEditorFor(paper);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        typeof(PaperWindow).GetMethod("ShowBuiltInFind", Private)!.Invoke(paper, null);
        Check(popup.PlacementRectangle.IsEmpty && ReferenceEquals(popup.PlacementTarget, shell),
            "Find retained a desktop drag rectangle after opening Studio");
    }

    private static void SetGlobalPaperLock(AppController controller, bool locked)
    {
        var method = typeof(AppController).GetMethod("SetAdvancedAllPapersLocked", Private)
            ?? throw new InvalidOperationException("Global paper lock handler missing");
        method.Invoke(controller, [locked]);
    }

    private static object Member(object owner, string name) =>
        owner.GetType().GetField(name, Private)?.GetValue(owner)
        ?? owner.GetType().GetProperty(name, Private)?.GetValue(owner)
        ?? throw new InvalidOperationException("Missing field/property: " + name);

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

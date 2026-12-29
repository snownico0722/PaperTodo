using System.IO;
using System.Windows.Controls;
using PaperTodo;

internal static partial class Program
{
    private static void RunLanguageProcesses(string root)
    {
        // Carry the actual saved choice across restarts, independently of the runner's culture.
        var store = new StateStore(root, DurableAtomicFileWriter.Shared);
        store.SaveJsonSync(store.SerializeState(new AppState { UiLanguage = UiLanguages.English }), 1);
        var path = Path.Combine(root, "Strings.resx");
        File.WriteAllText(path, """
            <root>
              <data name="MenuCopyAsMarkdown"><value>Als Markdown kopieren</value><comment>reviewed=false</comment></data>
              <data name="HelpImprove"><value>Verbessern</value></data>
              <data name="NoteExportProgress"><value>{1} insgesamt, {0} fertig</value></data>
              <data name="SaveFailureMessage"><value>Bad {9}</value></data>
              <data name="CommonCancel" type="System.Resources.ResXFileRef"><value>ignore</value></data>
              <data name="ImageFileDialogFilter"><value>bad|*.png|filter</value></data>
              <data name="StudioFileFilter"><value>Dokumente|*.txt;*.md</value></data>
              <data name="StudioImageFilter"><value>Bilder|*.exe</value></data>
              <data name="EditorImageExportPng"><value>bad|*.png</value></data>
              <data name="EditorImageExportJpeg"><value>bad|*.jpg</value></data>
              <data name="EditorOpen"><value>Im Studio öffnen</value></data>
            </root>
            """);
        RunFixtureProcess(root, "language-select");
        RunFixtureProcess(root, "language-active");
        File.WriteAllText(path, "<root><data>");
        RunFixtureProcess(root, "language-broken");
        File.Delete(path);
        RunFixtureProcess(root, "language-missing");
    }

    private static void LanguageBehavior(string mode)
    {
        var store = new StateStore();
        var controller = Controller();
        controller.State.UiLanguage = store.Load().UiLanguage;
        var service = SettingsFor(controller, () =>
        {
            store.SaveJsonSync(store.SerializeState(controller.State), 1);
            return true;
        }, _ => { });
        var combo = (ComboBox)Invoke(controller, "CreateUiLanguageSelector")!;
        var custom = combo.Items.Cast<ComboBoxItem>().SingleOrDefault(x => (string)x.Tag == UiLanguages.Custom);
        var available = mode is "language-select" or "language-active";
        Check((custom != null) == available && service.Get("general.language").Options.Contains(UiLanguages.Custom) == available,
            "Language list and API must agree on whether a pack is usable.");
        var expected = mode == "language-active" ? UiLanguages.Custom : UiLanguages.English;
        Check(UiLanguages.LoadPersistedPreference() == expected && controller.State.UiLanguage == expected &&
              (string)((ComboBoxItem)combo.SelectedItem).Tag == expected, "Startup and settings must agree.");

        if (mode == "language-select")
        {
            var before = Strings.Get("MenuCopyAsMarkdown");
            combo.SelectedItem = custom;
            Check(store.Load().UiLanguage == UiLanguages.Custom && before != "Als Markdown kopieren" &&
                  Strings.Get("MenuCopyAsMarkdown") == before, "Selection saves without switching the running UI.");
        }
        else if (mode == "language-active")
        {
            Check(Strings.Get("MenuCopyAsMarkdown") == "Als Markdown kopieren" && Strings.Get("HelpImprove") == "Verbessern" &&
                  Strings.Format("NoteExportProgress", 2, 5) == "5 insgesamt, 2 fertig", "The unified pack applies after restart.");
            Check(Strings.Get("EditorOpen") == "Im Studio öffnen", "A valid editor translation uses the custom pack.");
            var fallback = new[] { "SaveFailureMessage", "CommonCancel", "ImageFileDialogFilter", "StudioFileFilter", "StudioImageFilter", "SettingsUiLanguage",
                "EditorImageExportPng", "EditorImageExportJpeg" };
            var values = fallback.Select(Strings.Get).ToArray();
            UiLanguages.ApplyWorkspacePreference(UiLanguages.English);
            Check(fallback.Select(Strings.Get).SequenceEqual(values) && Strings.Get("MenuCopyAsMarkdown") != "Als Markdown kopieren",
                "Invalid or missing entries use English. Leaving a custom workspace removes its overrides.");
            UiLanguages.ApplyWorkspacePreference(UiLanguages.Custom);
            Check(Strings.Get("HelpImprove") == "Verbessern", "A workspace can reactivate the custom file.");
        }
        else
        {
            Throws<PaperSettingsException>(() => service.Set("general.language", Json(UiLanguages.Custom)), "invalid_setting_value");
        }
    }
}

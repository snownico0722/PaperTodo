using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using PaperTodo;
using PaperTodo.Plugin;
using PaperTodo.Plugin.FocusTimer;

internal static partial class Program
{
    private sealed class TimerControls : IPaperBodyControls
    {
        public void ApplySelectStyle(ComboBox comboBox, double fontSize) =>
            PaperSelectControl.ApplyPluginTheme(comboBox, Light, fontSize);
    }

    private static void FocusTimerControls()
    {
        using var workspace = BodyApi(Controller(new AppState()), [PaperTodoPermissionNames.TodosRead]);
        var saved = "";
        using var session = new FocusTimerPlugin().Create(new PaperBodyContext
        {
            ProviderId = "sample.focus-timer.native", ApiVersion = "2.1",
            StateVersion = 3, TargetStateVersion = 3, StateJson = "{}",
            SettingsJson = """{"adjustStep":7}""",
            Paper = new()
            {
                PaperId = "note-a", SetTitle = _ => { }, SetHeaderText = _ => { },
                SetCapsulePresentation = _ => { }
            },
            Body = new()
            {
                Theme = Light, Controls = new TimerControls(), SetInputClaims = _ => { },
                MarkDirty = () => { }, OpenExternal = _ => { }, RequestReload = () => { }
            },
            Workspace = workspace, GrantedPermissions = workspace.GrantedPermissions,
            Runtime = null!, SaveStateJson = json => saved = json
        });

        static IEnumerable<FrameworkElement> Elements(DependencyObject root)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); ++i)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is FrameworkElement element) yield return element;
                foreach (var nested in Elements(child)) yield return nested;
            }
        }

        var mini = ((IPaperMiniViewProvider)session).CreateMiniView(new(300, 210, 276, 194, Light))!;
        // The host owns the slot and clears the returned element's margin.
        mini.Margin = default;
        mini.Measure(new Size(276, 194));
        mini.Arrange(new Rect(0, 0, 276, 194));
        var toggle = Elements(mini).OfType<Button>().Single();
        foreach (var item in Elements(mini).Where(e => e is Button or TextBlock && e.ActualWidth > 0))
        {
            var topLeft = item.TranslatePoint(new Point(), mini);
            Assert(topLeft.X > 0 && topLeft.Y > 0 && topLeft.X + item.ActualWidth < mini.ActualWidth &&
                topLeft.Y + item.ActualHeight < mini.ActualHeight, "Mini content touches the host frame.");
        }

        session.View.Measure(new Size(320, 320));
        session.View.Arrange(new Rect(0, 0, 320, 320));
        var plus = Elements(session.View).OfType<ButtonBase>().Single(b => Equals(b.Content, "+"));
        for (var i = 0; i < 3; i++) plus.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var state = JsonSerializer.Deserialize<JsonElement>(saved);
        Assert(state.GetProperty("remainingSeconds").GetInt32() == (25 + 3 * 7) * 60,
            "Repeated increments did not use the configured step.");
        toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(!plus.IsEnabled, "Starting from Mini left duration adjustment enabled.");
    }
}

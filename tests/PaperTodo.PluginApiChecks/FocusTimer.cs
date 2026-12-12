using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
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
            SettingsJson = """{"focusMinutes":102,"adjustStep":7}""",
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

        var window = new Window
        {
            Content = session.View, Width = 320, Height = 340,
            WindowStyle = WindowStyle.None, ShowInTaskbar = false
        };
        window.Show();
        Pump();
        var buttons = Elements(session.View).OfType<ButtonBase>().ToArray();
        var minus = buttons.Single(b => Equals(b.Content, "−"));
        var plus = buttons.Single(b => Equals(b.Content, "+"));
        int Remaining() => JsonSerializer.Deserialize<JsonElement>(saved).GetProperty("remainingSeconds").GetInt32();
        void Hold(ButtonBase button, int step)
        {
            var before = Remaining();
            var position = button.TranslatePoint(new Point(), session.View);
            Assert(button.Focus(), "Cannot focus duration control.");
            void Space(RoutedEvent route) => button.RaiseEvent(new KeyEventArgs(
                Keyboard.PrimaryDevice, PresentationSource.FromVisual(button)!, Environment.TickCount, Key.Space)
                { RoutedEvent = route });
            try
            {
                Space(Keyboard.KeyDownEvent);
                Assert(Remaining() == before + step * 60, "Press did not immediately apply one step.");
                PumpUntil(() => Remaining() != before + step * 60);
                var delta = Remaining() - before;
                Assert(delta / (step * 60) >= 2 && delta % (step * 60) == 0,
                    "Held button did not repeat by the configured step.");
                window.UpdateLayout();
                Assert(button.TranslatePoint(new Point(), session.View) == position,
                    "Changing the minute digit count moved a duration control.");
            }
            finally { Space(Keyboard.KeyUpEvent); }
            Assert(!button.IsPressed && !button.IsMouseCaptured, "Release left the duration button pressed.");
        }

        Hold(minus, -7);
        Hold(plus, 7);
        minus.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var adjusted = Remaining();
        session.OnSettingsChanged("""{"focusMinutes":102,"adjustStep":5,"showCompleted":false}""");
        session.Commit();
        Assert(Remaining() == adjusted, "Changing the step reset the manual duration.");
        plus.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(Remaining() == adjusted + 5 * 60, "The new step did not take effect.");

        toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var deadline = JsonSerializer.Deserialize<JsonElement>(saved).GetProperty("endsAtUtc").GetDateTimeOffset();
        session.OnSettingsChanged("""{"focusMinutes":102,"breakMinutes":8,"adjustStep":7}""");
        session.Commit();
        var running = JsonSerializer.Deserialize<JsonElement>(saved);
        Assert(running.GetProperty("endsAtUtc").GetDateTimeOffset() == deadline &&
            running.GetProperty("focusMinutes").GetInt32() * 60 == adjusted + 5 * 60 &&
            running.GetProperty("breakMinutes").GetInt32() == 8, "Break settings changed the active focus session.");
        Assert(!plus.IsEnabled && !minus.IsEnabled, "Starting from Mini left duration adjustment enabled.");
        toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(plus.IsEnabled && minus.IsEnabled, "Pausing did not restore duration adjustment.");

        for (var i = 0; i < 26 && minus.IsEnabled; i++)
            minus.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(Remaining() == 60 && !minus.IsEnabled && plus.IsEnabled, "Incorrect lower duration limit.");
        for (var i = 0; i < 26 && plus.IsEnabled; i++)
            plus.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert(Remaining() == 180 * 60 && !plus.IsEnabled && minus.IsEnabled, "Incorrect upper duration limit.");
        window.Close();
    }
}

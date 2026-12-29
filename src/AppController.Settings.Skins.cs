using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Application = System.Windows.Application;

namespace PaperTodo;

public sealed partial class AppController
{
    // Session policy only, not a second saved preference. AllowsTransparency cannot change
    // after HWND creation; keep live editors/undo stacks instead of rebuilding them on selection.
    internal bool UsesNativeMicaWindows { get; private set; }
    private NativeMicaBackdrop? _settingsMica;
    private bool _nativeMicaPreferenceRefreshQueued;

    private void SetPaperSkin(string id)
    {
        if (!PaperSkins.IsValid(id) || PaperSkins.Resolve(State) == id) return;
        if (!SetSettingFromUi("appearance.paper_skin", id)) return;

        var restartRequired = PaperSkins.UsesNativeBackdrop(id) &&
            NativeMicaBackdrop.IsSupported &&
            !UsesNativeMicaWindows;
        if (!restartRequired || _settingsWindow == null)
        {
            return;
        }

        if (!PaperNoticeDialog.ShowChoice(
                _settingsWindow,
                Strings.Get("CommonRestartTitle"),
                Strings.Get("SkinNativeRestartMessage"),
                Strings.Get("CommonRestartLater"),
                Strings.Get("CommonRestartNow")))
        {
            return;
        }

        if (Application.Current is App app)
        {
            app.RequestRestartAfterExit();
        }
        Exit();
    }
    private UIElement CreateSkinSettings()
    {
        var panel = new StackPanel();
        var skin = PaperSkins.Resolve(State);
        panel.Children.Add(WrapWithHint(SettingsFieldLabel(Strings.Get("SettingsPaperSkin")), skin switch
        {
            PaperSkins.TracingPaper => "TipSkinTracingPaper",
            PaperSkins.Aero => "TipSkinAero", PaperSkins.Pixel => "TipSkinPixel", _ => "TipPaperSkin"
        }));
        panel.Children.Add(CreateSettingsSelect(
            PaperSkins.All.Select(id => (id, Strings.Get(PaperSkins.LabelKey(id)))).ToArray(), skin, SetPaperSkin));
        if (PaperSkins.UsesNativeBackdrop(skin))
        {
            panel.Children.Add(SettingsFieldLabel(Strings.Get("SettingsMaterialTransparency")));
            panel.Children.Add(CreateSegmentSelector(
                [
                    (MaterialTransparencyLevels.VeryLow, Strings.Get("MaterialTransparencyVeryLow")),
                    (MaterialTransparencyLevels.Low, Strings.Get("MaterialTransparencyLow")),
                    (MaterialTransparencyLevels.Medium, Strings.Get("MaterialTransparencyMedium")),
                    (MaterialTransparencyLevels.High, Strings.Get("MaterialTransparencyHigh")),
                    (MaterialTransparencyLevels.VeryHigh, Strings.Get("MaterialTransparencyVeryHigh"))
                ],
                MaterialTransparencyLevels.Normalize(State.MaterialTransparency),
                value => SetSettingFromUi("appearance.material_transparency", value)));
        }
        panel.Children.Add(WrapWithHint(SettingsToggle(
            Strings.Get("SettingsHideSurfaceOutline"),
            State.HideSurfaceOutline, () =>
            {
                SetSettingFromUi("appearance.hide_surface_outline", !State.HideSurfaceOutline);
            }), "TipHideSurfaceOutline"));
        if (PaperSkins.UsesNativeBackdrop(skin))
        {
            if (!NativeMicaBackdrop.IsSupported || !UsesNativeMicaWindows)
                panel.Children.Add(new TextBlock
                {
                    Text = Strings.Get(!NativeMicaBackdrop.IsSupported ? "SkinNativeUnsupported" : "SkinRestartRequired"),
                    TextWrapping = TextWrapping.Wrap, Foreground = TrayWeakTextBrush,
                    FontSize = AppTypography.Scale(11), Margin = new Thickness(2, 2, 2, 5)
                });
            panel.Children.Add(WrapWithHint(SettingsToggle(
                Strings.Get("SettingsMicaAlwaysActive"), State.MicaAlwaysActive, ToggleMicaAlwaysActive), "TipMicaAlwaysActive"));
        }
        return panel;
    }
    // Paint subscriptions only: do not rebuild editors when animations are toggled.
    private void RefreshSkinSurfaces() => SkinBorder.RefreshLoadedSurfaces();

    // Also refresh decorated skins in fixed light/dark mode when accessibility changes.
    private void QueueNativeMicaPreferenceRefresh()
    {
        var dispatcher = Application.Current.Dispatcher;
        if (dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(new Action(() =>
        {
            if (IsExiting || _nativeMicaPreferenceRefreshQueued) return;
            _nativeMicaPreferenceRefreshQueued = true;
            dispatcher.BeginInvoke(new Action(() =>
            {
                _nativeMicaPreferenceRefreshQueued = false;
                if (IsExiting) return;
                DwmMicaApi.Instance.InvalidateEnvironment();
                // Refresh semantic foreground colors too, including fixed light/dark in HC.
                RefreshThemeSurfaces();
            }), DispatcherPriority.Background);
        }));
    }
}

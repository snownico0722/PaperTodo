using System.Windows;
using System.Windows.Controls;

namespace PaperTodo;

public sealed partial class AppController
{
    private UIElement BuildPaperBackgroundSettingsSection()
    {
        var section = new StackPanel
        {
            Margin = new Thickness(2, 0, 4, 4)
        };
        var imageFound = PaperBackground.IsAvailable;
        var loadError = imageFound ? PaperBackground.LoadError : null;
        var imageLoaded = imageFound && string.IsNullOrWhiteSpace(loadError);

        var heading = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 2, 0, 4),
            VerticalAlignment = VerticalAlignment.Center
        };
        heading.Children.Add(new TextBlock
        {
            Text = Strings.Get("SettingsPaperBackground"),
            Foreground = TrayWeakTextBrush,
            FontSize = AppTypography.Scale(12),
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        heading.Children.Add(CreateSettingsHintGlyph(
            "TipPaperBackground",
            new Thickness(5, 0, 0, 0)));
        if (!imageFound)
        {
            heading.Children.Add(new TextBlock
            {
                Text = Strings.Get("PaperBackgroundNotEnabled"),
                Foreground = TrayWeakTextBrush,
                FontSize = AppTypography.Scale(10.5),
                Margin = new Thickness(7, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        section.Children.Add(heading);

        if (!imageFound)
            return section;

        if (!imageLoaded)
        {
            section.Children.Add(new TextBlock
            {
                Text = Strings.Get("PaperBackgroundLoadFailed"),
                Foreground = Theme.DangerBrush,
                FontSize = AppTypography.Scale(11.5),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0),
                ToolTip = BuildSettingsHintTooltip(loadError ?? string.Empty)
            });
            return section;
        }

        section.Children.Add(WrapWithHint(
            SettingsToggle(
                Strings.Get("SettingsPaperBackgroundBlend"),
                State.PaperBackgroundBlendWithTheme,
                TogglePaperBackgroundBlend),
            "TipPaperBackgroundBlend"));
        section.Children.Add(SettingsToggle(
            Strings.Get("SettingsPaperBackgroundStretch"),
            State.PaperBackgroundStretch,
            TogglePaperBackgroundStretch));
        section.Children.Add(BuildPaperBackgroundLayoutRow());
        return section;
    }

    private UIElement BuildPaperBackgroundLayoutRow()
    {
        var row = new Grid
        {
            Margin = new Thickness(0, 5, 0, 2)
        };
        row.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(1, GridUnitType.Star)
        });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new TextBlock
        {
            Text = Strings.Get("SettingsPaperBackgroundPosition"),
            Foreground = TrayWeakTextBrush,
            FontSize = AppTypography.Scale(12),
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(label, 0);
        row.Children.Add(label);

        var selector = CreateSettingsSelect(
            [
                (PaperBackgroundLayouts.Center,
                    Strings.Get("PaperBackgroundCenter")),
                (PaperBackgroundLayouts.BottomLeft,
                    Strings.Get("PaperBackgroundBottomLeft")),
                (PaperBackgroundLayouts.BottomCenter,
                    Strings.Get("PaperBackgroundBottomCenter")),
                (PaperBackgroundLayouts.BottomRight,
                    Strings.Get("PaperBackgroundBottomRight"))
            ],
            State.PaperBackgroundLayout,
            SetPaperBackgroundLayout);
        if (selector is FrameworkElement selectorElement)
        {
            selectorElement.Width = 132;
            selectorElement.Margin = new Thickness(8, 0, 0, 0);
            selectorElement.HorizontalAlignment = HorizontalAlignment.Right;
        }
        Grid.SetColumn(selector, 1);
        row.Children.Add(selector);
        return row;
    }

    private void TogglePaperBackgroundBlend() =>
        SetSettingFromUi("appearance.background_blend", !State.PaperBackgroundBlendWithTheme);

    private void TogglePaperBackgroundStretch() =>
        SetSettingFromUi("appearance.background_stretch", !State.PaperBackgroundStretch);

    private void SetPaperBackgroundLayout(string layout) =>
        SetSettingFromUi("appearance.background_layout", layout);

    private void RefreshPaperBackgroundSurfaces()
    {
        PaperBackground.InvalidateCache();
        foreach (var window in _windows.Values.ToArray())
        {
            if (!window.IsClosed) window.RefreshPaperBackground();
        }
    }
}

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace PaperTodo;

public sealed partial class AppController
{
    /// <summary>
    /// 构建视觉设置页中的「背景透明」全局配置区域。
    /// </summary>
    private UIElement BuildPaperBackgroundTransparencySettingsSection()
    {
        var section = new StackPanel
        {
            Margin = new Thickness(2, 0, 4, 4)
        };

        var heading = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 2, 0, 4),
            VerticalAlignment = VerticalAlignment.Center
        };
        heading.Children.Add(new TextBlock
        {
            Text = Strings.Get("SettingsPaperBackgroundTransparencyTitle"),
            Foreground = TrayWeakTextBrush,
            FontSize = AppTypography.Scale(12),
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        heading.Children.Add(CreateSettingsHintGlyph(
            "TipPaperBackgroundTransparent",
            new Thickness(5, 0, 0, 0)));
        section.Children.Add(heading);

        section.Children.Add(WrapWithHint(
            SettingsToggle(
                Strings.Get("SettingsPaperBackgroundTransparent"),
                State.PaperBackgroundTransparent,
                TogglePaperBackgroundTransparent),
            "TipPaperBackgroundTransparent"));

        var opacityEnabled = State.PaperBackgroundTransparent;
        var opacityLabel = new DockPanel
        {
            Margin = new Thickness(0, 6, 0, 2),
            IsEnabled = opacityEnabled,
            Opacity = opacityEnabled ? 1.0 : 0.55
        };
        var opacityValueText = new TextBlock
        {
            Text = PaperBackgroundOpacityLevels.FormatPercent(State.PaperBackgroundOpacity),
            Foreground = TrayTextBrush,
            FontSize = AppTypography.Scale(12),
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        DockPanel.SetDock(opacityValueText, Dock.Right);
        opacityLabel.Children.Add(opacityValueText);
        opacityLabel.Children.Add(new TextBlock
        {
            Text = Strings.Get("SettingsPaperBackgroundOpacity"),
            Foreground = TrayWeakTextBrush,
            FontSize = AppTypography.Scale(11.5),
            FontWeight = FontWeights.Medium,
            VerticalAlignment = VerticalAlignment.Center
        });
        section.Children.Add(opacityLabel);

        var sliderControl = CreateBackgroundOpacitySliderControl(
            PaperBackgroundOpacityLevels.Normalize(State.PaperBackgroundOpacity),
            opacityEnabled,
            previewOpacity =>
            {
                opacityValueText.Text = PaperBackgroundOpacityLevels.FormatPercent(previewOpacity);
                PreviewGlobalPaperBackgroundOpacity(previewOpacity);
            },
            commitOpacity =>
            {
                opacityValueText.Text = PaperBackgroundOpacityLevels.FormatPercent(commitOpacity);
                SetPaperBackgroundOpacity(commitOpacity);
            });
        section.Children.Add(sliderControl);
        return section;
    }

    /// <summary>
    /// 滑块拖动期间实时刷新跟随全局透明度的纸片背景预览，不触发持久化写盘。
    /// </summary>
    private void PreviewGlobalPaperBackgroundOpacity(double opacity)
    {
        var normalized = PaperBackgroundOpacityLevels.Normalize(opacity);
        var previous = State.PaperBackgroundOpacity;
        State.PaperBackgroundOpacity = normalized;
        try
        {
            foreach (var window in _windows.Values.ToArray())
            {
                if (!window.IsClosed)
                {
                    window.RefreshPaperBackgroundTransparency();
                }
            }
        }
        finally
        {
            // 恢复未提交前的 State 值，待松手后统一经由 PublicSettings 提交与持久化。
            State.PaperBackgroundOpacity = previous;
        }
    }

    /// <summary>
    /// 创建带 5% 步进与主题化轨道的背景不透明度滑动条控件（0% ~ 100%）。
    /// 使用纯 Border 轨道与鼠标捕获实现，拖拽过程实时预览、松手一次性提交保存。
    /// </summary>
    private UIElement CreateBackgroundOpacitySliderControl(
        double initialOpacity,
        bool isEnabled,
        Action<double>? onPreview,
        Action<double> onCommit,
        bool compact = false)
    {
        var currentOpacity = PaperBackgroundOpacityLevels.Normalize(initialOpacity);
        var container = new Grid
        {
            Margin = compact ? new Thickness(0) : new Thickness(0, 2, 0, 4),
            IsEnabled = isEnabled,
            Opacity = isEnabled ? 1.0 : 0.55
        };
        container.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        container.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        container.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var trackHost = BuildOpacitySliderTrack(
            () => currentOpacity,
            preview =>
            {
                currentOpacity = preview;
                onPreview?.Invoke(preview);
            },
            commit =>
            {
                currentOpacity = commit;
                onCommit(commit);
            },
            compact,
            out var syncTrackVisual);

        Border BuildStepButton(string glyph, double delta)
        {
            var button = new Border
            {
                Width = compact ? 22 : 24,
                Height = compact ? 22 : 24,
                CornerRadius = new CornerRadius(5),
                BorderBrush = TrayBorderBrush,
                BorderThickness = new Thickness(1),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = new TextBlock
                {
                    Text = glyph,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    FontFamily = AppTypography.SymbolFontFamily,
                    FontSize = AppTypography.Scale(compact ? 12 : 13),
                    Foreground = TrayTextBrush
                }
            };
            button.MouseEnter += (_, _) => button.Background = TrayHoverBrush;
            button.MouseLeave += (_, _) => button.Background = Brushes.Transparent;
            button.MouseLeftButtonDown += (_, e) =>
            {
                var nextOpacity = PaperBackgroundOpacityLevels.Normalize(currentOpacity + delta);
                currentOpacity = nextOpacity;
                syncTrackVisual();
                onCommit(nextOpacity);
                e.Handled = true;
            };
            return button;
        }

        var minusButton = BuildStepButton("−", -PaperBackgroundOpacityLevels.Step);
        var plusButton = BuildStepButton("＋", PaperBackgroundOpacityLevels.Step);
        Grid.SetColumn(minusButton, 0);
        Grid.SetColumn(trackHost, 1);
        Grid.SetColumn(plusButton, 2);
        container.Children.Add(minusButton);
        container.Children.Add(trackHost);
        container.Children.Add(plusButton);
        return container;
    }

    /// <summary>
    /// 构建可点击与拖拽的纯 WPF 水平轨道，返回同步渲染回调。
    /// </summary>
    private UIElement BuildOpacitySliderTrack(
        Func<double> getOpacity,
        Action<double> onPreview,
        Action<double> onCommit,
        bool compact,
        out Action syncVisual)
    {
        var thumbSize = compact ? 12.0 : 14.0;
        var halfThumb = thumbSize / 2.0;

        var trackHost = new Grid
        {
            Height = compact ? 22 : 24,
            Margin = new Thickness(7, 0, 7, 0),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Focusable = true,
            FocusVisualStyle = null
        };

        var trackBack = new Border
        {
            Height = 4,
            CornerRadius = new CornerRadius(2),
            Background = TrayBorderBrush,
            Opacity = 0.55,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(halfThumb, 0, halfThumb, 0),
            IsHitTestVisible = false
        };
        var trackFill = new Border
        {
            Height = 4,
            CornerRadius = new CornerRadius(2),
            Background = Theme.ActiveBrush,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(halfThumb, 0, 0, 0),
            IsHitTestVisible = false
        };
        var thumb = new Border
        {
            Width = thumbSize,
            Height = thumbSize,
            CornerRadius = new CornerRadius(halfThumb),
            Background = Theme.ActiveBrush,
            BorderBrush = TrayPaperBrush,
            BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };

        trackHost.Children.Add(trackBack);
        trackHost.Children.Add(trackFill);
        trackHost.Children.Add(thumb);

        void SyncVisual()
        {
            var ratio = Math.Clamp(getOpacity(), 0.0, 1.0);
            var usableWidth = Math.Max(0, trackHost.ActualWidth - thumbSize);
            var offset = usableWidth * ratio;
            trackFill.Width = offset;
            thumb.Margin = new Thickness(offset, 0, 0, 0);
        }

        AttachOpacitySliderTrackInput(
            trackHost, thumb, thumbSize, getOpacity, onPreview, onCommit, SyncVisual);

        syncVisual = SyncVisual;
        return trackHost;
    }

    /// <summary>
    /// 为水平不透明度轨道绑定鼠标拖拽、点击定位与键盘微调事件。
    /// </summary>
    private static void AttachOpacitySliderTrackInput(
        Grid trackHost,
        Border thumb,
        double thumbSize,
        Func<double> getOpacity,
        Action<double> onPreview,
        Action<double> onCommit,
        Action syncVisual)
    {
        var halfThumb = thumbSize / 2.0;
        var dragging = false;
        var lastPreviewed = getOpacity();

        double ComputeOpacityAt(Point point)
        {
            var usableWidth = Math.Max(1.0, trackHost.ActualWidth - thumbSize);
            var ratio = Math.Clamp((point.X - halfThumb) / usableWidth, 0.0, 1.0);
            return PaperBackgroundOpacityLevels.Normalize(ratio);
        }

        void FinishDrag(bool commit)
        {
            if (!dragging) return;
            dragging = false;
            if (trackHost.IsMouseCaptured) trackHost.ReleaseMouseCapture();
            thumb.BorderThickness = trackHost.IsMouseOver ? new Thickness(1) : new Thickness(2);
            if (commit) onCommit(lastPreviewed);
        }

        trackHost.SizeChanged += (_, _) => syncVisual();
        trackHost.Loaded += (_, _) => syncVisual();
        trackHost.MouseEnter += (_, _) => thumb.BorderThickness = new Thickness(1);
        trackHost.MouseLeave += (_, _) =>
        {
            if (!dragging) thumb.BorderThickness = new Thickness(2);
        };
        trackHost.MouseLeftButtonDown += (_, e) =>
        {
            trackHost.Focus();
            dragging = true;
            trackHost.CaptureMouse();
            lastPreviewed = ComputeOpacityAt(e.GetPosition(trackHost));
            onPreview(lastPreviewed);
            syncVisual();
            e.Handled = true;
        };
        trackHost.MouseMove += (_, e) =>
        {
            if (!dragging) return;
            var next = ComputeOpacityAt(e.GetPosition(trackHost));
            if (Math.Abs(next - lastPreviewed) >= 0.001)
            {
                lastPreviewed = next;
                onPreview(next);
                syncVisual();
            }
            e.Handled = true;
        };
        trackHost.MouseLeftButtonUp += (_, e) =>
        {
            if (!dragging) return;
            lastPreviewed = ComputeOpacityAt(e.GetPosition(trackHost));
            syncVisual();
            FinishDrag(commit: true);
            e.Handled = true;
        };
        trackHost.LostMouseCapture += (_, _) => FinishDrag(commit: true);
        trackHost.KeyDown += (_, e) =>
        {
            var delta = e.Key is Key.Left or Key.Down ? -PaperBackgroundOpacityLevels.Step
                : e.Key is Key.Right or Key.Up ? PaperBackgroundOpacityLevels.Step : 0;
            if (delta == 0) return;
            onCommit(PaperBackgroundOpacityLevels.Normalize(getOpacity() + delta));
            syncVisual();
            e.Handled = true;
        };
    }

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
            Text = SettingsSidebarLocalized("纸片背景", "Paper background", "紙面背景", "종이 배경"),
            Foreground = TrayWeakTextBrush,
            FontSize = AppTypography.Scale(12),
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        heading.Children.Add(CreateSettingsHintGlyph(
            BuildSettingsHintTooltip(SettingsSidebarLocalized(
                "将图片命名为 papertodo.png、papertodo.jpg 或 papertodo.jpeg，放到 PaperTodo.exe 所在文件夹，重启后即可作为待办纸和笔记纸的背景。",
                "Name the image papertodo.png, papertodo.jpg, or papertodo.jpeg, place it beside PaperTodo.exe, and restart PaperTodo to use it as the background for todos and notes.",
                "画像を papertodo.png、papertodo.jpg、または papertodo.jpeg という名前で PaperTodo.exe と同じフォルダーに置き、再起動すると ToDo とノートの背景として使用できます。",
                "이미지 이름을 papertodo.png, papertodo.jpg 또는 papertodo.jpeg로 지정해 PaperTodo.exe와 같은 폴더에 넣고 다시 시작하면 할 일과 노트의 배경으로 사용할 수 있습니다.")),
            new Thickness(5, 0, 0, 0)));
        if (!imageFound)
        {
            heading.Children.Add(new TextBlock
            {
                Text = SettingsSidebarLocalized("未启用", "Not enabled", "未有効", "사용 안 함"),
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
                Text = SettingsSidebarLocalized(
                    "背景图片加载失败，请检查图片文件。",
                    "The background image could not be loaded. Check the image file.",
                    "背景画像を読み込めません。画像ファイルを確認してください。",
                    "배경 이미지를 불러오지 못했습니다. 이미지 파일을 확인하세요."),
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
                SettingsSidebarLocalized(
                    "启用背景色混合",
                    "Enable background color blending",
                    "背景色のブレンドを有効化",
                    "배경색 혼합 사용"),
                State.PaperBackgroundBlendWithTheme,
                TogglePaperBackgroundBlend),
            BuildSettingsHintTooltip(SettingsSidebarLocalized(
                "开启后，背景图与当前纸片配色混合；关闭后显示原图。",
                "When enabled, the image is blended with the current paper colors; when disabled, the original image is shown.",
                "オンにすると背景画像を現在の紙面配色と混合し、オフにすると元画像を表示します。",
                "켜면 배경 이미지가 현재 종이 색상과 혼합되고, 끄면 원본 이미지가 표시됩니다."))));
        section.Children.Add(SettingsToggle(
            SettingsSidebarLocalized("拉伸", "Stretch", "ストレッチ", "늘이기"),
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
            Text = SettingsSidebarLocalized(
                "位置", "Position", "位置", "위치"),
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
                    SettingsSidebarLocalized("居中", "Center", "中央", "가운데")),
                (PaperBackgroundLayouts.BottomLeft,
                    SettingsSidebarLocalized("左下", "Bottom left", "左下", "왼쪽 아래")),
                (PaperBackgroundLayouts.BottomCenter,
                    SettingsSidebarLocalized("正下", "Bottom center", "下中央", "아래 가운데")),
                (PaperBackgroundLayouts.BottomRight,
                    SettingsSidebarLocalized("右下", "Bottom right", "右下", "오른쪽 아래"))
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

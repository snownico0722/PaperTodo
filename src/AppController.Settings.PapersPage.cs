using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace PaperTodo;

public sealed partial class AppController
{
    private const string PaperManagerDragFormat = "PaperTodo.PaperManagerItem";
    private const string TransparencyModeFollow = "follow";
    private const string TransparencyModeTransparent = "transparent";
    private const string TransparencyModeOpaque = "opaque";

    // 与工作区页面一致：同一时间仅允许一张纸片处于行内改名态，点击外部自动取消草稿。
    private Action<DependencyObject?>? _paperManagerRenameOutsideClick;

    /// <summary>
    /// 在点击编辑框外部、失焦或切换页面时取消当前纸片管理页的行内改名草稿。
    /// </summary>
    private void CancelPaperManagerRenameOnPointer(DependencyObject? hit) =>
        _paperManagerRenameOutsideClick?.Invoke(hit);

    /// <summary>
    /// 构建设置窗口左侧「纸片管理」页面。
    /// </summary>
    private UIElement BuildPaperManagementSettingsPage()
    {
        CancelPaperManagerRenameOnPointer(null);
        var root = new StackPanel
        {
            Margin = new Thickness(2, 4, 6, 8)
        };

        var header = new DockPanel
        {
            Margin = new Thickness(0, 0, 0, 6),
            LastChildFill = true
        };
        var createButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };
        var newTodoButton = SettingsTextButton(Strings.Get("TrayNewTodo"));
        newTodoButton.Padding = new Thickness(12, 0, 12, 0);
        newTodoButton.Click += (_, _) =>
        {
            CreatePaper(PaperTypes.Todo, show: true);
            RefreshPaperManagementPage();
        };
        var newNoteButton = SettingsTextButton(Strings.Get("TrayNewNote"));
        newNoteButton.Padding = new Thickness(12, 0, 12, 0);
        newNoteButton.Margin = new Thickness(6, 0, 0, 0);
        newNoteButton.Click += (_, _) =>
        {
            CreatePaper(PaperTypes.Note, show: true);
            RefreshPaperManagementPage();
        };
        createButtons.Children.Add(newTodoButton);
        createButtons.Children.Add(newNoteButton);
        DockPanel.SetDock(createButtons, Dock.Right);
        header.Children.Add(createButtons);

        header.Children.Add(new TextBlock
        {
            Text = Strings.Get("SettingsPaperManagement"),
            Foreground = TrayTextBrush,
            FontSize = AppTypography.Scale(14),
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        });
        root.Children.Add(header);

        root.Children.Add(new TextBlock
        {
            Text = Strings.Get("SettingsPaperManagementIntro"),
            Foreground = TrayWeakTextBrush,
            FontSize = AppTypography.Scale(12),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = AppTypography.Scale(18),
            Margin = new Thickness(0, 0, 0, 10)
        });

        root.Children.Add(BuildSettingsLiveRegion("papers.list", BuildPaperManagementList));
        return root;
    }

    /// <summary>
    /// 构建当前工作区的全部纸片管理卡片列表，支持空状态与拖拽落点兜底。
    /// </summary>
    private UIElement BuildPaperManagementList()
    {
        CancelPaperManagerRenameOnPointer(null);
        var panel = new StackPanel
        {
            AllowDrop = true,
            Background = Brushes.Transparent
        };
        panel.DragOver += (_, e) =>
        {
            if (GetDraggedPaperId(e) == null) return;
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        };
        panel.Drop += (_, e) =>
        {
            var draggedId = GetDraggedPaperId(e);
            if (draggedId == null || State.Papers.Count <= 1) return;
            ReorderPaper(draggedId, State.Papers.Count - 1);
            e.Handled = true;
        };

        var papers = State.Papers.ToArray();
        if (papers.Length == 0)
        {
            panel.Children.Add(new Border
            {
                BorderBrush = TrayBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 16, 14, 16),
                Background = Brushes.Transparent,
                Child = new TextBlock
                {
                    Text = Strings.Get("PaperManagementEmpty"),
                    Foreground = TrayWeakTextBrush,
                    FontSize = AppTypography.Scale(12),
                    HorizontalAlignment = HorizontalAlignment.Center
                }
            });
            return panel;
        }

        for (var index = 0; index < papers.Length; index++)
        {
            panel.Children.Add(BuildPaperManagementCard(papers[index], index, papers.Length));
        }

        return panel;
    }

    /// <summary>
    /// 构建单张纸片的管理卡片，包含排序、改名、显隐、删除与背景透明覆写。
    /// </summary>
    private UIElement BuildPaperManagementCard(PaperData paper, int index, int totalCount)
    {
        var frame = new Grid
        {
            AllowDrop = true,
            Margin = new Thickness(0, 0, 0, 7),
            Background = Brushes.Transparent
        };

        var card = new Border
        {
            BorderBrush = TrayBorderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Background = Brushes.Transparent,
            Padding = new Thickness(9, 8, 9, 8)
        };
        AutomationProperties.SetAutomationId(card, "PaperManagerCard_" + paper.Id);

        var body = new StackPanel();
        var headerRow = BuildPaperManagementHeaderRow(paper, index, totalCount, out var isEditingAccessor);
        body.Children.Add(headerRow);
        body.Children.Add(BuildPaperManagementTransparencyRow(paper));
        card.Child = body;
        frame.Children.Add(card);

        var insertionLine = new Border
        {
            Height = AppTypography.Scale(2),
            Background = Theme.ActiveBrush,
            VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        frame.Children.Add(insertionLine);

        AttachPaperCardDragDrop(frame, card, insertionLine, paper.Id, index, isEditingAccessor);
        return frame;
    }

    /// <summary>
    /// 构建纸片卡片顶行：拖拽把手、序号、类型图标、可编辑名称与快捷操作按钮。
    /// </summary>
    private UIElement BuildPaperManagementHeaderRow(
        PaperData paper,
        int index,
        int totalCount,
        out Func<bool> isEditingAccessor)
    {
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var grip = CreatePaperDragGrip();
        Grid.SetColumn(grip, 0);
        row.Children.Add(grip);

        var orderBadge = new TextBlock
        {
            Text = $"#{index + 1}",
            Foreground = TrayWeakTextBrush,
            FontSize = AppTypography.Scale(11),
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 6, 0),
            MinWidth = AppTypography.Scale(20)
        };
        Grid.SetColumn(orderBadge, 1);
        row.Children.Add(orderBadge);

        var typeIcon = CreateTrayPaperTypeVectorIcon(paper);
        typeIcon.Opacity = 0.85;
        typeIcon.Margin = new Thickness(0, 0, 6, 0);
        Grid.SetColumn(typeIcon, 2);
        row.Children.Add(typeIcon);

        var titleArea = BuildPaperInlineTitleArea(paper, out isEditingAccessor);
        Grid.SetColumn(titleArea, 3);
        row.Children.Add(titleArea);

        var actions = BuildPaperCardActionButtons(paper, index, totalCount);
        Grid.SetColumn(actions, 4);
        row.Children.Add(actions);

        return row;
    }

    /// <summary>
    /// 构建纸片标题显示与行内编辑区域（支持双击标题、点击铅笔按钮、Enter 保存、Esc/外部点击取消）。
    /// </summary>
    private UIElement BuildPaperInlineTitleArea(PaperData paper, out Func<bool> isEditingAccessor)
    {
        var panel = new Grid
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var displayTitle = PaperDisplayTitle(paper);
        var fullTitle = PaperTitleText(paper);
        var titleBlock = new TextBlock
        {
            Text = displayTitle,
            Foreground = TrayTextBrush,
            FontSize = AppTypography.Scale(12.5),
            FontWeight = FontWeights.Medium,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = Cursors.IBeam,
            ToolTip = string.Equals(displayTitle, fullTitle, StringComparison.Ordinal)
                ? Strings.Get("PaperManagementRenameTip")
                : $"{fullTitle}\n{Strings.Get("PaperManagementRenameTip")}"
        };

        var editor = new TextBox
        {
            Text = fullTitle,
            MaxLength = 4096,
            MinHeight = AppTypography.FitChrome(26),
            FontSize = AppTypography.Scale(12),
            Foreground = TrayTextBrush,
            CaretBrush = TrayTextBrush,
            Background = Brushes.Transparent,
            BorderBrush = TrayBorderBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(5, 1, 5, 1),
            VerticalContentAlignment = VerticalAlignment.Center,
            Style = BuildSettingsTextBoxStyle(),
            Visibility = Visibility.Collapsed
        };
        AutomationProperties.SetAutomationId(editor, "PaperRenameEditor_" + paper.Id);

        var pencilGeometry = Geometry.Parse(
            "M1 11 L2 7.5 L8.8 0.7 Q9.3 0.2 9.8 0.7 L11.3 2.2 Q11.8 2.7 11.3 3.2 L4.5 10 Z M7.4 2.1 L9.9 4.6");
        var checkGeometry = Geometry.Parse("M0.8 6 L4.5 9.7 L11.2 2.3");
        var renameButton = CreateCompactPaperIconButton(
            pencilGeometry,
            Strings.Get("PaperManagementEditName"),
            "PaperRenameButton_" + paper.Id,
            out var renameIcon);
        renameButton.Margin = new Thickness(4, 0, 0, 0);

        isEditingAccessor = BindPaperInlineRenameEvents(
            paper, titleBlock, editor, renameButton, renameIcon, pencilGeometry, checkGeometry);

        Grid.SetColumn(titleBlock, 0);
        Grid.SetColumn(editor, 0);
        Grid.SetColumn(renameButton, 1);
        panel.Children.Add(titleBlock);
        panel.Children.Add(editor);
        panel.Children.Add(renameButton);
        return panel;
    }

    /// <summary>
    /// 绑定纸片行内改名交互事件，返回当前是否处于编辑态的查询委托。
    /// </summary>
    private Func<bool> BindPaperInlineRenameEvents(
        PaperData paper,
        TextBlock titleBlock,
        TextBox editor,
        Button renameButton,
        System.Windows.Shapes.Path renameIcon,
        Geometry pencilGeometry,
        Geometry checkGeometry)
    {
        var editing = false;
        Action<DependencyObject?>? outsideClick = null;

        void ExitEditing()
        {
            editing = false;
            titleBlock.Visibility = Visibility.Visible;
            editor.Visibility = Visibility.Collapsed;
            renameIcon.Data = pencilGeometry;
            renameButton.ToolTip = Strings.Get("PaperManagementEditName");
            if (ReferenceEquals(_paperManagerRenameOutsideClick, outsideClick))
            {
                _paperManagerRenameOutsideClick = null;
            }
        }

        void BeginEditing()
        {
            CancelPaperManagerRenameOnPointer(null);
            editor.Text = PaperTitleText(paper);
            editing = true;
            titleBlock.Visibility = Visibility.Collapsed;
            editor.Visibility = Visibility.Visible;
            renameIcon.Data = checkGeometry;
            renameButton.ToolTip = Strings.Get("PaperManagementSaveName");
            _paperManagerRenameOutsideClick = outsideClick;
            editor.SelectAll();
            editor.Focus();
        }

        void CommitEditing()
        {
            var draft = editor.Text;
            ExitEditing();
            RenamePaperFromManagement(paper, draft);
        }

        outsideClick = hit =>
        {
            if (!IsWithinElement(hit, editor) && !IsWithinElement(hit, renameButton))
            {
                ExitEditing();
            }
        };

        titleBlock.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2)
            {
                BeginEditing();
                e.Handled = true;
            }
        };
        renameButton.Click += (_, _) =>
        {
            if (editing)
            {
                CommitEditing();
                return;
            }

            BeginEditing();
        };
        editor.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitEditing();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                ExitEditing();
                e.Handled = true;
            }
        };
        return () => editing;
    }

    /// <summary>
    /// 构建单张纸片右侧操作按钮组：上移、下移、显示/隐藏、行内确认删除。
    /// </summary>
    private UIElement BuildPaperCardActionButtons(PaperData paper, int index, int totalCount)
    {
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center
        };

        var moveUpButton = CreateCompactPaperIconButton(
            Geometry.Parse("M 2,8 L 6,3.5 L 10,8"),
            Strings.Get("PaperManagementMoveUp"),
            "PaperMoveUp_" + paper.Id,
            out _);
        moveUpButton.IsEnabled = index > 0;
        moveUpButton.Click += (_, _) => MovePaperByDelta(paper.Id, -1);

        var moveDownButton = CreateCompactPaperIconButton(
            Geometry.Parse("M 2,4 L 6,8.5 L 10,4"),
            Strings.Get("PaperManagementMoveDown"),
            "PaperMoveDown_" + paper.Id,
            out _);
        moveDownButton.IsEnabled = index < totalCount - 1;
        moveDownButton.Margin = new Thickness(2, 0, 0, 0);
        moveDownButton.Click += (_, _) => MovePaperByDelta(paper.Id, 1);

        var shown = IsPaperShown(paper);
        var visibilityButton = PluginPageButton(
            shown ? Strings.Get("PaperManagementShown") : Strings.Get("PaperManagementHidden"));
        visibilityButton.MinWidth = AppTypography.Scale(42);
        visibilityButton.Height = 24;
        visibilityButton.Padding = new Thickness(6, 0, 6, 0);
        visibilityButton.FontSize = AppTypography.Scale(11);
        visibilityButton.Margin = new Thickness(6, 0, 0, 0);
        visibilityButton.Opacity = shown ? 1.0 : 0.65;
        visibilityButton.ToolTip = Strings.Get(shown ? "MenuHide" : "TrayShowAll");
        AutomationProperties.SetAutomationId(visibilityButton, "PaperToggleVisibility_" + paper.Id);
        visibilityButton.Click += (_, _) =>
        {
            TogglePaperVisibility(paper);
            RefreshPaperManagementPage();
        };

        var deleteButton = PluginPageButton(Strings.Get("MenuDelete"));
        deleteButton.MinWidth = AppTypography.Scale(36);
        deleteButton.Height = 24;
        deleteButton.Padding = new Thickness(6, 0, 6, 0);
        deleteButton.FontSize = AppTypography.Scale(11);
        deleteButton.Margin = new Thickness(4, 0, 0, 0);
        AutomationProperties.SetAutomationId(deleteButton, "PaperDelete_" + paper.Id);

        var confirmDeleteButton = PluginPageButton(Strings.Get("TrayInlineConfirmAction"));
        confirmDeleteButton.MinWidth = AppTypography.Scale(36);
        confirmDeleteButton.Height = 24;
        confirmDeleteButton.Padding = new Thickness(6, 0, 6, 0);
        confirmDeleteButton.FontSize = AppTypography.Scale(11);
        confirmDeleteButton.Foreground = Theme.DangerBrush;
        confirmDeleteButton.Margin = new Thickness(4, 0, 0, 0);
        confirmDeleteButton.Visibility = Visibility.Collapsed;

        var confirmingDelete = false;
        deleteButton.Click += (_, _) =>
        {
            confirmingDelete = !confirmingDelete;
            confirmDeleteButton.Visibility = confirmingDelete ? Visibility.Visible : Visibility.Collapsed;
            deleteButton.Content = confirmingDelete
                ? Strings.Get("CommonCancel")
                : Strings.Get("MenuDelete");
        };
        confirmDeleteButton.Click += (_, _) =>
        {
            DeletePaper(paper);
            RefreshPaperManagementPage();
        };

        actions.Children.Add(moveUpButton);
        actions.Children.Add(moveDownButton);
        actions.Children.Add(visibilityButton);
        actions.Children.Add(confirmDeleteButton);
        actions.Children.Add(deleteButton);
        return actions;
    }

    /// <summary>
    /// 构建卡片第二行的单纸片背景透明模式与不透明度控制栏。
    /// </summary>
    private UIElement BuildPaperManagementTransparencyRow(PaperData paper)
    {
        var row = new Grid
        {
            Margin = new Thickness(24, 7, 0, 0)
        };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new TextBlock
        {
            Text = Strings.Get("PaperManagementBackgroundLabel"),
            Foreground = TrayWeakTextBrush,
            FontSize = AppTypography.Scale(11),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        Grid.SetColumn(label, 0);
        row.Children.Add(label);

        var mode = paper.BackgroundTransparentOverride switch
        {
            true => TransparencyModeTransparent,
            false => TransparencyModeOpaque,
            null => TransparencyModeFollow
        };
        var modeSelector = (Border)CreateSegmentSelector(
            [
                (TransparencyModeFollow, Strings.Get("PaperManagementTransparencyFollow")),
                (TransparencyModeTransparent, Strings.Get("PaperManagementTransparencyOn")),
                (TransparencyModeOpaque, Strings.Get("PaperManagementTransparencyOff"))
            ],
            mode,
            selected => ApplyPaperTransparencyMode(paper, selected));
        modeSelector.Width = AppTypography.Scale(164);
        modeSelector.Height = 22;
        modeSelector.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(modeSelector, 1);
        row.Children.Add(modeSelector);

        var (effectiveEnabled, effectiveOpacity) = PaperBackgroundOpacityLevels.ResolveEffective(State, paper);
        var sliderEnabled = mode == TransparencyModeTransparent ||
            (mode == TransparencyModeFollow && State.PaperBackgroundTransparent);
        var displayOpacity = paper.BackgroundOpacityOverride is double overrideOpacity
            ? PaperBackgroundOpacityLevels.Normalize(overrideOpacity)
            : PaperBackgroundOpacityLevels.Normalize(State.PaperBackgroundOpacity);
        if (effectiveEnabled)
        {
            displayOpacity = effectiveOpacity;
        }

        var percentText = new TextBlock
        {
            Text = sliderEnabled
                ? PaperBackgroundOpacityLevels.FormatPercent(displayOpacity)
                : "100%",
            Foreground = sliderEnabled ? TrayTextBrush : TrayWeakTextBrush,
            FontSize = AppTypography.Scale(11.5),
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = AppTypography.Scale(36),
            TextAlignment = TextAlignment.Right,
            Margin = new Thickness(6, 0, 0, 0)
        };

        var slider = CreateBackgroundOpacitySliderControl(
            displayOpacity,
            sliderEnabled,
            previewOpacity =>
            {
                percentText.Text = PaperBackgroundOpacityLevels.FormatPercent(previewOpacity);
                PreviewSinglePaperBackgroundOpacity(paper, previewOpacity);
            },
            commitOpacity =>
            {
                percentText.Text = PaperBackgroundOpacityLevels.FormatPercent(commitOpacity);
                SetPaperBackgroundTransparency(
                    paper,
                    transparentOverride: true,
                    opacityOverride: commitOpacity);
            },
            compact: true);
        Grid.SetColumn(slider, 2);
        Grid.SetColumn(percentText, 3);
        row.Children.Add(slider);
        row.Children.Add(percentText);
        return row;
    }

    private void ApplyPaperTransparencyMode(PaperData paper, string mode)
    {
        switch (mode)
        {
            case TransparencyModeFollow:
                ResetPaperBackgroundTransparencyToGlobal(paper);
                break;
            case TransparencyModeTransparent:
                SetPaperBackgroundTransparency(
                    paper,
                    transparentOverride: true,
                    opacityOverride: paper.BackgroundOpacityOverride);
                break;
            case TransparencyModeOpaque:
                SetPaperBackgroundTransparency(
                    paper,
                    transparentOverride: false,
                    opacityOverride: paper.BackgroundOpacityOverride);
                break;
        }
    }

    /// <summary>
    /// 在单张纸片滑动条拖动期间实时预览该纸片的背景透明效果，松手后统一保存。
    /// </summary>
    private void PreviewSinglePaperBackgroundOpacity(PaperData paper, double opacity)
    {
        if (!_windows.TryGetValue(paper.Id, out var window) || window.IsClosed)
        {
            return;
        }

        var prevTransparent = paper.BackgroundTransparentOverride;
        var prevOpacity = paper.BackgroundOpacityOverride;
        paper.BackgroundTransparentOverride = true;
        paper.BackgroundOpacityOverride = PaperBackgroundOpacityLevels.Normalize(opacity);
        try
        {
            window.RefreshPaperBackgroundTransparency();
        }
        finally
        {
            paper.BackgroundTransparentOverride = prevTransparent;
            paper.BackgroundOpacityOverride = prevOpacity;
        }
    }

    /// <summary>
    /// 为纸片管理卡片绑定拖拽排序手势与插入指示线。
    /// </summary>
    private void AttachPaperCardDragDrop(
        Grid frame,
        Border card,
        Border insertionLine,
        string paperId,
        int rowIndex,
        Func<bool> isEditingAccessor)
    {
        Point? dragStart = null;
        frame.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (isEditingAccessor() || IsInteractivePaperManagerControl(e.OriginalSource as DependencyObject))
            {
                dragStart = null;
                return;
            }

            dragStart = e.GetPosition(frame);
        };
        frame.PreviewMouseLeftButtonUp += (_, _) => dragStart = null;
        frame.PreviewMouseRightButtonDown += (_, _) => dragStart = null;
        frame.LostMouseCapture += (_, _) => dragStart = null;
        frame.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || isEditingAccessor())
            {
                dragStart = null;
                return;
            }

            if (dragStart is not { } origin) return;
            var current = e.GetPosition(frame);
            if (Math.Abs(current.X - origin.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(current.Y - origin.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            dragStart = null;
            try
            {
                card.Opacity = 0.55;
                DragDrop.DoDragDrop(
                    frame,
                    new DataObject(PaperManagerDragFormat, paperId),
                    DragDropEffects.Move);
            }
            finally
            {
                card.Opacity = 1.0;
            }
            e.Handled = true;
        };
        frame.MouseEnter += (_, _) => card.Background = Theme.Tint((byte)(Theme.IsDark ? 14 : 8));
        frame.MouseLeave += (_, _) =>
        {
            dragStart = null;
            card.Background = Brushes.Transparent;
        };

        frame.DragOver += (_, e) =>
        {
            var draggedId = GetDraggedPaperId(e);
            if (draggedId == null) return;
            e.Effects = DragDropEffects.Move;
            insertionLine.VerticalAlignment = e.GetPosition(frame).Y < frame.ActualHeight / 2
                ? VerticalAlignment.Top
                : VerticalAlignment.Bottom;
            insertionLine.Visibility = Visibility.Visible;
            e.Handled = true;
        };
        frame.DragLeave += (_, _) => insertionLine.Visibility = Visibility.Collapsed;
        frame.Drop += (_, e) =>
        {
            insertionLine.Visibility = Visibility.Collapsed;
            var draggedId = GetDraggedPaperId(e);
            if (draggedId == null || string.Equals(draggedId, paperId, StringComparison.Ordinal))
            {
                e.Handled = true;
                return;
            }

            var draggedIndex = State.Papers.FindIndex(
                p => string.Equals(p.Id, draggedId, StringComparison.Ordinal));
            if (draggedIndex < 0)
            {
                e.Handled = true;
                return;
            }

            var insertBefore = e.GetPosition(frame).Y < frame.ActualHeight / 2;
            var rawTarget = rowIndex + (insertBefore ? 0 : 1);
            var targetIndex = draggedIndex < rawTarget ? rawTarget - 1 : rawTarget;
            ReorderPaper(draggedId, targetIndex);
            e.Handled = true;
        };
    }

    private string? GetDraggedPaperId(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(PaperManagerDragFormat))
        {
            return null;
        }

        var id = e.Data.GetData(PaperManagerDragFormat) as string;
        return !string.IsNullOrWhiteSpace(id) &&
               State.Papers.Any(p => string.Equals(p.Id, id, StringComparison.Ordinal))
            ? id
            : null;
    }

    private static bool IsInteractivePaperManagerControl(DependencyObject? source)
    {
        for (var current = source; current != null; current = GetElementParent(current))
        {
            if (current is ButtonBase or TextBox)
            {
                return true;
            }

            if (current is Border border && border.Cursor == Cursors.Hand)
            {
                return true;
            }

            if (current is TextBlock text && text.Cursor == Cursors.IBeam)
            {
                return true;
            }

            if (current is Grid grid && grid.Cursor == Cursors.Hand && grid.Focusable)
            {
                return true;
            }
        }

        return false;
    }

    private FrameworkElement CreatePaperDragGrip()
    {
        var grip = new Grid
        {
            Width = AppTypography.Scale(18),
            Height = AppTypography.Scale(20),
            Cursor = Cursors.SizeAll,
            Background = Brushes.Transparent,
            ToolTip = Strings.Get("PaperManagementDragTip")
        };
        grip.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M1 1h0.1 M5 1h0.1 M1 5h0.1 M5 5h0.1 M1 9h0.1 M5 9h0.1"),
            Stroke = TrayWeakTextBrush,
            StrokeThickness = AppTypography.Scale(1.8),
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Stretch = Stretch.Uniform,
            Width = AppTypography.Scale(6),
            Height = AppTypography.Scale(10),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        });
        return grip;
    }

    private Button CreateCompactPaperIconButton(
        Geometry iconData,
        string tooltip,
        string automationId,
        out System.Windows.Shapes.Path iconPath)
    {
        var button = PluginPageButton(string.Empty);
        iconPath = new System.Windows.Shapes.Path
        {
            Width = 12,
            Height = 12,
            Data = iconData,
            Stretch = Stretch.None,
            LayoutTransform = new ScaleTransform(AppTypography.ScaleFactor, AppTypography.ScaleFactor),
            StrokeThickness = 1.4,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false
        };
        iconPath.SetBinding(
            System.Windows.Shapes.Shape.StrokeProperty,
            new System.Windows.Data.Binding(nameof(Control.Foreground)) { Source = button });
        button.Content = iconPath;
        button.MinWidth = 24;
        button.Width = 24;
        button.Height = 24;
        button.Padding = new Thickness(3, 1, 3, 1);
        button.VerticalAlignment = VerticalAlignment.Center;
        button.VerticalContentAlignment = VerticalAlignment.Center;
        button.HorizontalContentAlignment = HorizontalAlignment.Center;
        button.ToolTip = tooltip;
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, tooltip);
        return button;
    }
}

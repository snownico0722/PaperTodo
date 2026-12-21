using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace PaperTodo;

internal sealed class OrderLedgerRow : INotifyPropertyChanged
{
    public OrderFileData Model { get; }

    public OrderLedgerRow(OrderFileData model)
    {
        Model = model;
    }

    public string Title
    {
        get => Model.Title;
        set
        {
            if (Model.Title != value)
            {
                Model.Title = value?.Trim() ?? "";
                Model.GroupLocked = true;
                Notify(nameof(Title));
            }
        }
    }

    public string GroupLabel
    {
        get => OrderGroups.DisplayLabel(Model.Group);
        set
        {
            var normalized = OrderGroups.Normalize(value);
            if (Model.Group != normalized)
            {
                Model.Group = normalized;
                Model.GroupLocked = true;
                Model.RecalculatePaymentStatus();
                Notify(nameof(GroupLabel));
                Notify(nameof(OutstandingText));
                Notify(nameof(OutstandingBrush));
            }
        }
    }

    public string Month
    {
        get => string.IsNullOrWhiteSpace(Model.Month) ? DateTime.Now.ToString("yyyy-MM") : Model.Month;
        set
        {
            var v = value?.Trim() ?? "";
            if (Model.Month != v)
            {
                Model.Month = v;
                Notify(nameof(Month));
            }
        }
    }

    public string QuoteText
    {
        get => Model.Quote?.ToString("0.##") ?? "";
        set
        {
            var s = value?.Trim() ?? "";
            if (string.IsNullOrEmpty(s))
                Model.Quote = null;
            else if (decimal.TryParse(s, out var parsed) && parsed >= 0m)
                Model.Quote = parsed;
            Model.RecalculatePaymentStatus();
            Notify(nameof(QuoteText));
            Notify(nameof(OutstandingText));
            Notify(nameof(OutstandingBrush));
        }
    }

    public string ReceivedText
    {
        get => Model.Received?.ToString("0.##") ?? "0";
        set
        {
            var s = value?.Trim() ?? "";
            if (string.IsNullOrEmpty(s))
                Model.Received = 0m;
            else if (decimal.TryParse(s, out var parsed) && parsed >= 0m)
                Model.Received = parsed;
            Model.RecalculatePaymentStatus();
            Notify(nameof(ReceivedText));
            Notify(nameof(OutstandingText));
            Notify(nameof(OutstandingBrush));
        }
    }

    public string OutstandingText => Model.Group == OrderGroups.Free
        ? "free"
        : Model.Outstanding > 0m ? $"¥{Model.Outstanding:0.##}" : "已结清";

    public Brush OutstandingBrush => Model.Group == OrderGroups.Free
        ? Brushes.Gray
        : Model.Outstanding > 0m
            ? new SolidColorBrush(Color.FromRgb(217, 72, 15))
            : new SolidColorBrush(Color.FromRgb(21, 128, 61));

    public string ChatAndNote
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Model.Note)) return Model.Note;
            if (!string.IsNullOrWhiteSpace(Model.AiSummary)) return Model.AiSummary;
            return string.IsNullOrWhiteSpace(Model.ChatName) ? "" : $"{Model.ChatName} · {Model.LastChatPreview}";
        }
        set
        {
            Model.Note = value?.Trim() ?? "";
            Notify(nameof(ChatAndNote));
        }
    }

    public bool HasFolder => !string.IsNullOrWhiteSpace(Model.FolderPath) && Directory.Exists(Model.FolderPath);

    public void AdjustReceived(decimal delta)
    {
        var current = Model.Received ?? 0m;
        Model.Received = Math.Max(0m, current + delta);
        Model.RecalculatePaymentStatus();
        Notify(nameof(ReceivedText));
        Notify(nameof(OutstandingText));
        Notify(nameof(OutstandingBrush));
    }

    public void SettleFull()
    {
        if (Model.Quote is > 0m)
        {
            Model.Received = Model.Quote.Value;
        }
        Model.RecalculatePaymentStatus();
        Notify(nameof(ReceivedText));
        Notify(nameof(OutstandingText));
        Notify(nameof(OutstandingBrush));
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

internal sealed class OrderLedgerWindow : Window
{
    private readonly OrderSyncService _syncService;
    private readonly ObservableCollection<OrderLedgerRow> _rows = new();
    private readonly ComboBox _monthFilter;
    private readonly CheckBox _showFreeCheck;
    private readonly TextBlock _kpiDoneUnpaid;
    private readonly TextBlock _kpiTotalReceived;
    private readonly TextBlock _kpiActiveCount;
    private readonly TextBlock _statusText;
    private readonly DataGrid _grid;
    private List<OrderFileData> _allOrders = new();

    public OrderLedgerWindow(OrderSyncService syncService)
    {
        _syncService = syncService;
        Title = "月度订单账本 · PaperOrder";
        Width = 1040;
        Height = 650;
        MinWidth = 820;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        FontFamily = AppTypography.UiFontFamily;

        var isDark = Theme.IsDark;
        var pageBg = new SolidColorBrush(isDark ? Color.FromRgb(26, 28, 32) : Color.FromRgb(246, 248, 251));
        var cardBg = new SolidColorBrush(isDark ? Color.FromRgb(34, 37, 43) : Colors.White);
        var altRowBg = new SolidColorBrush(isDark ? Color.FromRgb(39, 42, 49) : Color.FromRgb(250, 251, 253));
        var headerBg = new SolidColorBrush(isDark ? Color.FromRgb(42, 46, 54) : Color.FromRgb(241, 244, 249));
        var borderBrush = new SolidColorBrush(isDark ? Color.FromRgb(58, 62, 72) : Color.FromRgb(226, 232, 240));
        var textBrush = new SolidColorBrush(isDark ? Color.FromRgb(241, 245, 249) : Color.FromRgb(15, 23, 42));
        var mutedBrush = new SolidColorBrush(isDark ? Color.FromRgb(148, 163, 184) : Color.FromRgb(100, 116, 139));

        Background = pageBg;
        Foreground = textBrush;

        var root = new DockPanel { Margin = new Thickness(18) };

        // Top KPI + Toolbar card
        var headerCard = new Border
        {
            Background = cardBg,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 12, 14, 12),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var headerStack = new StackPanel();

        // Row 1: KPI summary pills
        var kpiRow = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 10) };
        (_kpiDoneUnpaid, var kpi1) = MakeKpiCard("已完成待收（优先跟进）", "¥0", new SolidColorBrush(Color.FromRgb(217, 72, 15)), headerBg, mutedBrush);
        (_kpiTotalReceived, var kpi2) = MakeKpiCard("本月已收 / 总报价", "¥0 / ¥0", new SolidColorBrush(Color.FromRgb(21, 128, 61)), headerBg, mutedBrush);
        (_kpiActiveCount, var kpi3) = MakeKpiCard("订单分布", "已完成 0 · 未完成 0", textBrush, headerBg, mutedBrush);
        kpiRow.Children.Add(kpi1);
        kpiRow.Children.Add(kpi2);
        kpiRow.Children.Add(kpi3);
        headerStack.Children.Add(kpiRow);

        // Row 2: Controls
        var ctrlBar = new DockPanel();
        var leftCtrl = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        leftCtrl.Children.Add(new TextBlock
        {
            Text = "结算月份",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
            Foreground = mutedBrush,
            FontSize = 12.5
        });

        _monthFilter = new ComboBox { Width = 112, Margin = new Thickness(0, 0, 14, 0) };
        _monthFilter.SelectionChanged += (_, _) => ApplyFilter();
        leftCtrl.Children.Add(_monthFilter);

        _showFreeCheck = new CheckBox
        {
            Content = "显示 free (0)",
            IsChecked = false,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = mutedBrush,
            FontSize = 12.5
        };
        _showFreeCheck.Checked += (_, _) => ApplyFilter();
        _showFreeCheck.Unchecked += (_, _) => ApplyFilter();
        leftCtrl.Children.Add(_showFreeCheck);

        var rightCtrl = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(rightCtrl, Dock.Right);
        rightCtrl.Children.Add(MakeActionButton("+ 新增单子", OnAddOrderClick, accent: false, headerBg, borderBrush, textBrush));
        rightCtrl.Children.Add(MakeActionButton("🔄 同步目录", () => _syncService.RequestSync(immediate: true), accent: false, headerBg, borderBrush, textBrush));
        rightCtrl.Children.Add(MakeActionButton("🤖 AI 整理群聊", () => _syncService.RequestAiDigest(), accent: true, headerBg, borderBrush, textBrush));

        ctrlBar.Children.Add(rightCtrl);
        ctrlBar.Children.Add(leftCtrl);
        headerStack.Children.Add(ctrlBar);

        headerCard.Child = headerStack;
        DockPanel.SetDock(headerCard, Dock.Top);
        root.Children.Add(headerCard);

        // Bottom status
        _statusText = new TextBlock
        {
            Margin = new Thickness(4, 8, 4, 0),
            Foreground = mutedBrush,
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        DockPanel.SetDock(_statusText, Dock.Bottom);
        root.Children.Add(_statusText);

        // Main table container card
        var tableCard = new Border
        {
            Background = cardBg,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            ClipToBounds = true
        };

        _grid = new DataGrid
        {
            ItemsSource = _rows,
            AutoGenerateColumns = false,
            CanUserAddRows = false,
            CanUserDeleteRows = false,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            RowHeaderWidth = 0,
            RowHeight = 38,
            ColumnHeaderHeight = 36,
            FontSize = 13,
            Background = cardBg,
            RowBackground = cardBg,
            AlternatingRowBackground = altRowBg,
            Foreground = textBrush,
            BorderThickness = new Thickness(0),
            HorizontalGridLinesBrush = borderBrush,
            SelectionUnit = DataGridSelectionUnit.FullRow
        };

        var headerStyle = new Style(typeof(DataGridColumnHeader));
        headerStyle.Setters.Add(new Setter(Control.BackgroundProperty, headerBg));
        headerStyle.Setters.Add(new Setter(Control.ForegroundProperty, mutedBrush));
        headerStyle.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.SemiBold));
        headerStyle.Setters.Add(new Setter(Control.FontSizeProperty, 12.5));
        headerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 0, 10, 0)));
        headerStyle.Setters.Add(new Setter(Control.BorderBrushProperty, borderBrush));
        headerStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
        _grid.ColumnHeaderStyle = headerStyle;

        var cellStyle = new Style(typeof(DataGridCell));
        cellStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 0, 8, 0)));
        cellStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        cellStyle.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
        _grid.CellStyle = cellStyle;

        _grid.CellEditEnding += (_, _) => Dispatcher.BeginInvoke(PersistAllRowsAndRefresh);

        _grid.Columns.Add(new DataGridTextColumn
        {
            Header = "项目名称",
            Binding = new Binding(nameof(OrderLedgerRow.Title)) { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
            Width = new DataGridLength(1.65, DataGridLengthUnitType.Star)
        });

        _grid.Columns.Add(new DataGridComboBoxColumn
        {
            Header = "分类",
            ItemsSource = OrderGroups.DisplayChoices,
            SelectedItemBinding = new Binding(nameof(OrderLedgerRow.GroupLabel)) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
            Width = 92
        });

        _grid.Columns.Add(new DataGridTextColumn
        {
            Header = "月份",
            Binding = new Binding(nameof(OrderLedgerRow.Month)) { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
            Width = 76
        });

        _grid.Columns.Add(new DataGridTextColumn
        {
            Header = "报价 ¥",
            Binding = new Binding(nameof(OrderLedgerRow.QuoteText)) { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
            Width = 78
        });

        _grid.Columns.Add(new DataGridTextColumn
        {
            Header = "已收 ¥",
            Binding = new Binding(nameof(OrderLedgerRow.ReceivedText)) { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
            Width = 78
        });

        _grid.Columns.Add(BuildOutstandingColumn());
        _grid.Columns.Add(BuildAdjustColumn());
        _grid.Columns.Add(BuildFolderColumn());

        _grid.Columns.Add(new DataGridTextColumn
        {
            Header = "群聊 / 备注",
            Binding = new Binding(nameof(OrderLedgerRow.ChatAndNote)) { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
            Width = new DataGridLength(1.4, DataGridLengthUnitType.Star)
        });

        tableCard.Child = _grid;
        root.Children.Add(tableCard);
        Content = root;
    }

    private static (TextBlock ValueBlock, Border Card) MakeKpiCard(
        string label, string initialValue, Brush valueBrush, Brush bg, Brush mutedBrush)
    {
        var val = new TextBlock
        {
            Text = initialValue,
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Foreground = valueBrush,
            Margin = new Thickness(0, 2, 0, 0)
        };
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = label, FontSize = 11.5, Foreground = mutedBrush });
        sp.Children.Add(val);
        var card = new Border
        {
            Background = bg,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 0, 8, 0),
            Child = sp
        };
        return (val, card);
    }

    private static DataGridTemplateColumn BuildOutstandingColumn()
    {
        var col = new DataGridTemplateColumn { Header = "待收", Width = 80 };
        var tb = new FrameworkElementFactory(typeof(TextBlock));
        tb.SetBinding(TextBlock.TextProperty, new Binding(nameof(OrderLedgerRow.OutstandingText)));
        tb.SetBinding(TextBlock.ForegroundProperty, new Binding(nameof(OrderLedgerRow.OutstandingBrush)));
        tb.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        tb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        tb.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 0, 6, 0));
        col.CellTemplate = new DataTemplate { VisualTree = tb };
        return col;
    }

    private DataGridTemplateColumn BuildAdjustColumn()
    {
        var col = new DataGridTemplateColumn { Header = "快捷调账", Width = 158 };
        var sp = new FrameworkElementFactory(typeof(StackPanel));
        sp.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        sp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

        sp.AppendChild(MakeCellButton("+100", (_, e) => WithRow(e, r => r.AdjustReceived(100))));
        sp.AppendChild(MakeCellButton("-100", (_, e) => WithRow(e, r => r.AdjustReceived(-100))));
        sp.AppendChild(MakeCellButton("结清", (_, e) => WithRow(e, r => r.SettleFull())));

        col.CellTemplate = new DataTemplate { VisualTree = sp };
        return col;
    }

    private DataGridTemplateColumn BuildFolderColumn()
    {
        var col = new DataGridTemplateColumn { Header = "目录", Width = 66 };
        var btn = MakeCellButton("打开", (_, e) =>
        {
            if ((e.OriginalSource as FrameworkElement)?.DataContext is OrderLedgerRow row && row.HasFolder)
            {
                try
                {
                    Process.Start(new ProcessStartInfo("explorer.exe", $"\"{row.Model.FolderPath}\"")
                    {
                        UseShellExecute = true
                    });
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, $"无法打开目录：{ex.Message}", "打开目录失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            else
            {
                MessageBox.Show(this, "该单目前为纯记录（尚未建文件夹）。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        });
        col.CellTemplate = new DataTemplate { VisualTree = btn };
        return col;
    }

    private void WithRow(RoutedEventArgs e, Action<OrderLedgerRow> action)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is OrderLedgerRow row)
        {
            action(row);
            PersistAllRowsAndRefresh();
        }
    }

    private static FrameworkElementFactory MakeCellButton(string text, RoutedEventHandler onClick)
    {
        var f = new FrameworkElementFactory(typeof(Button));
        f.SetValue(ContentControl.ContentProperty, text);
        f.SetValue(Control.PaddingProperty, new Thickness(7, 2, 7, 2));
        f.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 0, 2, 0));
        f.SetValue(Control.FontSizeProperty, 11.5);
        f.SetValue(FrameworkElement.CursorProperty, System.Windows.Input.Cursors.Hand);
        f.AddHandler(ButtonBase.ClickEvent, onClick);
        return f;
    }

    private static Button MakeActionButton(
        string text, Action onClick, bool accent, Brush bg, Brush border, Brush fg)
    {
        var b = new Button
        {
            Content = text,
            Padding = new Thickness(12, 5, 12, 5),
            Margin = new Thickness(8, 0, 0, 0),
            Cursor = System.Windows.Input.Cursors.Hand,
            Background = accent ? new SolidColorBrush(Color.FromRgb(37, 99, 235)) : bg,
            Foreground = accent ? Brushes.White : fg,
            BorderBrush = accent ? new SolidColorBrush(Color.FromRgb(37, 99, 235)) : border,
            BorderThickness = new Thickness(1),
            FontSize = 12.5
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private void OnAddOrderClick()
    {
        var month = _monthFilter.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(month) || month == "全部月份")
        {
            month = DateTime.Now.ToString("yyyy-MM");
        }

        var item = new OrderFileData
        {
            Id = Guid.NewGuid().ToString("N")[..10],
            Title = "新订单（双击改名）",
            Group = OrderGroups.Active,
            GroupLocked = true,
            Month = month,
            Quote = 0m,
            Received = 0m,
            PaymentStatus = OrderPaymentStatuses.Unpaid,
            UpdatedAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz")
        };

        _allOrders.Insert(0, item);
        _syncService.SaveOrderAndRefresh(item);
        ApplyFilter();
    }

    public void UpdateOrders(List<OrderFileData> orders, string statusMessage)
    {
        _allOrders = orders.ToList();
        _statusText.Text = statusMessage;

        var selectedMonth = _monthFilter.SelectedItem as string;
        var months = _allOrders
            .Select(o => string.IsNullOrWhiteSpace(o.Month) ? DateTime.Now.ToString("yyyy-MM") : o.Month)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(m => m, StringComparer.Ordinal)
            .ToList();

        var currentMonth = DateTime.Now.ToString("yyyy-MM");
        if (!months.Contains(currentMonth))
        {
            months.Insert(0, currentMonth);
        }
        months.Insert(0, "全部月份");

        _monthFilter.ItemsSource = months;
        if (!string.IsNullOrWhiteSpace(selectedMonth) && months.Contains(selectedMonth))
        {
            _monthFilter.SelectedItem = selectedMonth;
        }
        else
        {
            _monthFilter.SelectedItem = currentMonth;
        }

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var selected = _monthFilter.SelectedItem as string ?? "全部月份";
        IEnumerable<OrderFileData> monthOrders = _allOrders;
        if (selected != "全部月份")
        {
            monthOrders = monthOrders.Where(o =>
                string.Equals(
                    string.IsNullOrWhiteSpace(o.Month) ? DateTime.Now.ToString("yyyy-MM") : o.Month,
                    selected,
                    StringComparison.OrdinalIgnoreCase));
        }

        var monthList = monthOrders.ToList();
        var freeCount = monthList.Count(o => o.Group == OrderGroups.Free);
        _showFreeCheck.Content = $"显示 free ({freeCount})";

        var showFree = _showFreeCheck.IsChecked == true;
        var visible = monthList
            .Where(o => showFree || o.Group != OrderGroups.Free)
            .OrderBy(o => OrderGroups.PriorityRank(o.Group)) // 已完成(0) -> 未完成(1) -> free(2)
            .ThenByDescending(o => o.Outstanding)
            .ThenBy(o => o.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _rows.Clear();
        foreach (var o in visible)
        {
            _rows.Add(new OrderLedgerRow(o));
        }

        UpdateSummary(monthList);
    }

    private void UpdateSummary(List<OrderFileData> monthList)
    {
        var done = monthList.Where(o => o.Group == OrderGroups.Done).ToList();
        var active = monthList.Where(o => o.Group == OrderGroups.Active).ToList();
        var free = monthList.Where(o => o.Group == OrderGroups.Free).ToList();

        var doneUnpaid = done.Sum(o => o.Outstanding);
        var billable = done.Concat(active).ToList();
        var totalQuote = billable.Sum(o => o.Quote ?? 0m);
        var totalReceived = billable.Sum(o => o.Received ?? 0m);

        _kpiDoneUnpaid.Text = $"¥{doneUnpaid:0.##} ({done.Count(o => o.Outstanding > 0)} 单待收)";
        _kpiTotalReceived.Text = $"¥{totalReceived:0.##} / ¥{totalQuote:0.##}";
        _kpiActiveCount.Text = $"已完成 {done.Count} · 未完成 {active.Count} · free {free.Count}";
    }

    private void PersistAllRowsAndRefresh()
    {
        foreach (var row in _rows)
        {
            _syncService.SaveSingleOrderQuietly(row.Model);
        }
        ApplyFilter();
        _syncService.RequestSync(immediate: true);
    }
}

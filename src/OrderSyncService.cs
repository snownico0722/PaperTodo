using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;
using Application = System.Windows.Application;

namespace PaperTodo;

public sealed partial class AppController
{
    private OrderSyncService? _orderSyncService;
    private OrderLedgerWindow? _orderLedgerWindow;

    internal void StartOrderSyncService()
    {
        if (IsExiting || _orderSyncService != null)
        {
            return;
        }

        var config = OrderConfig.LoadOrCreate();
        if (!config.Enabled)
        {
            return;
        }

        _orderSyncService = new OrderSyncService(this, config);
        _orderSyncService.Start();
    }

    internal void StopOrderSyncService()
    {
        try
        {
            _orderLedgerWindow?.Close();
            _orderLedgerWindow = null;
        }
        catch
        {
        }

        var service = _orderSyncService;
        _orderSyncService = null;
        service?.Dispose();
    }

    internal void TriggerManualOrderSync()
    {
        if (_orderSyncService == null)
        {
            StartOrderSyncService();
        }
        _orderSyncService?.RequestSync(immediate: true);
    }

    internal void TriggerManualAiDigest()
    {
        if (_orderSyncService == null)
        {
            StartOrderSyncService();
        }
        _orderSyncService?.RequestAiDigest();
    }

    internal void ShowOrderLedgerWindow()
    {
        if (_orderSyncService == null)
        {
            StartOrderSyncService();
        }
        if (_orderSyncService == null)
        {
            return;
        }

        if (_orderLedgerWindow == null || !_orderLedgerWindow.IsLoaded)
        {
            _orderLedgerWindow = new OrderLedgerWindow(_orderSyncService);
            _orderLedgerWindow.Closed += (_, _) => _orderLedgerWindow = null;
            _orderLedgerWindow.Show();
        }
        else
        {
            if (_orderLedgerWindow.WindowState == WindowState.Minimized)
            {
                _orderLedgerWindow.WindowState = WindowState.Normal;
            }
            _orderLedgerWindow.Activate();
        }

        var latest = _orderSyncService.LastSnapshot;
        if (latest != null)
        {
            _orderLedgerWindow.UpdateOrders(latest.Orders, _orderSyncService.LastStatus);
        }
        else
        {
            _orderSyncService.RequestSync(immediate: true);
        }
    }

    internal string OrderSyncStatusSummary =>
        _orderSyncService?.LastStatus ?? "订单同步未启用";

    internal bool IsOrderGroupPaper(PaperData paper)
    {
        if (paper.Type != PaperTypes.Todo) return false;
        var t = paper.Title?.Trim() ?? "";
        return string.Equals(t, OrderGroups.ActivePaperTitle, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(t, OrderGroups.DonePaperTitle, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(t, OrderGroups.FreePaperTitle, StringComparison.OrdinalIgnoreCase);
    }

    internal bool TryMoveOrderFromTodoItem(PaperData paper, PaperItem item, string targetGroup)
    {
        if (!IsOrderGroupPaper(paper) || _orderSyncService == null)
        {
            return false;
        }

        var normalizedTarget = OrderGroups.Normalize(targetGroup);
        var currentGroup = OrderGroups.Normalize(paper.Title);
        if (currentGroup == normalizedTarget)
        {
            return false;
        }

        return _orderSyncService.MoveOrderByTodoItem(item, normalizedTarget);
    }

    internal void ApplyOrderSyncSnapshot(OrderSyncSnapshot snapshot)
    {
        if (IsExiting)
        {
            return;
        }

        try
        {
            using (SuppressPaperPluginEventScans())
            {
                var activeOrders = snapshot.Orders
                    .Where(o => o.Group == OrderGroups.Active)
                    .OrderBy(o => o.Title, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var doneOrders = snapshot.Orders
                    .Where(o => o.Group == OrderGroups.Done)
                    .OrderBy(o => o.Title, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var freeOrders = snapshot.Orders
                    .Where(o => o.Group == OrderGroups.Free)
                    .OrderBy(o => o.Title, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                SyncGroupPaper(OrderGroups.ActivePaperTitle, activeOrders, collapseByDefault: false);
                SyncGroupPaper(OrderGroups.DonePaperTitle, doneOrders, collapseByDefault: true);
                SyncGroupPaper(OrderGroups.FreePaperTitle, freeOrders, collapseByDefault: true);
                SyncLedgerPaper(snapshot, activeOrders, doneOrders, freeOrders);
            }

            if (_orderLedgerWindow != null && _orderLedgerWindow.IsLoaded)
            {
                _orderLedgerWindow.UpdateOrders(snapshot.Orders, snapshot.StatusMessage);
            }

            MarkDirty();
            RefreshTrayMenu();
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("ApplyOrderSyncSnapshot failed: {0}", ex);
        }
    }

    private void SyncGroupPaper(string title, List<OrderFileData> orders, bool collapseByDefault)
    {
        var paper = State.Papers.FirstOrDefault(p =>
            p.Type == PaperTypes.Todo &&
            string.Equals(p.Title?.Trim(), title, StringComparison.OrdinalIgnoreCase));

        bool created = false;
        if (paper == null)
        {
            paper = CreatePaper(PaperTypes.Todo, show: false);
            if (paper == null)
            {
                return;
            }
            paper.Title = title;
            paper.IsCollapsed = collapseByDefault;
            paper.IsVisible = true;
            created = true;
        }

        var existingByKey = new Dictionary<string, PaperItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var existing in paper.Items)
        {
            var key = !string.IsNullOrWhiteSpace(existing.LinkedPath)
                ? "path:" + existing.LinkedPath.TrimEnd('\\')
                : "text:" + (existing.Text ?? "").Split(" · ")[0].Trim();
            existingByKey[key] = existing;
        }

        var updatedItems = new List<PaperItem>(orders.Count);
        bool changed = created || paper.Items.Count != orders.Count;

        for (int i = 0; i < orders.Count; i++)
        {
            var order = orders[i];
            var key = !string.IsNullOrWhiteSpace(order.FolderPath)
                ? "path:" + order.FolderPath.TrimEnd('\\')
                : "text:" + order.Title.Trim();
            var text = order.FormatTodoText();

            if (existingByKey.TryGetValue(key, out var existing))
            {
                bool shouldHaveDir = !string.IsNullOrWhiteSpace(order.FolderPath);
                bool desiredDone = order.Group == OrderGroups.Done;
                if (!string.Equals(existing.Text, text, StringComparison.Ordinal) ||
                    existing.Order != i ||
                    (shouldHaveDir && existing.LinkedPathIsDirectory != true))
                {
                    existing.Text = text;
                    existing.Order = i;
                    if (shouldHaveDir)
                    {
                        existing.LinkPath(order.FolderPath, isDirectory: true);
                    }
                    changed = true;
                }

                // 勾选状态必须与所在分组一致：未完成/free 不显示对号，已完成一律显示对号。
                if (existing.Done != desiredDone)
                {
                    existing.Done = desiredDone;
                    changed = true;
                }
                updatedItems.Add(existing);
            }
            else
            {
                var item = new PaperItem
                {
                    Text = text,
                    Done = order.Group == OrderGroups.Done,
                    Order = i
                };
                if (!string.IsNullOrWhiteSpace(order.FolderPath))
                {
                    item.LinkPath(order.FolderPath, isDirectory: true);
                }
                updatedItems.Add(item);
                changed = true;
            }
        }

        if (!changed)
        {
            return;
        }

        paper.Items.Clear();
        paper.Items.AddRange(updatedItems);

        if (_windows.TryGetValue(paper.Id, out var window))
        {
            window.RefreshTodoRowsForExternalMutation();
        }
        else if (created)
        {
            ShowPaper(paper, activate: false);
        }
    }

    private void SyncLedgerPaper(
        OrderSyncSnapshot snapshot,
        List<OrderFileData> activeOrders,
        List<OrderFileData> doneOrders,
        List<OrderFileData> freeOrders)
    {
        var paper = State.Papers.FirstOrDefault(p =>
            p.Type == PaperTypes.Note &&
            string.Equals(p.Title?.Trim(), OrderGroups.LedgerPaperTitle, StringComparison.OrdinalIgnoreCase));

        bool created = false;
        if (paper == null)
        {
            paper = CreatePaper(PaperTypes.Note, show: false);
            if (paper == null)
            {
                return;
            }
            paper.Title = OrderGroups.LedgerPaperTitle;
            paper.IsCollapsed = true;
            paper.IsVisible = true;
            created = true;
        }

        var doneQuote = doneOrders.Sum(o => o.Quote ?? 0m);
        var doneRec = doneOrders.Sum(o => o.Received ?? 0m);
        var doneUnpaid = doneOrders.Sum(o => o.Outstanding);
        var activeQuote = activeOrders.Sum(o => o.Quote ?? 0m);
        var activeRec = activeOrders.Sum(o => o.Received ?? 0m);
        var activeUnpaid = activeOrders.Sum(o => o.Outstanding);

        var sb = new StringBuilder();
        sb.AppendLine($"本月账本概览（{DateTime.Now:yyyy-MM}）");
        sb.AppendLine($"已完成：{doneOrders.Count} 单 · 报价 ¥{doneQuote:0.##} · 已收 ¥{doneRec:0.##} · 待收 ¥{doneUnpaid:0.##}");
        sb.AppendLine($"未完成：{activeOrders.Count} 单 · 报价 ¥{activeQuote:0.##} · 已收 ¥{activeRec:0.##} · 待收 ¥{activeUnpaid:0.##}");
        sb.AppendLine($"free：{freeOrders.Count} 单（默认折叠，右键可复活）");
        sb.AppendLine();
        sb.AppendLine("点击本胶囊或右键托盘「打开月度账本表格」进入实时可编辑表格。");

        if (!string.IsNullOrWhiteSpace(snapshot.AiBriefing))
        {
            sb.AppendLine();
            sb.AppendLine($"AI 简报：{snapshot.AiBriefing}");
        }

        var content = sb.ToString().TrimEnd();
        if (!created && string.Equals(paper.Content, content, StringComparison.Ordinal))
        {
            return;
        }

        paper.Content = content;
        if (_windows.TryGetValue(paper.Id, out var window))
        {
            window.RefreshNoteForExternalChange();
        }
        else if (created)
        {
            ShowPaper(paper, activate: false);
        }
    }
}

internal sealed class OrderSyncService : IDisposable
{
    private const string OrderFileName = "_order.json";
    private readonly AppController _controller;
    private readonly OrderConfig _config;
    private readonly OrderAiService _aiService;
    private readonly DispatcherTimer _periodicTimer;
    private readonly DispatcherTimer _aiTimer;
    private readonly DispatcherTimer _debounceTimer;
    private FileSystemWatcher? _workWatcher;
    private int _isSyncing;
    private int _isAiRunning;
    private bool _disposed;

    private static readonly Regex TrailingAmountRegex = new(
        @"(?<!\d)(\d{2,6}(?:\.\d{1,2})?)(?:每套|元)?\s*$",
        RegexOptions.Compiled);

    private static readonly Regex SiwxDateRegex = new(
        @"^##\s+(\d{4}-\d{2}-\d{2})\s*$",
        RegexOptions.Compiled);

    private static readonly Regex SiwxMsgRegex = new(
        @"^\*\*(.+?)\*\*\s+`(\d{2}:\d{2}:\d{2})`[：:]\s*(.*)$",
        RegexOptions.Compiled);

    public string LastStatus { get; private set; } = "等待首次同步…";
    public OrderSyncSnapshot? LastSnapshot { get; private set; }

    public OrderSyncService(AppController controller, OrderConfig config)
    {
        _controller = controller;
        _config = config;
        _aiService = new OrderAiService(config);

        _periodicTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(Math.Clamp(_config.SyncIntervalSeconds, 10, 3600))
        };
        _periodicTimer.Tick += (_, _) => RequestSync(immediate: false);

        _aiTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMinutes(Math.Clamp(_config.Ai.IntervalMinutes, 5, 1440))
        };
        _aiTimer.Tick += (_, _) => RequestAiDigest();

        _debounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _debounceTimer.Tick += (_, _) =>
        {
            _debounceTimer.Stop();
            RequestSync(immediate: false);
        };
    }

    public void Start()
    {
        SetupWatcher();
        _periodicTimer.Start();
        if (_config.Ai.Enabled && !string.IsNullOrWhiteSpace(_config.Ai.ResolveApiKey()))
        {
            _aiTimer.Start();
        }
        _debounceTimer.Interval = TimeSpan.FromSeconds(1.2);
        _debounceTimer.Start();
    }

    private void SetupWatcher()
    {
        if (!Directory.Exists(_config.WorkRoot))
        {
            return;
        }

        try
        {
            var watcher = new FileSystemWatcher(_config.WorkRoot)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName | NotifyFilters.LastWrite,
                EnableRaisingEvents = true
            };

            FileSystemEventHandler onChanged = (_, e) =>
            {
                if (_disposed) return;
                if (e.Name != null && e.Name.EndsWith(OrderFileName, StringComparison.OrdinalIgnoreCase) &&
                    Volatile.Read(ref _isSyncing) == 1)
                {
                    return;
                }
                ScheduleDebouncedSync();
            };

            RenamedEventHandler onRenamed = (_, _) => ScheduleDebouncedSync();

            watcher.Created += onChanged;
            watcher.Deleted += onChanged;
            watcher.Changed += onChanged;
            watcher.Renamed += onRenamed;
            _workWatcher = watcher;
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("OrderSyncService watcher setup failed: {0}", ex);
        }
    }

    private void ScheduleDebouncedSync()
    {
        if (_disposed) return;
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_disposed) return;
            _debounceTimer.Stop();
            _debounceTimer.Interval = TimeSpan.FromSeconds(2);
            _debounceTimer.Start();
        });
    }

    public void RequestSync(bool immediate)
    {
        if (_disposed || Interlocked.CompareExchange(ref _isSyncing, 1, 0) != 0)
        {
            return;
        }

        Task.Run(() =>
        {
            try
            {
                var snapshot = BuildSnapshot();
                LastSnapshot = snapshot;
                LastStatus = snapshot.StatusMessage;

                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    if (!_disposed)
                    {
                        _controller.ApplyOrderSyncSnapshot(snapshot);
                    }
                });
            }
            catch (Exception ex)
            {
                LastStatus = $"同步失败：{ex.Message}";
                Trace.TraceWarning("OrderSyncService sync failed: {0}", ex);
            }
            finally
            {
                Interlocked.Exchange(ref _isSyncing, 0);
            }
        });
    }

    public void RequestAiDigest()
    {
        if (_disposed || Interlocked.CompareExchange(ref _isAiRunning, 1, 0) != 0)
        {
            return;
        }

        Task.Run(async () =>
        {
            try
            {
                var config = OrderConfig.LoadOrCreate();
                var aiService = new OrderAiService(config);
                var wechatChats = ReadSiwxExports(config.SiwxExportsRoot, config.Ai.PinnedBossChats);
                var wecomChats = ReadWecomExports(config.WecomExportsRoot);
                var allChats = wechatChats.Concat(wecomChats).ToList();

                var snapshot = BuildSnapshot();
                var digest = await aiService.AnalyzeAsync(snapshot.Orders, allChats);
                if (digest != null)
                {
                    ApplyAiDigestToFiles(digest, snapshot.Orders, config);
                }

                LastStatus = aiService.LastRunStatus;
                var refreshed = BuildSnapshot(overrideAiBriefing: aiService.LastBriefing);
                LastSnapshot = refreshed;

                Application.Current?.Dispatcher.BeginInvoke(() =>
                {
                    if (!_disposed)
                    {
                        _controller.ApplyOrderSyncSnapshot(refreshed);
                    }
                });
            }
            catch (Exception ex)
            {
                LastStatus = $"AI 整理失败：{ex.Message}";
                Trace.TraceWarning("RequestAiDigest failed: {0}", ex);
            }
            finally
            {
                Interlocked.Exchange(ref _isAiRunning, 0);
            }
        });
    }

    private void ApplyAiDigestToFiles(OrderAiDigestResult digest, List<OrderFileData> orders, OrderConfig config)
    {
        foreach (var u in digest.Updates)
        {
            if (string.IsNullOrWhiteSpace(u.Title)) continue;
            var match = orders.FirstOrDefault(o =>
                string.Equals(o.Title, u.Title, StringComparison.OrdinalIgnoreCase) ||
                o.Title.Contains(u.Title, StringComparison.OrdinalIgnoreCase));
            if (match == null) continue;

            bool changed = false;
            if (!string.IsNullOrWhiteSpace(u.LatestProgress) && match.AiSummary != u.LatestProgress.Trim())
            {
                match.AiSummary = u.LatestProgress.Trim();
                changed = true;
            }
            if (!string.IsNullOrWhiteSpace(u.ChatName) && string.IsNullOrWhiteSpace(match.ChatName))
            {
                match.ChatName = u.ChatName.Trim();
                match.ChatSource = string.IsNullOrWhiteSpace(u.ChatSource) ? "wechat" : u.ChatSource.Trim();
                changed = true;
            }
            // Only fill missing quote; never overwrite user-entered amounts or user classification.
            if (match.Quote == null && u.SuggestedQuote is > 0m)
            {
                match.Quote = u.SuggestedQuote;
                match.RecalculatePaymentStatus();
                changed = true;
            }

            if (changed)
            {
                SaveSingleOrderQuietly(match);
            }
        }

        if (config.Ai.AutoAddDiscoveredOrders && digest.DiscoveredOrders.Count > 0)
        {
            var extras = LoadExtraOrders();
            bool extrasChanged = false;
            foreach (var d in digest.DiscoveredOrders)
            {
                var t = d.Title?.Trim() ?? "";
                if (string.IsNullOrWhiteSpace(t)) continue;
                bool exists = orders.Any(o => o.Title.Contains(t, StringComparison.OrdinalIgnoreCase) || t.Contains(o.Title, StringComparison.OrdinalIgnoreCase))
                    || extras.Any(e => e.Title.Contains(t, StringComparison.OrdinalIgnoreCase));
                if (exists) continue;

                var item = new OrderFileData
                {
                    Id = Guid.NewGuid().ToString("N")[..10],
                    Title = t,
                    Group = OrderGroups.Active,
                    GroupLocked = true,
                    Month = DateTime.Now.ToString("yyyy-MM"),
                    Quote = d.Quote,
                    Received = 0m,
                    ChatSource = string.IsNullOrWhiteSpace(d.ChatSource) ? "wechat" : d.ChatSource.Trim(),
                    ChatName = d.ChatName?.Trim() ?? "",
                    AiSummary = $"[AI发现] {d.Note?.Trim()}",
                    UpdatedAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz")
                };
                item.RecalculatePaymentStatus();
                extras.Add(item);
                extrasChanged = true;
            }
            if (extrasChanged)
            {
                SaveExtraOrders(extras);
            }
        }
    }

    public void SaveSingleOrderQuietly(OrderFileData order)
    {
        order.RecalculatePaymentStatus();
        order.UpdatedAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz");

        if (!string.IsNullOrWhiteSpace(order.FolderPath) && Directory.Exists(order.FolderPath))
        {
            WriteOrderFileAtomic(Path.Combine(order.FolderPath, OrderFileName), order);
            return;
        }

        var extras = LoadExtraOrders();
        var idx = extras.FindIndex(e =>
            (!string.IsNullOrWhiteSpace(order.Id) && e.Id == order.Id) ||
            string.Equals(e.Title, order.Title, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
            extras[idx] = order;
        else
            extras.Add(order);
        SaveExtraOrders(extras);
    }

    public void SaveOrderAndRefresh(OrderFileData order)
    {
        SaveSingleOrderQuietly(order);
        RequestSync(immediate: true);
    }

    public bool MoveOrderByTodoItem(PaperItem item, string targetGroup)
    {
        var snapshot = LastSnapshot;
        if (snapshot == null)
        {
            return false;
        }

        OrderFileData? match = null;
        if (!string.IsNullOrWhiteSpace(item.LinkedPath))
        {
            var normalizedPath = item.LinkedPath.TrimEnd('\\');
            match = snapshot.Orders.FirstOrDefault(o =>
                !string.IsNullOrWhiteSpace(o.FolderPath) &&
                string.Equals(o.FolderPath.TrimEnd('\\'), normalizedPath, StringComparison.OrdinalIgnoreCase));
        }

        if (match == null)
        {
            var leadTitle = (item.Text ?? "").Split(" · ")[0].Trim();
            if (!string.IsNullOrWhiteSpace(leadTitle))
            {
                match = snapshot.Orders.FirstOrDefault(o =>
                    string.Equals(o.Title.Trim(), leadTitle, StringComparison.OrdinalIgnoreCase));
            }
        }

        if (match == null)
        {
            return false;
        }

        match.Group = OrderGroups.Normalize(targetGroup);
        match.GroupLocked = true;
        SaveOrderAndRefresh(match);
        return true;
    }

    private OrderSyncSnapshot BuildSnapshot(string? overrideAiBriefing = null)
    {
        var wechatChats = ReadSiwxExports(_config.SiwxExportsRoot, _config.Ai.PinnedBossChats);
        var wecomChats = ReadWecomExports(_config.WecomExportsRoot);
        var allChats = wechatChats.Concat(wecomChats).ToList();

        var ignored = new HashSet<string>(_config.IgnoredRootFolders, StringComparer.OrdinalIgnoreCase);
        var orders = new List<OrderFileData>();

        if (Directory.Exists(_config.WorkRoot))
        {
            foreach (var dir in Directory.EnumerateDirectories(_config.WorkRoot))
            {
                var name = Path.GetFileName(dir);
                if (string.IsNullOrWhiteSpace(name) ||
                    name.StartsWith('.') ||
                    name.StartsWith('_') ||
                    ignored.Contains(name))
                {
                    continue;
                }
                orders.Add(SyncFolder(dir, OrderGroups.Active, allChats));
            }

            var doneRoot = Path.Combine(_config.WorkRoot, "已完成");
            if (Directory.Exists(doneRoot))
            {
                foreach (var dir in Directory.EnumerateDirectories(doneRoot))
                {
                    var name = Path.GetFileName(dir);
                    if (string.IsNullOrWhiteSpace(name) || name.StartsWith('.') || name.StartsWith('_'))
                        continue;
                    orders.Add(SyncFolder(dir, OrderGroups.Done, allChats));
                }
            }

            var freeRoot = Path.Combine(_config.WorkRoot, "free");
            if (Directory.Exists(freeRoot))
            {
                foreach (var dir in Directory.EnumerateDirectories(freeRoot))
                {
                    var name = Path.GetFileName(dir);
                    if (string.IsNullOrWhiteSpace(name) || name.StartsWith('.') || name.StartsWith('_'))
                        continue;
                    orders.Add(SyncFolder(dir, OrderGroups.Free, allChats));
                }
            }
        }

        foreach (var extra in LoadExtraOrders())
        {
            extra.RecalculatePaymentStatus();
            orders.Add(extra);
        }

        var now = DateTimeOffset.Now;
        var briefing = overrideAiBriefing ?? _aiService.LastBriefing;
        var status = $"已同步 {orders.Count} 单 · 微信 {wechatChats.Count} / 企微 {wecomChats.Count} · {_aiService.LastRunStatus} · {now:HH:mm:ss}";
        return new OrderSyncSnapshot
        {
            SyncedAt = now,
            Orders = orders,
            WeChatChatCount = wechatChats.Count,
            WeComChatCount = wecomChats.Count,
            AiBriefing = briefing,
            StatusMessage = status
        };
    }

    private OrderFileData SyncFolder(string folderPath, string defaultFolderGroup, List<ChatMessageSummary> allChats)
    {
        var folderName = Path.GetFileName(folderPath);
        var orderFilePath = Path.Combine(folderPath, OrderFileName);
        OrderFileData? data = null;
        string? existingJson = null;

        if (File.Exists(orderFilePath))
        {
            try
            {
                existingJson = File.ReadAllText(orderFilePath, Encoding.UTF8);
                data = JsonSerializer.Deserialize<OrderFileData>(existingJson, OrderConfig.JsonOptions);
            }
            catch
            {
                data = null;
            }
        }

        bool isNew = data == null;
        data ??= new OrderFileData();

        if (isNew)
        {
            data.Title = folderName;
            data.Group = defaultFolderGroup;
            data.GroupLocked = true;
            data.Month = Directory.GetLastWriteTime(folderPath).ToString("yyyy-MM");
        }
        else
        {
            // Respect user's classification & custom title whenever _order.json already exists!
            if (string.IsNullOrWhiteSpace(data.Title)) data.Title = folderName;
            if (!data.GroupLocked) data.Group = defaultFolderGroup;
            if (string.IsNullOrWhiteSpace(data.Month))
            {
                data.Month = Directory.GetLastWriteTime(folderPath).ToString("yyyy-MM");
            }
        }

        data.FolderPath = folderPath;

        if (isNew && data.Quote == null)
        {
            var m = TrailingAmountRegex.Match(folderName);
            if (m.Success && decimal.TryParse(m.Groups[1].Value, out var inferred) && inferred >= 10m)
            {
                data.Quote = inferred;
            }
        }

        data.RecalculatePaymentStatus();

        var matchedChat = MatchBestChat(data.Title, data.ChatName, allChats);
        if (matchedChat != null)
        {
            data.ChatSource = matchedChat.Source;
            data.ChatName = matchedChat.DisplayName;
            data.LastChatTime = matchedChat.LastTimestamp;
            data.LastChatPreview = matchedChat.LastPreview;
        }

        if (_config.AutoCreateOrderFiles)
        {
            var checkCopy = JsonSerializer.Serialize(data, OrderConfig.JsonOptions);
            bool meaningfulChange = existingJson == null || !JsonEqualIgnoringUpdatedAt(existingJson, checkCopy);
            if (meaningfulChange)
            {
                data.UpdatedAt = DateTimeOffset.Now.ToString("yyyy-MM-ddTHH:mm:sszzz");
                WriteOrderFileAtomic(orderFilePath, data);
            }
        }

        return data;
    }

    private static void WriteOrderFileAtomic(string path, OrderFileData data)
    {
        try
        {
            var finalJson = JsonSerializer.Serialize(data, OrderConfig.JsonOptions);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, finalJson, new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning("Write _order.json failed for {0}: {1}", path, ex.Message);
        }
    }

    private static List<OrderFileData> LoadExtraOrders()
    {
        try
        {
            var path = OrderConfig.ExtraOrdersPath;
            if (!File.Exists(path)) return new List<OrderFileData>();
            var json = File.ReadAllText(path, Encoding.UTF8);
            return JsonSerializer.Deserialize<List<OrderFileData>>(json, OrderConfig.JsonOptions) ?? new List<OrderFileData>();
        }
        catch
        {
            return new List<OrderFileData>();
        }
    }

    private static void SaveExtraOrders(List<OrderFileData> list)
    {
        try
        {
            var tmp = OrderConfig.ExtraOrdersPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(list, OrderConfig.JsonOptions), new UTF8Encoding(false));
            File.Move(tmp, OrderConfig.ExtraOrdersPath, overwrite: true);
        }
        catch
        {
        }
    }

    private static bool JsonEqualIgnoringUpdatedAt(string a, string b)
    {
        try
        {
            var da = JsonSerializer.Deserialize<OrderFileData>(a, OrderConfig.JsonOptions);
            var db = JsonSerializer.Deserialize<OrderFileData>(b, OrderConfig.JsonOptions);
            if (da == null || db == null) return false;
            da.UpdatedAt = "";
            db.UpdatedAt = "";
            return JsonSerializer.Serialize(da, OrderConfig.JsonOptions) == JsonSerializer.Serialize(db, OrderConfig.JsonOptions);
        }
        catch
        {
            return false;
        }
    }

    private static ChatMessageSummary? MatchBestChat(
        string folderTitle,
        string existingChatName,
        List<ChatMessageSummary> allChats)
    {
        if (allChats.Count == 0) return null;

        if (!string.IsNullOrWhiteSpace(existingChatName))
        {
            var byName = allChats.FirstOrDefault(c =>
                string.Equals(c.DisplayName, existingChatName, StringComparison.OrdinalIgnoreCase));
            if (byName != null) return byName;
        }

        var tokens = ExtractKeywords(folderTitle);
        ChatMessageSummary? best = null;
        int bestScore = 0;

        foreach (var chat in allChats)
        {
            int score = 0;
            foreach (var tok in tokens)
            {
                if (chat.DisplayName.Contains(tok, StringComparison.OrdinalIgnoreCase))
                    score += 5;
                else if (chat.SearchableText.Contains(tok, StringComparison.OrdinalIgnoreCase))
                    score += 2;
            }

            if (score > bestScore)
            {
                bestScore = score;
                best = chat;
            }
        }

        return bestScore >= 2 ? best : null;
    }

    private static List<string> ExtractKeywords(string title)
    {
        var cleaned = Regex.Replace(title, @"\s+\d+(?:每套)?$", "");
        cleaned = cleaned.Replace("微信-", "").Trim();
        var rawTokens = Regex.Split(cleaned, @"[\s\-_、，,]+")
            .Where(t => t.Length >= 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (rawTokens.Count == 0 && cleaned.Length >= 2)
        {
            rawTokens.Add(cleaned);
        }
        return rawTokens;
    }

    private static List<ChatMessageSummary> ReadSiwxExports(string root, List<string> pinnedBossChats)
    {
        var result = new Dictionary<string, (string CreatedAt, ChatMessageSummary Summary)>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(root))
        {
            return new List<ChatMessageSummary>();
        }

        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var manifestPath = Path.Combine(dir, "manifest.json");
            if (!File.Exists(manifestPath)) continue;

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath, Encoding.UTF8));
                var el = doc.RootElement;
                var chatId = el.TryGetProperty("chat", out var cp) ? cp.GetString() ?? "" : "";
                var display = el.TryGetProperty("display", out var dp) ? dp.GetString() ?? "" : Path.GetFileName(dir);
                var createdAt = el.TryGetProperty("created_at", out var cap) ? cap.GetString() ?? "" : "";
                if (string.IsNullOrWhiteSpace(chatId)) chatId = display;

                if (result.TryGetValue(chatId, out var prev) &&
                    string.CompareOrdinal(createdAt, prev.CreatedAt) <= 0)
                {
                    continue;
                }

                string mdPath = "";
                if (el.TryGetProperty("files", out var filesEl) && filesEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var f in filesEl.EnumerateArray())
                    {
                        var candidate = f.GetString() ?? "";
                        if (candidate.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && File.Exists(candidate))
                        {
                            mdPath = candidate;
                            break;
                        }
                    }
                }
                if (string.IsNullOrEmpty(mdPath))
                {
                    mdPath = Directory.EnumerateFiles(dir, "*.md").FirstOrDefault() ?? "";
                }

                bool isGroupOrPinned =
                    chatId.EndsWith("@chatroom", StringComparison.OrdinalIgnoreCase) ||
                    display.Contains("群") ||
                    pinnedBossChats.Any(p => display.Contains(p, StringComparison.OrdinalIgnoreCase));

                var (lastTs, lastSender, lastPreview, tailText) = ParseSiwxMarkdownTail(mdPath);
                result[chatId] = (createdAt, new ChatMessageSummary
                {
                    Source = "wechat",
                    ChatId = chatId,
                    DisplayName = display,
                    IsGroupOrPinned = isGroupOrPinned,
                    LastTimestamp = lastTs,
                    LastSender = lastSender,
                    LastPreview = lastPreview,
                    SearchableText = tailText
                });
            }
            catch
            {
            }
        }

        return result.Values.Select(v => v.Summary).ToList();
    }

    private static (string Timestamp, string Sender, string Preview, string TailText) ParseSiwxMarkdownTail(string mdPath)
    {
        if (string.IsNullOrEmpty(mdPath) || !File.Exists(mdPath))
            return ("", "", "", "");

        string content = ReadTailUtf8(mdPath, 48 * 1024);
        string currentDate = "";
        string lastTs = "";
        string lastSender = "";
        string lastPreview = "";

        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.Trim();
            var dm = SiwxDateRegex.Match(line);
            if (dm.Success)
            {
                currentDate = dm.Groups[1].Value;
                continue;
            }
            var mm = SiwxMsgRegex.Match(line);
            if (mm.Success)
            {
                lastSender = mm.Groups[1].Value.Trim();
                var time = mm.Groups[2].Value;
                lastTs = string.IsNullOrEmpty(currentDate) ? time : $"{currentDate} {time}";
                var body = mm.Groups[3].Value.Trim();
                if (!string.IsNullOrWhiteSpace(body) && body != "[图片]")
                {
                    lastPreview = body.Length > 80 ? body[..80] + "…" : body;
                }
                else if (string.IsNullOrEmpty(lastPreview))
                {
                    lastPreview = body;
                }
            }
        }

        return (lastTs, lastSender, lastPreview, content);
    }

    private static List<ChatMessageSummary> ReadWecomExports(string root)
    {
        var list = new List<ChatMessageSummary>();
        if (!Directory.Exists(root))
        {
            return list;
        }

        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var chatMd = Path.Combine(dir, "000_chat.md");
            var deltaMd = Path.Combine(dir, "000_最新变化.md");
            var target = File.Exists(deltaMd) ? deltaMd : (File.Exists(chatMd) ? chatMd : "");
            if (string.IsNullOrEmpty(target)) continue;

            try
            {
                var tail = ReadTailUtf8(target, 32 * 1024);
                var lines = tail.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
                var preview = lines.LastOrDefault() ?? "";
                if (preview.Length > 80) preview = preview[..80] + "…";

                list.Add(new ChatMessageSummary
                {
                    Source = "wecom",
                    ChatId = Path.GetFileName(dir),
                    DisplayName = Path.GetFileName(dir),
                    IsGroupOrPinned = true,
                    LastTimestamp = File.GetLastWriteTime(target).ToString("yyyy-MM-dd HH:mm"),
                    LastSender = "企微",
                    LastPreview = preview,
                    SearchableText = tail
                });
            }
            catch
            {
            }
        }

        return list;
    }

    private static string ReadTailUtf8(string path, int maxBytes)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (fs.Length > maxBytes)
        {
            fs.Seek(-maxBytes, SeekOrigin.End);
        }
        using var sr = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return sr.ReadToEnd();
    }

    public void Dispose()
    {
        _disposed = true;
        _periodicTimer.Stop();
        _aiTimer.Stop();
        _debounceTimer.Stop();
        if (_workWatcher != null)
        {
            _workWatcher.EnableRaisingEvents = false;
            _workWatcher.Dispose();
            _workWatcher = null;
        }
    }
}

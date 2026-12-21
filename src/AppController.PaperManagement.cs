using System;
using System.Diagnostics;
using System.Linq;

namespace PaperTodo;

public sealed partial class AppController
{
    /// <summary>
    /// 打开设置窗口并直接定位到「纸片管理」页面。
    /// </summary>
    internal void OpenPaperManagementPage()
    {
        ShowSettingsWindow(SettingsPage.Papers);
    }

    /// <summary>
    /// 切换全局待办纸/笔记纸背景透明开关。
    /// </summary>
    private void TogglePaperBackgroundTransparent() =>
        SetSettingFromUi("appearance.paper_background_transparent", !State.PaperBackgroundTransparent);

    /// <summary>
    /// 设置全局待办纸/笔记纸背景不透明度（0.0 ~ 1.0）。
    /// </summary>
    private void SetPaperBackgroundOpacity(double opacity) =>
        SetSettingFromUi(
            "appearance.paper_background_opacity",
            PaperBackgroundOpacityLevels.Normalize(opacity));

    /// <summary>
    /// 刷新所有纸片窗口的背景透明外观及纸片管理页面状态。
    /// </summary>
    internal void RefreshPaperBackgroundTransparencySurfaces()
    {
        foreach (var window in _windows.Values.ToArray())
        {
            if (!window.IsClosed)
            {
                window.RefreshPaperBackgroundTransparency();
            }
        }

        RefreshPaperManagementPage();
    }

    /// <summary>
    /// 设置单张纸片的背景透明覆写；传 null 表示跟随全局设置。
    /// </summary>
    internal void SetPaperBackgroundTransparency(
        PaperData paper,
        bool? transparentOverride,
        double? opacityOverride)
    {
        ArgumentNullException.ThrowIfNull(paper);
        var normalizedOpacity = PaperBackgroundOpacityLevels.NormalizeOptional(opacityOverride);
        if (paper.BackgroundTransparentOverride == transparentOverride &&
            NullableDoubleEquals(paper.BackgroundOpacityOverride, normalizedOpacity))
        {
            return;
        }

        paper.BackgroundTransparentOverride = transparentOverride;
        paper.BackgroundOpacityOverride = normalizedOpacity;
        Trace.WriteLine(
            $"[PaperManagement] Transparency updated paper={paper.Id} " +
            $"transparent={transparentOverride?.ToString() ?? "global"} " +
            $"opacity={normalizedOpacity?.ToString("0.00") ?? "global"}");

        if (_windows.TryGetValue(paper.Id, out var window) && !window.IsClosed)
        {
            window.RefreshPaperBackgroundTransparency();
        }

        MarkDirty();
        RefreshPaperManagementPage();
    }

    /// <summary>
    /// 将单张纸片的背景透明设置恢复为跟随全局默认。
    /// </summary>
    internal void ResetPaperBackgroundTransparencyToGlobal(PaperData paper)
    {
        SetPaperBackgroundTransparency(paper, transparentOverride: null, opacityOverride: null);
    }

    /// <summary>
    /// 从纸片管理页面更新纸片名称，复用主流程清洗、刷新和持久化边界。
    /// </summary>
    internal bool RenamePaperFromManagement(PaperData paper, string newTitle)
    {
        ArgumentNullException.ThrowIfNull(paper);
        if (!State.Papers.Contains(paper))
        {
            return false;
        }

        var trimmed = (newTitle ?? string.Empty).Trim();
        // 与顶栏行内编辑一致：未修改内容时保留历史超长标题，避免被截断。
        if (string.Equals(trimmed, PaperTitleText(paper), StringComparison.Ordinal))
        {
            return false;
        }

        var cleaned = PaperTitles.CleanCustomTitle(trimmed, State.MaxTitleLength);
        if (string.Equals(paper.Title, cleaned, StringComparison.Ordinal))
        {
            return false;
        }

        UpdatePaperTitle(paper, trimmed);
        if (State.UseCapsuleMode && State.UseDeepCapsuleMode)
        {
            ArrangeDeepCapsules(animate: State.EnableAnimations);
        }

        Trace.WriteLine($"[PaperManagement] Renamed paper={paper.Id} title=\"{paper.Title}\"");
        RefreshPaperManagementPage();
        return true;
    }

    /// <summary>
    /// 将指定纸片移动到 State.Papers 中的目标索引，并同步托盘菜单与贴边胶囊队列顺序。
    /// </summary>
    internal bool ReorderPaper(string paperId, int targetIndex)
    {
        if (string.IsNullOrWhiteSpace(paperId) || State.Papers.Count <= 1)
        {
            return false;
        }

        // 避免与正在进行的贴边胶囊原生拖拽事务产生队列顺序竞争。
        if (_nativeEdgeQueueDrag != null)
        {
            Trace.WriteLine("[PaperManagement] Reorder ignored because an edge capsule queue drag is active.");
            return false;
        }

        var currentIndex = State.Papers.FindIndex(
            paper => string.Equals(paper.Id, paperId, StringComparison.Ordinal));
        if (currentIndex < 0)
        {
            return false;
        }

        var clampedTarget = Math.Clamp(targetIndex, 0, State.Papers.Count - 1);
        if (clampedTarget == currentIndex)
        {
            return false;
        }

        var moved = State.Papers[currentIndex];
        State.Papers.RemoveAt(currentIndex);
        State.Papers.Insert(clampedTarget, moved);

        Trace.WriteLine(
            $"[PaperManagement] Reordered paper={paperId} from={currentIndex} to={clampedTarget}");

        if (State.UseCapsuleMode && State.UseDeepCapsuleMode)
        {
            ArrangeDeepCapsules(animate: State.EnableAnimations);
        }

        RefreshTrayMenu();
        MarkDirty();
        RefreshPaperManagementPage();
        return true;
    }

    /// <summary>
    /// 按相对偏移量前移或后移指定纸片（delta 为 -1 表示上移，+1 表示下移）。
    /// </summary>
    internal bool MovePaperByDelta(string paperId, int delta)
    {
        if (string.IsNullOrWhiteSpace(paperId) || delta == 0)
        {
            return false;
        }

        var currentIndex = State.Papers.FindIndex(
            paper => string.Equals(paper.Id, paperId, StringComparison.Ordinal));
        if (currentIndex < 0)
        {
            return false;
        }

        return ReorderPaper(paperId, currentIndex + delta);
    }

    /// <summary>
    /// 若设置窗口当前已打开，则刷新「纸片管理」页面的实时区域。
    /// </summary>
    internal void RefreshPaperManagementPage()
    {
        if (_settingsWindow is not { IsVisible: true } || _settingsPage != SettingsPage.Papers)
        {
            return;
        }

        CancelPaperManagerRenameOnPointer(null);
        RefreshSettingsRegions("papers.list");
    }

    private static bool NullableDoubleEquals(double? left, double? right)
    {
        if (!left.HasValue && !right.HasValue)
        {
            return true;
        }

        return left.HasValue && right.HasValue && Math.Abs(left.Value - right.Value) < 0.0001;
    }
}

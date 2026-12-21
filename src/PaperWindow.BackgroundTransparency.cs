using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PaperTodo;

public sealed partial class PaperWindow
{
    /// <summary>
    /// 解析当前纸片生效的背景透明设置（已合并全局默认与单纸片覆写）。
    /// </summary>
    internal (bool Enabled, double Opacity) ResolvePaperBackgroundTransparency()
    {
        return PaperBackgroundOpacityLevels.ResolveEffective(_controller.State, _paper);
    }

    /// <summary>
    /// 判断当前纸片是否请求启用背景透明（不受当前折叠或过渡态限制）。
    /// </summary>
    private bool IsBackgroundTransparencyRequested()
    {
        return ResolvePaperBackgroundTransparency().Enabled;
    }

    /// <summary>
    /// 仅在展开态且未处于形态过渡动画时应用透明纸面；折叠胶囊与过渡动画维持原有外观。
    /// </summary>
    internal bool IsExpandedPaperBackgroundTransparent =>
        !_paper.IsCollapsed &&
        !IsPaperFormTransitioning &&
        IsBackgroundTransparencyRequested();

    /// <summary>
    /// 获取当前展开纸片生效的背景不透明度；未启用背景透明时返回 1.0。
    /// </summary>
    private double EffectiveExpandedPaperBackgroundOpacity()
    {
        if (!IsExpandedPaperBackgroundTransparent)
        {
            return PaperBackgroundOpacityLevels.Maximum;
        }

        return ResolvePaperBackgroundTransparency().Opacity;
    }

    /// <summary>
    /// 计算当前纸片壳体背景画刷。透明模式下保留 1/255 最小 Alpha，防止空白区鼠标点击穿透。
    /// </summary>
    private Brush ResolvePaperSurfaceBrush()
    {
        if (IsExpandedPaperBackgroundTransparent)
        {
            return Theme.PaperSurfaceBrushWithAlpha(EffectiveExpandedPaperBackgroundOpacity(), minimumAlpha: 1);
        }

        return IsNativeMicaEffective
            ? NativeMicaBackdrop.GetActiveSurfaceBrush(PaperSkins.NativeBackdrop(Theme.Skin), Theme.IsDark)
            : PaperBrush;
    }

    /// <summary>
    /// 计算当前纸片壳体外轮廓描边画刷；透明背景下随背景不透明度柔化，0% 时隐去边框。
    /// </summary>
    private Brush ResolvePaperChromeBorderBrush()
    {
        if (!IsExpandedPaperBackgroundTransparent)
        {
            return PaperBorderBrush;
        }

        return Theme.ScaleBrushAlpha(PaperBorderBrush, EffectiveExpandedPaperBackgroundOpacity());
    }

    /// <summary>
    /// 计算当前纸片顶栏背景画刷；透明背景下使用半透明底纹并按背景不透明度缩放，文字与图标保持清晰。
    /// </summary>
    private Brush ResolveEffectiveTitleBarBrush()
    {
        if (!IsExpandedPaperBackgroundTransparent)
        {
            return TitleBarBrush;
        }

        var baseTitleBrush = Theme.TitleBarBrush(opaque: false);
        return Theme.ScaleBrushAlpha(baseTitleBrush, EffectiveExpandedPaperBackgroundOpacity());
    }

    /// <summary>
    /// 计算当前纸片顶栏底部分割线画刷；透明背景下随背景不透明度同步淡化。
    /// </summary>
    private Brush ResolveEffectiveTitleBarDividerBrush()
    {
        if (!IsExpandedPaperBackgroundTransparent)
        {
            return TitleBarDividerBrush;
        }

        return Theme.ScaleBrushAlpha(TitleBarDividerBrush, EffectiveExpandedPaperBackgroundOpacity());
    }

    /// <summary>
    /// 将当前背景透明状态同步到资源字典、SkinBorder 渲染开关、阴影和自定义背景图。
    /// </summary>
    internal void RefreshPaperBackgroundTransparency()
    {
        if (IsClosed)
        {
            return;
        }

        SyncPaperBackgroundTransparencyResources();

        if (_paperChrome is SkinBorder skin)
        {
            skin.UseTransparentPaperSurface = IsExpandedPaperBackgroundTransparent;
            skin.RefreshSkin();
        }

        RefreshNativeMica(force: true);
        SyncPaperBackgroundTransparencyResources();
        if (_paperChrome != null && !IsNativeMicaEffective)
        {
            RestorePaperChromeThemeReferences();
        }

        ApplyPaperChromeShadowPresentation(
            _paper.IsCollapsed && _controller.State.UseCapsuleMode,
            _isSnappedPresentation && !_paper.IsCollapsed);
        RefreshPaperBackground();
        RefreshPaperContextMenus();
    }

    /// <summary>
    /// 更新资源字典中由纸片壳体与顶栏绑定的透明背景画刷，不影响右键菜单和勾选框所使用的实色资源。
    /// </summary>
    private void SyncPaperBackgroundTransparencyResources()
    {
        var transparent = IsExpandedPaperBackgroundTransparent;
        Resources["PaperSurfaceBrushKey"] = ResolvePaperSurfaceBrush();
        Resources["PaperChromeBorderBrushKey"] = ResolvePaperChromeBorderBrush();
        Resources["SkinTopBarMarginKey"] = HasMaterialHeader && !transparent ? new Thickness() : new Thickness(0, 0, 0, 1.5);
        Resources["SkinTopBarBorderKey"] = HasMaterialHeader && !transparent ? new Thickness() : new Thickness(0, 0, 0, 1);
        Resources["TitleBarBrushKey"] = ResolveEffectiveTitleBarBrush();
        Resources["TitleBarDividerBrushKey"] = ResolveEffectiveTitleBarDividerBrush();
        if (_paperChrome is SkinBorder skin)
        {
            skin.UseTransparentPaperSurface = transparent;
        }
    }

    /// <summary>
    /// 处理 NativeMicaBackdrop 回传的表面画刷：在自定义背景透明生效时保留透明纸面与柔化边框。
    /// </summary>
    private void ApplyNativeMicaSurfaceBrush(Brush nativeBrush)
    {
        if (IsExpandedPaperBackgroundTransparent)
        {
            Resources["PaperSurfaceBrushKey"] = ResolvePaperSurfaceBrush();
            var borderBrush = ResolvePaperChromeBorderBrush();
            Resources["PaperChromeBorderBrushKey"] = borderBrush;
            _paperChrome?.SetCurrentValue(Border.BorderBrushProperty, borderBrush);
            return;
        }

        Resources["PaperSurfaceBrushKey"] = nativeBrush;
        Resources["PaperChromeBorderBrushKey"] = PaperBorderBrush;
        if (!IsNativeMicaEffective && _paperChrome != null)
        {
            _paperChrome.SetCurrentValue(Border.BorderBrushProperty, PaperBorderBrush);
        }
    }
}

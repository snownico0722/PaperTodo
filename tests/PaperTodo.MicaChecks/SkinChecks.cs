using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PaperTodo;

internal static class SkinChecks
{
    internal static void Run(AppController controller)
    {
        var before = (controller.State.PaperSkin, controller.State.ColorScheme, controller.State.Theme,
            controller.State.EnableAnimations, controller.State.HideSurfaceOutline,
            controller.State.EnhanceCapsuleActiveOutline);
        try
        {
            controller.State.Theme = "light";
            controller.State.ColorScheme = ColorSchemes.Warm;
            controller.State.EnableAnimations = false;
            controller.State.HideSurfaceOutline = false;
            controller.State.EnhanceCapsuleActiveOutline = false;
            CheckAuxiliaryContent(controller);
            CheckEdgeFocusOpacity(controller);
            CheckLiveSwitch(controller);
            CheckRestoredEdgeResize(controller);
            if (!SystemParameters.HighContrast) CheckHiddenTitleWithoutOutline(controller);
        }
        finally
        {
            (controller.State.PaperSkin, controller.State.ColorScheme, controller.State.Theme,
                controller.State.EnableAnimations, controller.State.HideSurfaceOutline,
                controller.State.EnhanceCapsuleActiveOutline) = before;
            Theme.Invalidate();
        }
    }

    private static void CheckHiddenTitleWithoutOutline(AppController controller)
    {
        controller.State.PaperSkin = PaperSkins.Paper;
        controller.State.HideSurfaceOutline = true;
        var chrome = new SkinBorder
        {
            Width = 80, Height = 60, CornerRadius = new CornerRadius(6),
            Background = Brushes.White, BorderBrush = Brushes.Black, BorderThickness = new Thickness(3)
        };
        chrome.SetHeaderExtent(20);
        chrome.SetHeaderOpacity(0, 0);
        var hidden = Pixels(Render(chrome, 1));
        var title = (10 * 80 + 40) * 4;
        var topEdge = (21 * 80 + 40) * 4;
        Program.Assert(hidden[title + 3] == 0 && hidden[topEdge] == 255,
            "hidden title is transparent and the shortened paper has no outline");
        Program.Assert(VisualTreeHelper.HitTest(chrome, new Point(40, 10)) == null,
            "hidden title leaves the area behind it available for input");

        controller.State.HideSurfaceOutline = false;
        chrome.RefreshSkin();
        var outlined = Pixels(Render(chrome, 1));
        Program.Assert(outlined[title + 3] == 0 && outlined[topEdge + 3] == 255 && outlined[topEdge] == 0,
            "showing the outline while inactive paints the shortened paper's edge");

        controller.State.HideSurfaceOutline = true;
        chrome.RefreshSkin();
        chrome.SetHeaderOpacity(1, 0);
        var restored = Pixels(Render(chrome, 1));
        Program.Assert(restored[title] == 255 && VisualTreeHelper.HitTest(chrome, new Point(40, 10)) != null,
            "restored title is painted and receives input again");
    }

    private static void CheckAuxiliaryContent(AppController controller)
    {
        // One native recipe and one locally painted skin exercise the two rendering paths.
        foreach (var skin in new[] { PaperSkins.Acrylic, PaperSkins.Pixel })
        foreach (var capsule in new[] { false, true })
        {
            controller.State.PaperSkin = skin;
            Theme.Invalidate();
            var surface = new SkinBorder
            {
                Width = 240, Height = 80, IsCapsule = capsule, IsMenu = !capsule,
                CornerRadius = new CornerRadius(12), Background = Theme.PaperBrush,
                Child = new Border { Width = 12, Height = 12, Background = Brushes.Lime,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center }
            };
            var pixels = Pixels(Render(surface, 1));
            var center = (40 * 240 + 120) * 4;
            Program.Assert(pixels[center + 1] == 255 && pixels[center + 3] == 255,
                $"{skin}: auxiliary material preserves opaque foreground content");
            Program.Assert(VisualTreeHelper.HitTest(surface, new Point(120, 40)) != null,
                $"{skin}: auxiliary content remains interactive");
        }
    }

    private static void CheckEdgeFocusOpacity(AppController controller)
    {
        var thickness = EdgeCapsuleLayout.OutlineThickness;
        var outline = new SkinBorder
        {
            Width = 64, Height = 32, IsCapsule = true, IsOutline = true,
            CornerRadius = new CornerRadius(0, 12, 12, 0),
            BorderThickness = new Thickness(0, thickness, thickness, thickness)
        };
        Program.Assert(!new AppState().EnhanceCapsuleActiveOutline, "capsule outline enhancement defaults off");
        foreach (var (theme, rimOpacity) in new[] { ("dark", 0.60), ("light", 0.70) })
        {
            controller.State.Theme = theme;
            Theme.Invalidate();
            outline.RefreshSkin();
            outline.BorderBrush = Theme.EdgeCapsuleFocusBrush;
            int TopAlpha(byte[] pixels, int y) => pixels[(y * 64 + 32) * 4 + 3];

            controller.State.EnhanceCapsuleActiveOutline = false;
            outline.InvalidateVisual();
            var standard = Pixels(Render(outline, 1));
            Program.Assert(TopAlpha(standard, 0) == 255 && TopAlpha(standard, 1) == 255 &&
                           TopAlpha(standard, 2) == 0,
                $"{theme}: disabling enhancement keeps the original 2 DIP active outline");

            controller.State.EnhanceCapsuleActiveOutline = true;
            outline.InvalidateVisual();
            var enhanced = Pixels(Render(outline, 1));
            var rimAlpha = SystemParameters.HighContrast ? 255 : Math.Round(rimOpacity * 255);
            Program.Assert(Math.Abs(TopAlpha(enhanced, 0) - rimAlpha) <= 1 &&
                           TopAlpha(enhanced, 1) == 255 && TopAlpha(enhanced, 2) == 255,
                $"{theme}: enabling enhancement adds a translucent outer rim to the same 2 DIP focus stroke");
        }
        controller.State.EnhanceCapsuleActiveOutline = false;
    }

    private static void CheckLiveSwitch(AppController controller)
    {
        var paper = new PaperData { Type = PaperTypes.Note, Title = "材质切换 · 同一张纸", Content = "# 今日待办\n\n换肤与缩放保留 **正文**。", Width = 360, Height = 320, X = 40, Y = 40 };
        controller.State.Papers.Add(paper);
        var window = new PaperWindow(paper, controller);
        try
        {
            window.Show(); Program.Pump();
            var handle = new WindowInteropHelper(window).Handle;
            var noteProperty = typeof(PaperWindow).GetProperty("_noteBox", Program.Private)!;
            var editor = noteProperty.GetValue(window);
            Program.Assert(editor != null, "real note editor mounted");
            foreach (var skin in new[] { PaperSkins.Paper, PaperSkins.Mica, PaperSkins.Aero, PaperSkins.Pixel })
            {
                controller.State.PaperSkin = skin;
                Theme.Invalidate(); window.UpdateTheme(); Program.Pump();
                CheckResizeHitTests(window, $"native {skin}");
                if (skin == PaperSkins.Mica)
                    DragFromPaperCorner(window, "native Mica after skin change");
                Program.Assert(ReferenceEquals(editor, noteProperty.GetValue(window)) && new WindowInteropHelper(window).Handle == handle, "actual editor and HWND preserved");
                window.SetCollapsedState(true, animate: false, saveGeometry: false); Program.Pump();
                Program.Assert(!window.IsNativeMicaEffective, "capsule remains on the solid path");
                if (skin == PaperSkins.Mica)
                    CheckCollapsedCapsuleThemeRefresh(window, paper, controller);
                window.SetCollapsedState(false, animate: false, saveGeometry: false); Program.Pump();
            }
        }
        finally { window.CloseForReal(); controller.State.Papers.Remove(paper); }
    }

    private static void CheckCollapsedCapsuleThemeRefresh(
        PaperWindow window,
        PaperData paper,
        AppController controller)
    {
        static Color SolidColor(Brush? brush) => ((SolidColorBrush)brush!).Color;

        static IEnumerable<TextBlock> VisibleTextBlocks(DependencyObject root)
        {
            if (root is UIElement element && element.Visibility != Visibility.Visible)
                yield break;
            if (root is TextBlock textBlock)
                yield return textBlock;
            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                foreach (var child in VisibleTextBlocks(VisualTreeHelper.GetChild(root, i)))
                    yield return child;
            }
        }

        var expectedTitle = controller.PaperCapsuleTitle(paper);
        var originalTheme = controller.State.Theme;
        var movedCursor = GetCursorPos(out var priorCursor);
        try
        {
            if (movedCursor &&
                GetWindowRect(new WindowInteropHelper(window).Handle, out var rect) &&
                priorCursor.X >= rect.Left && priorCursor.X <= rect.Right &&
                priorCursor.Y >= rect.Top && priorCursor.Y <= rect.Bottom)
            {
                _ = SetCursorPos(rect.Right + 20, rect.Bottom + 20);
                Program.Pump();
            }
            else
            {
                movedCursor = false;
            }

            var lightWeak = SolidColor(Theme.WeakTextBrush);
            var capsuleTexts = VisibleTextBlocks(window).ToList();
            var foundLabel = capsuleTexts.SingleOrDefault(t => t.Text == expectedTitle);
            var foundClose = capsuleTexts.SingleOrDefault(t => t.Text == "×");
            Program.Assert(foundLabel != null && foundClose != null,
                "collapsed capsule exposes visible title and close glyph text blocks");
            var labelText = foundLabel!;
            var closeText = foundClose!;
            Program.Assert(SolidColor(labelText.Foreground) == lightWeak &&
                           SolidColor(closeText.Foreground) == lightWeak,
                "collapsed capsule starts with light theme weak text brushes");

            controller.State.Theme = "dark";
            Theme.Invalidate();
            window.UpdateTheme();
            Program.Pump();
            var darkWeak = SolidColor(Theme.WeakTextBrush);
            if (!SystemParameters.HighContrast)
            {
                Program.Assert(darkWeak != lightWeak, "Mica dark and light weak text colors must differ");
            }
            Program.Assert(SolidColor(labelText.Foreground) == darkWeak &&
                           SolidColor(closeText.Foreground) == darkWeak,
                "collapsed capsule label and close glyph refresh brushes when switching to dark theme");

            controller.State.Theme = "light";
            Theme.Invalidate();
            window.UpdateTheme();
            Program.Pump();
            Program.Assert(SolidColor(labelText.Foreground) == lightWeak &&
                           SolidColor(closeText.Foreground) == lightWeak,
                "collapsed capsule label and close glyph refresh brushes when switching back to light theme");
        }
        finally
        {
            if (movedCursor)
            {
                _ = SetCursorPos(priorCursor.X, priorCursor.Y);
            }
            controller.State.Theme = originalTheme;
            Theme.Invalidate();
            window.UpdateTheme();
            Program.Pump();
        }
    }

    private static void CheckRestoredEdgeResize(AppController controller)
    {
        var state = controller.State;
        var original = (state.PaperSkin, state.UseDeepCapsuleMode,
            state.RememberDeepCapsuleExpandedPosition, state.ShowDeepCapsuleWhileExpanded);
        var paper = new PaperData
        {
            Type = PaperTypes.Todo, IsVisible = true, IsCollapsed = true,
            X = 50, Y = 50, Width = 280, Height = 240, CapsuleSide = DeepCapsuleSides.Right,
            DeepCapsuleExpandedSide = DeepCapsuleSides.Right, DeepCapsuleExpandedDpiScale = 1.25,
            DeepCapsuleExpandedX = 80, DeepCapsuleExpandedY = 80,
            DeepCapsuleExpandedWidth = 360, DeepCapsuleExpandedHeight = 320
        };
        try
        {
            state.PaperSkin = PaperSkins.Mica;
            state.UseDeepCapsuleMode = true;
            state.RememberDeepCapsuleExpandedPosition = true;
            state.ShowDeepCapsuleWhileExpanded = true;
            Theme.Invalidate();
            state.Papers.Add(paper);
            controller.ShowPaper(paper, activate: false);
            Program.Pump();
            var window = Application.Current.Windows.OfType<PaperWindow>().Single(w => w.PaperId == paper.Id);
            Program.Assert(window.IsDeepCapsuleSlotVisible && new WindowInteropHelper(window).Handle == IntPtr.Zero,
                "restored capsule must start with its paper HWND still uncreated");
            window.ExpandForProgrammaticOpen();
            Program.Pump();
            Program.Assert(Math.Abs(window.ActualWidth - 360) <= 1 && Math.Abs(window.ActualHeight - 320) <= 1,
                "first expansion must restore the saved paper size");
            DragFromPaperCorner(window, "first Mica expansion with remembered geometry");
            Program.Assert(paper.DeepCapsuleExpandedWidth > 360 && paper.DeepCapsuleExpandedHeight > 320 &&
                paper.Width == 280 && paper.Height == 240, "resize updates the remembered expanded size independently");
        }
        finally
        {
            controller.DeletePaper(paper);
            (state.PaperSkin, state.UseDeepCapsuleMode,
                state.RememberDeepCapsuleExpandedPosition, state.ShowDeepCapsuleWhileExpanded) = original;
            Theme.Invalidate();
        }
    }

    internal static void CheckLayeredResize(AppController controller)
    {
        var previousSkin = controller.State.PaperSkin;
        var window = new PaperWindow(new PaperData
        {
            Type = PaperTypes.Note, Width = 360, Height = 320, X = 60, Y = 60
        }, controller);
        try
        {
            Program.Assert(window.AllowsTransparency, "layered resize check requires a layered paper");
            // Edge capsule expansion positions this HWND before its first Show.
            Program.Assert(WindowNative.TrySetWindowDeviceBounds(window, new DeviceScreenRect(60, 60, 420, 380)),
                "position the hidden paper before showing it");
            window.Show(); Program.Pump();
            foreach (var skin in new[] { PaperSkins.Paper, PaperSkins.Aero })
            {
                controller.State.PaperSkin = skin;
                Theme.Invalidate();
                window.UpdateTheme();
                Program.Pump();
                CheckResizeHitTests(window, $"layered {skin}");
                DragFromPaperCorner(window, $"layered {skin} after skin change",
                    useShadowGutter: skin == PaperSkins.Paper);
            }
        }
        finally
        {
            window.CloseForReal();
            controller.State.PaperSkin = previousSkin;
            Theme.Invalidate();
        }
    }

    private static void CheckResizeHitTests(PaperWindow window, string scenario)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        Program.Assert(window.ResizeMode == ResizeMode.CanResize,
            $"{scenario}: expanded paper must allow resizing");
        Program.Assert(GetWindowRect(hwnd, out var rect), $"{scenario}: HWND rectangle");

        var chrome = (PaperChromeBorder)typeof(PaperWindow)
            .GetField("_paperChrome", Program.Private)!.GetValue(window)!;
        var dpi = VisualTreeHelper.GetDpi(window);
        var leftInset = (int)Math.Round((chrome.Margin.Left + 2) * dpi.DpiScaleX);
        var rightInset = (int)Math.Round((chrome.Margin.Right + 2) * dpi.DpiScaleX);
        var topInset = (int)Math.Round((chrome.Margin.Top + 2) * dpi.DpiScaleY);
        var bottomInset = (int)Math.Round((chrome.Margin.Bottom + 2) * dpi.DpiScaleY);
        var centerX = (rect.Left + rect.Right) / 2;
        var centerY = (rect.Top + rect.Bottom) / 2;
        Program.Assert(ResizeHit(hwnd, rect.Left + leftInset, centerY) == 10,
            $"{scenario}: painted left edge must resize");
        Program.Assert(ResizeHit(hwnd, rect.Right - rightInset, centerY) == 11,
            $"{scenario}: painted right edge must resize");
        Program.Assert(ResizeHit(hwnd, centerX, rect.Bottom - bottomInset) == 15,
            $"{scenario}: painted bottom edge must resize");
        int CornerX(bool left, double inset) => left
            ? rect.Left + (int)Math.Floor((chrome.Margin.Left + inset) * dpi.DpiScaleX)
            : rect.Right - (int)Math.Round((chrome.Margin.Right + inset) * dpi.DpiScaleX);
        int CornerY(bool top, double inset) => top
            ? rect.Top + (int)Math.Floor((chrome.Margin.Top + inset) * dpi.DpiScaleY)
            : rect.Bottom - (int)Math.Round((chrome.Margin.Bottom + inset) * dpi.DpiScaleY);
        foreach (var left in new[] { true, false })
        {
            Program.Assert(ResizeHit(hwnd, CornerX(left, 8), CornerY(false, 8)) == (left ? 16 : 17),
                $"{scenario}: both lower corners allow diagonal resizing 8 DIPs inside the paper");
            if (chrome.HeaderOpacity != 0)
                Program.Assert(ResizeHit(hwnd, CornerX(left, 6), CornerY(true, 6)) == (left ? 13 : 14),
                    $"{scenario}: both upper corners allow diagonal resizing 6 DIPs inside the paper");
        }
        Program.Assert(ResizeHit(hwnd, centerX, CornerY(false, 8)) == 1,
            $"{scenario}: the wider corner does not extend along the bottom edge");
        // Ensure body content near the corner still receives normal clicks.
        Program.Assert(ResizeHit(hwnd, rect.Right - rightInset - 15, rect.Bottom - bottomInset - 15) == 1,
            $"{scenario}: body beside resize edge remains interactive");
        if (chrome.HeaderOpacity != 0)
            Program.Assert(ResizeHit(hwnd, centerX, rect.Top + topInset) == 12,
                $"{scenario}: painted top edge must resize");
    }

    private static void DragFromPaperCorner(
        PaperWindow window, string scenario, bool useShadowGutter = false)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        Program.Assert(GetWindowRect(hwnd, out var before), $"{scenario}: original bounds");
        var chrome = (PaperChromeBorder)typeof(PaperWindow)
            .GetField("_paperChrome", Program.Private)!.GetValue(window)!;
        var dpi = VisualTreeHelper.GetDpi(window);
        var origin = new NativePoint(
            before.Right - (int)Math.Round((chrome.Margin.Right + (useShadowGutter ? -2 : 8)) * dpi.DpiScaleX),
            before.Bottom - (int)Math.Round((chrome.Margin.Bottom + (useShadowGutter ? -2 : 8)) * dpi.DpiScaleY));
        Program.Assert(ResizeHit(hwnd, origin.X, origin.Y) == 17,
            $"{scenario}: bottom-right painted edge enables diagonal resize");
        Program.Assert(GetCursorPos(out var priorCursor), $"{scenario}: original cursor");
        window.Activate();
        Program.Pump();
        if (useShadowGutter)
        {
            var left = before.Left + before.Right - origin.X;
            var top = before.Top + before.Bottom - origin.Y;
            var middleX = (before.Left + before.Right) / 2;
            var middleY = (before.Top + before.Bottom) / 2;
            foreach (var point in new[]
            {
                new NativePoint(left, middleY), new NativePoint(origin.X, middleY),
                new NativePoint(middleX, top), new NativePoint(middleX, origin.Y),
                new NativePoint(left, top), new NativePoint(origin.X, top),
                new NativePoint(left, origin.Y), origin
            })
                Program.Assert(WindowFromPoint(point) == hwnd,
                    $"{scenario}: all four shadow edges and corners must receive native input ({point.X},{point.Y})");
        }
        var nativeTarget = WindowFromPoint(origin);
        Program.Assert(nativeTarget == hwnd,
            $"{scenario}: painted edge must receive native input " +
            $"(target={nativeTarget}, paper={hwnd}, point={origin.X},{origin.Y})");

        try
        {
            // Win32 enters a modal sizing loop on mouse-down; inject the entire
            // press/move/release from another thread while WPF continues pumping.
            var drag = Task.Run(() =>
            {
                if (!SetCursorPos(origin.X, origin.Y)) throw new InvalidOperationException("Move to resize edge failed");
                Thread.Sleep(80);
                try
                {
                    MouseEvent(0x0002, 0, 0, 0, UIntPtr.Zero); // LEFTDOWN
                    Thread.Sleep(100);
                    for (var step = 1; step <= 4; step++)
                    {
                        if (!SetCursorPos(origin.X + step * 18, origin.Y + step * 15))
                            throw new InvalidOperationException("Resize drag pointer move failed");
                        Thread.Sleep(55);
                    }
                }
                finally { MouseEvent(0x0004, 0, 0, 0, UIntPtr.Zero); } // LEFTUP
            });
            var elapsed = Stopwatch.StartNew();
            while (!drag.IsCompleted && elapsed.Elapsed < TimeSpan.FromSeconds(8))
                Program.Pump();
            Program.Assert(drag.IsCompleted, $"{scenario}: native resize gesture timed out");
            drag.GetAwaiter().GetResult();
            Program.Pump();
            Program.Assert(GetWindowRect(hwnd, out var after), $"{scenario}: final bounds");
            var oldW = before.Right - before.Left;
            var oldH = before.Bottom - before.Top;
            var newW = after.Right - after.Left;
            var newH = after.Bottom - after.Top;
            Program.Assert(newW >= oldW + 25 && newH >= oldH + 20,
                $"{scenario}: real mouse drag must increase BOTH dimensions " +
                $"({oldW}x{oldH} -> {newW}x{newH})");
        }
        finally
        {
            MouseEvent(0x0004, 0, 0, 0, UIntPtr.Zero);
            _ = SetCursorPos(priorCursor.X, priorCursor.Y);
            Program.Pump();
        }
    }

    private static int ResizeHit(IntPtr hwnd, int x, int y)
    {
        var packed = new IntPtr(unchecked((int)((uint)(ushort)x | ((uint)(ushort)y << 16))));
        return SendMessage(hwnd, 0x0084 /* WM_NCHITTEST */, IntPtr.Zero, packed).ToInt32();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X, Y;
        public NativePoint(int x, int y) => (X, Y) = (x, y);
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out WindowRect rect);
    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(NativePoint point);
    [DllImport("user32.dll", EntryPoint = "mouse_event")]
    private static extern void MouseEvent(uint flags, uint dx, uint dy, uint data, UIntPtr extraInfo);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    private static RenderTargetBitmap Render(FrameworkElement element, double scale)
    {
        if (element is not Window) { element.Measure(new Size(element.Width, element.Height)); element.Arrange(new Rect(0, 0, element.Width, element.Height)); }
        element.UpdateLayout();
        var image = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * scale), (int)Math.Ceiling(element.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        image.Render(element); return image;
    }
    private static byte[] Pixels(BitmapSource image)
    {
        var bytes = new byte[image.PixelWidth * image.PixelHeight * 4]; image.CopyPixels(bytes, image.PixelWidth * 4, 0); return bytes;
    }
}

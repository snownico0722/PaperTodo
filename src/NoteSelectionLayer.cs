using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using ICSharpCode.AvalonEdit.Utils;

namespace PaperTodo;

internal sealed class NoteSelectionLayer : UIElement
{
    private readonly TextArea _area;

    internal static void Install(TextArea area)
    {
        // AvalonEdit 6.3.1's Replace assigns an occupied WPF visual slot, which throws.
        // Insert directly below the built-in selection and remove that adjacent layer.
        var view = area.TextView;
        var layer = new NoteSelectionLayer(area);
        view.InsertLayer(layer, KnownLayer.Selection, LayerInsertionPosition.Below);
        view.Layers.RemoveAt(view.Layers.IndexOf(layer) + 1);
    }

    private NoteSelectionLayer(TextArea area)
    {
        _area = area;
        IsHitTestVisible = false;
        area.SelectionChanged += InvalidateSelection;
        area.TextView.VisualLinesChanged += InvalidateSelection;
        area.TextView.ScrollOffsetChanged += InvalidateSelection;
    }

    private void InvalidateSelection(object? sender, EventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        var view = _area.TextView;
        if (!view.VisualLinesValid) return;
        foreach (var renderer in view.BackgroundRenderers)
            if (renderer.Layer == KnownLayer.Selection) renderer.Draw(view, dc);

        var selection = _area.Selection;
        if (!selection.EnableVirtualSpace && selection.IsEmpty) return;

        var border = _area.SelectionBorder;
        var half = (border?.Thickness ?? 0) / 2;
        var inset = new Vector(half, half);
        var pixel = PixelSnapHelpers.GetPixelSize(view);
        var builder = new BackgroundGeometryBuilder { CornerRadius = _area.SelectionCornerRadius };
        foreach (var segment in selection.Segments)
        foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(view, segment, selection.EnableVirtualSpace))
        {
            if (rect.IsEmpty) continue;

            // Match AvalonEdit's pixel alignment before testing the width inside the stroke.
            var start = PixelSnapHelpers.Round(rect.TopLeft - inset, pixel) + inset;
            var end = PixelSnapHelpers.Round(rect.BottomRight + inset, pixel) - inset;
            if (end.X - start.X > builder.CornerRadius)
            {
                builder.AddRectangle(start.X, start.Y, end.X, end.Y);
                continue;
            }

            // A rounded path narrower than its radius joins opposite corners diagonally.
            // Break the contour here so adjacent text keeps its own rounded ends.
            builder.CloseFigure();
            var top = PixelSnapHelpers.Round(rect.TopLeft, pixel);
            var bottom = PixelSnapHelpers.Round(rect.BottomRight, pixel);
            dc.DrawRectangle(border?.Brush ?? _area.SelectionBrush, null,
                new Rect(top.X, top.Y, Math.Max(pixel.Width, bottom.X - top.X), bottom.Y - top.Y));
        }
        if (builder.CreateGeometry() is { } geometry)
            dc.DrawGeometry(_area.SelectionBrush, border, geometry);
    }
}

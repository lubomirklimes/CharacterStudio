using System.Globalization;

namespace CharacterStudio.App;

/// <summary>
/// Status bar context. Contextual information that used to sit over the artwork (tool hints as canvas tooltips, the comparison chip at the
/// top-left of the canvas, drag coordinates) is shown in compact groups of the existing bottom status bar instead, so nothing obstructs pixels:
/// the active tool and its settings, the selection and zoom; the canvas pixel under the pointer with its palette index, RGB, transparency
/// and owner layer; and the visible tab's result. Transient operation messages and errors keep their own field (ActivityText) and are never
/// overwritten by pointer movement. Pointer updates are cheap: they read the cached frame canvas and raise one notification only when the
/// hovered pixel (or the frame) changes.
/// </summary>
public sealed partial class CharacterEditorViewModel
{
    string cursorText = "", feedbackText = "";
    (int X, int Y)? cursorPixel;

    /// <summary>The hovered canvas pixel: coordinates, palette index, RGB or transparency, owner layer (and the reference value when there is one).</summary>
    public string CursorText => feedbackText.Length > 0 ? feedbackText : cursorText;
    public bool HasCursorText => CursorText.Length > 0;
    /// <summary>Active tool, brush size, palette index, selection and zoom (Edit workspace only).</summary>
    public string ToolStatusText
    {
        get
        {
            if (!editWorkspace) return "";
            var parts = new List<string> { ToolName(canvasTool) };
            if (UsesBrush) parts.Add($"{brushSize} px {(brushShape == Imaging.Repair.BrushShape.Round ? "round" : "square")}");
            if (UsesPalette && canvasTool != CanvasTool.Eyedropper) parts.Add(ActivePaletteText);
            if (IsColorSelectTool) parts.Add(ColorMatchOptions.First(o => o.Value == colorMatchMode).Label + (colorMatchMode == Imaging.Repair.ColorMatchMode.Similar ? $" ±{colorTolerance:0}" : ""));
            if (Selection is { } s) parts.Add("sel " + SelectionShortText + (s.IsRectangle ? "" : $" ({s.Count:N0} px)"));
            parts.Add(CanvasNavigation.Percent(Zoom));
            return string.Join(" · ", parts);
        }
    }
    public string ToolStatusToolTip => CanvasToolHint;
    public bool HasCanvasStatusText => editWorkspace && CanvasStatusText.Length > 0;

    static string ToolName(CanvasTool tool) => tool switch
    {
        CanvasTool.Rectangle => "Rectangle selection", CanvasTool.AddToMask => "Add to mask", CanvasTool.SubtractFromMask => "Subtract from mask",
        CanvasTool.RestoreBrush => "Restore brush", CanvasTool.CloneBrush => "Clone brush", CanvasTool.MoveLayer => "Move layer", CanvasTool.Pencil => "Pencil",
        CanvasTool.Brush => "Brush", CanvasTool.Eraser => "Eraser", CanvasTool.Eyedropper => "Eyedropper", CanvasTool.Fill => "Fill", CanvasTool.Line => "Line",
        CanvasTool.RectangleShape => "Rectangle", CanvasTool.FilledRectangle => "Filled rectangle", CanvasTool.TransformHandles => "Transform handles",
        CanvasTool.PlaceReference => "Place reference", CanvasTool.SelectColor => "Select by Color", CanvasTool.MagicWand => "Magic Wand", CanvasTool.Lasso => "Lasso", _ => tool.ToString(),
    };

    void InitializeCanvasStatus()
    {
        PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(EditMode) or nameof(EditTab) or nameof(BrushSize) or nameof(BrushShape) or nameof(Zoom) or nameof(ActivePaletteIndex) or nameof(ColorMatchMode) or nameof(ColorTolerance):
                    Changed(nameof(ToolStatusText)); Changed(nameof(ToolStatusToolTip)); if (e.PropertyName is nameof(EditMode)) { Changed(nameof(HasCanvasStatusText)); if (!editWorkspace) ClearCanvasCursor(); } break;
                case nameof(CanvasTool): Changed(nameof(ToolStatusToolTip)); break;
                case nameof(CanvasStatusText): Changed(nameof(HasCanvasStatusText)); break;
                case nameof(SelectedFrameIndex) or nameof(SelectedAnimationIndex) or nameof(CurrentImage) or nameof(FrameRows):
                    if (cursorPixel is { } p) { cursorPixel = null; UpdateCanvasCursor(p.X, p.Y); } break;
            }
        };
    }

    /// <summary>Pointer moved over the canvas (canvas pixel coordinates). Raises a notification only when the pixel changes.</summary>
    public void UpdateCanvasCursor(int x, int y)
    {
        if (cursorPixel == (x, y)) return;
        cursorPixel = (x, y); string text = DescribePixel(x, y);
        if (text == cursorText) return; cursorText = text; Changed(nameof(CursorText)); Changed(nameof(HasCursorText));
    }

    public void ClearCanvasCursor()
    {
        cursorPixel = null; if (cursorText.Length == 0 && feedbackText.Length == 0) return;
        cursorText = ""; feedbackText = ""; Changed(nameof(CursorText)); Changed(nameof(HasCursorText));
    }

    /// <summary>Live drag feedback (for example a layer's new position) shown in the cursor field instead of a tooltip over the artwork.</summary>
    public void ShowCanvasFeedback(string? text)
    {
        text ??= ""; if (text == feedbackText) return; feedbackText = text; Changed(nameof(CursorText)); Changed(nameof(HasCursorText));
    }

    /// <summary>"x, y · index N #RRGGBB · layer L" for the current frame (transparent pixels report the actual transparent index).</summary>
    public string DescribePixel(int x, int y)
    {
        if (FrameCanvasOf(selectedIndex, selectedFrame) is not { } canvas) return "";
        var r = canvas.Raster; if ((uint)x >= (uint)r.Width || (uint)y >= (uint)r.Height) return "";
        int i = y * r.Width + x; string at = string.Create(CultureInfo.InvariantCulture, $"{x}, {y}");
        string value = r.IsOpaque(i) ? $"index {r.IndexAt(i)} #{r.Rgb(i):X6}" : $"transparent (index {r.TransparentIndex})";
        string layer = canvas.Owner.Length == 0 ? canvas.HasOwnLayers ? "" : " · hold frame" : canvas.Owner[i] >= 0 ? $" · layer {canvas.Owner[i] + 1}" : "";
        string reference = "";
        if (IsCompareVisible && ReferenceCanvas() is { } refRaster && refRaster.Width == r.Width && refRaster.Height == r.Height)
            reference = refRaster.IsOpaque(i) ? refRaster.IsIndexed ? $" · ref {refRaster.IndexAt(i)}" : $" · ref #{refRaster.Rgb(i):X6}" : " · ref transparent";
        return $"{at} · {value}{layer}{reference}";
    }
}

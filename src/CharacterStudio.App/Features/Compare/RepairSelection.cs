using System.Globalization;
using System.Windows.Media.Imaging;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App;

/// <summary>Canvas tools of the Edit workspace. The first five are the comparison and repair tools; the order is kept for compatibility.</summary>
public enum CanvasTool
{
    Rectangle, AddToMask, SubtractFromMask, RestoreBrush, CloneBrush,
    MoveLayer, Pencil, Brush, Eraser, Eyedropper, Fill, Line, RectangleShape, FilledRectangle,
    TransformHandles, PlaceReference,
    /// <summary>Select by Color, Magic Wand and Lasso (selection only; never artwork).</summary>
    SelectColor, MagicWand, Lasso,
}

/// <summary>Handles of the rectangle selection: move inside, resize at the edges and corners.</summary>
public enum SelectionHandle { None, Move, Left, Right, Top, Bottom, TopLeft, TopRight, BottomLeft, BottomRight }

/// <summary>
/// The shared selection, always in character-canvas pixels. It persists while navigating frames and animations and while switching
/// editing tabs, so one region can be compared, measured, painted inside and repaired across many frames. A rectangle is the common case;
/// the mask brushes add or subtract pixels for regions a rectangle cannot represent.
///
/// Irregular masks and the handles: moving keeps the exact mask shape; resizing scales the mask shape (nearest neighbor) into the
/// new bounds, so its shape is never silently replaced by a rectangle.
/// </summary>
public sealed partial class CharacterEditorViewModel
{
    CanvasTool canvasTool = CanvasTool.MoveLayer;
    int brushSize = 5;
    BrushShape brushShape = BrushShape.Round;
    (int X, int Y, SelectionCombine Mode)? rectangleGesture;
    (int X, int Y)? lastBrushPoint;
    BitmapSource? selectionOverlay;
    BoundsRect gestureRectangle = BoundsRect.Empty;
    (SelectionHandle Handle, double X, double Y, CanvasMask Original)? selectionGesture;
    enum PointerGesture { None, Canvas, Selection, Transform, Reference }
    PointerGesture pointer;

    public static IReadOnlyList<ChoiceOption<CanvasTool>> CanvasToolOptions { get; } =
    [
        new(CanvasTool.Rectangle, "Rectangle"), new(CanvasTool.AddToMask, "Add to mask"), new(CanvasTool.SubtractFromMask, "Subtract from mask"),
        new(CanvasTool.RestoreBrush, "Restore brush"), new(CanvasTool.CloneBrush, "Clone brush"),
    ];
    public static IReadOnlyList<ChoiceOption<BrushShape>> BrushShapeOptions { get; } = [new(BrushShape.Round, "Round"), new(BrushShape.Square, "Square")];

    /// <summary>The active canvas tool. Choosing a tool of another tab opens that tab (see the tool activation policy).</summary>
    public CanvasTool CanvasTool
    {
        get => canvasTool;
        set
        {
            if (value == canvasTool) return;
            if (!ToolBelongs(editTab, value)) EditTab = OwnerTab(value) ?? EditTab.Compare;
            if (!ToolBelongs(editTab, value)) { Changed(); return; }
            SetCanvasToolCore(value);
        }
    }

    void SetCanvasToolCore(CanvasTool value)
    {
        if (value != canvasTool) CancelCanvasPointer();
        canvasTool = value; tabTools[editTab] = value;
        foreach (var name in new[] { nameof(CanvasTool), nameof(UsesBrush), nameof(UsesBrushShape), nameof(CanvasToolHint), nameof(IsCloneTool), nameof(UsesPalette), nameof(IsEyedropperTool),
            nameof(IsMoveLayerTool), nameof(CanvasCapturesInput), nameof(CanDirectEdit), nameof(DirectEditHint), nameof(ShowsBrushFootprint), nameof(IsSelectionTool), nameof(IsPlaceReferenceTool),
            nameof(IsColorSelectTool), nameof(IsNotColorSelectTool), nameof(IsMagicWandTool), nameof(UsesColorRule), nameof(ToolStatusText) }) Changed(name);
        foreach (var tool in Enum.GetValues<CanvasTool>()) Changed("Is" + tool + "Active");
    }

    /// <summary>The tool uses the shared brush size (mask brushes, repair brushes, paint brush and eraser).</summary>
    public bool UsesBrush => canvasTool is CanvasTool.AddToMask or CanvasTool.SubtractFromMask or CanvasTool.RestoreBrush or CanvasTool.CloneBrush or CanvasTool.Brush or CanvasTool.Eraser;
    public bool UsesBrushShape => UsesBrush;
    /// <summary>The canvas shows the brush footprint under the pointer.</summary>
    public bool ShowsBrushFootprint => UsesBrush || canvasTool == CanvasTool.Pencil;
    public bool IsCloneTool => canvasTool == CanvasTool.CloneBrush;
    public bool IsMoveLayerTool => canvasTool == CanvasTool.MoveLayer;
    public bool IsEyedropperTool => canvasTool == CanvasTool.Eyedropper;
    public bool IsSelectionTool => canvasTool is CanvasTool.Rectangle or CanvasTool.AddToMask or CanvasTool.SubtractFromMask or CanvasTool.SelectColor or CanvasTool.MagicWand or CanvasTool.Lasso;
    public bool IsPlaceReferenceTool => canvasTool == CanvasTool.PlaceReference;
    /// <summary>The tool writes the active palette index.</summary>
    public bool UsesPalette => canvasTool is CanvasTool.Pencil or CanvasTool.Brush or CanvasTool.Fill or CanvasTool.Line or CanvasTool.RectangleShape or CanvasTool.FilledRectangle or CanvasTool.Eyedropper;
    // Tool radio buttons bind to these (two-way: checking one selects the tool).
    public bool IsRectangleActive { get => canvasTool == CanvasTool.Rectangle; set { if (value) CanvasTool = CanvasTool.Rectangle; } }
    public bool IsAddToMaskActive { get => canvasTool == CanvasTool.AddToMask; set { if (value) CanvasTool = CanvasTool.AddToMask; } }
    public bool IsSubtractFromMaskActive { get => canvasTool == CanvasTool.SubtractFromMask; set { if (value) CanvasTool = CanvasTool.SubtractFromMask; } }
    public bool IsRestoreBrushActive { get => canvasTool == CanvasTool.RestoreBrush; set { if (value) CanvasTool = CanvasTool.RestoreBrush; } }
    public bool IsCloneBrushActive { get => canvasTool == CanvasTool.CloneBrush; set { if (value) CanvasTool = CanvasTool.CloneBrush; } }
    public bool IsMoveLayerActive { get => canvasTool == CanvasTool.MoveLayer; set { if (value) CanvasTool = CanvasTool.MoveLayer; } }
    public bool IsPencilActive { get => canvasTool == CanvasTool.Pencil; set { if (value) CanvasTool = CanvasTool.Pencil; } }
    public bool IsBrushActive { get => canvasTool == CanvasTool.Brush; set { if (value) CanvasTool = CanvasTool.Brush; } }
    public bool IsEraserActive { get => canvasTool == CanvasTool.Eraser; set { if (value) CanvasTool = CanvasTool.Eraser; } }
    public bool IsEyedropperActive { get => canvasTool == CanvasTool.Eyedropper; set { if (value) CanvasTool = CanvasTool.Eyedropper; } }
    public bool IsFillActive { get => canvasTool == CanvasTool.Fill; set { if (value) CanvasTool = CanvasTool.Fill; } }
    public bool IsLineActive { get => canvasTool == CanvasTool.Line; set { if (value) CanvasTool = CanvasTool.Line; } }
    public bool IsRectangleShapeActive { get => canvasTool == CanvasTool.RectangleShape; set { if (value) CanvasTool = CanvasTool.RectangleShape; } }
    public bool IsFilledRectangleActive { get => canvasTool == CanvasTool.FilledRectangle; set { if (value) CanvasTool = CanvasTool.FilledRectangle; } }
    public bool IsTransformHandlesActive { get => canvasTool == CanvasTool.TransformHandles; set { if (value) CanvasTool = CanvasTool.TransformHandles; } }
    public bool IsPlaceReferenceActive { get => canvasTool == CanvasTool.PlaceReference; set { if (value) CanvasTool = CanvasTool.PlaceReference; } }
    public bool IsSelectColorActive { get => canvasTool == CanvasTool.SelectColor; set { if (value) CanvasTool = CanvasTool.SelectColor; } }
    public bool IsMagicWandActive { get => canvasTool == CanvasTool.MagicWand; set { if (value) CanvasTool = CanvasTool.MagicWand; } }
    public bool IsLassoActive { get => canvasTool == CanvasTool.Lasso; set { if (value) CanvasTool = CanvasTool.Lasso; } }

    /// <summary>Brush diameter in source canvas pixels (1–128), independent of zoom. A tool setting: it never creates history.</summary>
    public int BrushSize { get => brushSize; set { if (Set(ref brushSize, Math.Clamp(value, 1, 128))) Changed(nameof(BrushSizeText)); } }
    public string BrushSizeText => $"{brushSize} px";
    public BrushShape BrushShape { get => brushShape; set { if (Set(ref brushShape, value)) Changed(nameof(IsSquareBrush)); } }
    public bool IsSquareBrush { get => brushShape == BrushShape.Square; set => BrushShape = value ? BrushShape.Square : BrushShape.Round; }
    /// <summary>[ and ]: brush size steps of 1 px below 10 px, then 10 % (at least 1 px).</summary>
    public void StepBrushSize(int direction) { int step = Math.Max(1, brushSize < 10 ? 1 : brushSize / 10); BrushSize = brushSize + Math.Sign(direction) * step; }
    /// <summary>The pencil always draws single pixels.</summary>
    int ActiveDiameter => canvasTool == CanvasTool.Pencil ? 1 : brushSize;
    BrushShape ActiveShape => canvasTool == CanvasTool.Pencil ? BrushShape.Square : brushShape;
    public (int Diameter, BrushShape Shape) BrushFootprint => (ActiveDiameter, ActiveShape);

    public string CanvasToolHint => canvasTool switch
    {
        CanvasTool.Rectangle => "Drag to select a rectangle; drag inside the selection to move it and its handles to resize it. Shift+drag adds, Alt+drag subtracts. Arrow keys move the selection (Shift: 10 px).",
        CanvasTool.AddToMask => "Paint to add pixels to the selection mask.",
        CanvasTool.SubtractFromMask => "Paint to remove pixels from the selection mask.",
        CanvasTool.RestoreBrush => "Paint to restore pixels from the reference at the same canvas position (inside the selection, when there is one). Each stroke is one Undo step.",
        CanvasTool.CloneBrush => "Alt+click sets the clone source. Then paint: pixels come from the source point's offset (inside the selection, when there is one).",
        CanvasTool.MoveLayer => "Drag a layer to move it. Arrow keys: 1 px (one grid step with Snap); Shift: 10 px. Esc cancels.",
        CanvasTool.Pencil => "Pencil (P): single pixels with the active palette index on the selected layer. Alt+click picks a color.",
        CanvasTool.Brush => "Brush (B): the brush footprint with the active palette index on the selected layer. [ and ] change the size. Alt+click picks a color.",
        CanvasTool.Eraser => "Eraser (E): writes the character's transparent index on the selected layer; layers behind show through.",
        CanvasTool.Eyedropper => "Eyedropper (I): click to pick the palette index (layer, composite or reference).",
        CanvasTool.Fill => "Fill (G): fills the connected area of the same index on the selected layer, inside the selection.",
        CanvasTool.Line => "Line (L): drag a 1-pixel line.",
        CanvasTool.RectangleShape => "Rectangle (U): drag a 1-pixel rectangle outline.",
        CanvasTool.FilledRectangle => "Filled rectangle (Shift+U): drag a filled rectangle.",
        CanvasTool.TransformHandles => "Drag the artwork to move it, a corner handle to scale it about the pivot, or the pivot to move it. Esc cancels.",
        CanvasTool.PlaceReference => "Drag the reference PNG to move it; drag a corner handle to resize it proportionally. Arrow keys: 1 px (Shift: 10 px).",
        CanvasTool.SelectColor => "Select by Color (W): click a pixel to select every pixel matching it inside the limit. Shift adds, Alt subtracts, Shift+Alt intersects. Artwork is not changed.",
        CanvasTool.MagicWand => "Magic Wand (Shift+W): click to select the connected pixels matching the clicked one. Shift adds, Alt subtracts, Shift+Alt intersects.",
        CanvasTool.Lasso => "Lasso (O): drag a freehand outline to select its inside. Shift adds, Alt subtracts, Shift+Alt intersects.",
        _ => "",
    };
    /// <summary>The selection mask, or null when nothing is selected.</summary>
    public CanvasMask? Selection => selection is { IsEmpty: false } ? selection : null;
    public bool HasSelection => Selection != null;
    public string SelectionText => Selection is not { } s ? "No selection"
        : $"{s.Bounds.Width}×{s.Bounds.Height} at {s.Bounds.Left},{s.Bounds.Top} · {s.Count:N0} px" + (s.IsRectangle ? "" : " · mask");
    /// <summary>Compact selection size for the strip ("112×120", "mask 96×40"); the full text is the tooltip.</summary>
    public string SelectionShortText => Selection is not { } s ? "None" : (s.IsRectangle ? "" : "mask ") + $"{s.Bounds.Width}×{s.Bounds.Height}";
    /// <summary>Translucent canvas-size picture of the selection (mask pixels tinted, rectangle outline drawn by the view).</summary>
    public BitmapSource? SelectionOverlay { get => selectionOverlay; private set => Set(ref selectionOverlay, value); }
    /// <summary>Rectangle being dragged, in canvas pixels (empty when no rectangle gesture is active).</summary>
    public BoundsRect GestureRectangle { get => gestureRectangle; private set => Set(ref gestureRectangle, value); }
    // Numeric selection bounds: editing one moves or resizes the selection like the handles.
    public int SelectionX { get => Selection?.Bounds.Left ?? 0; set => SetSelectionBounds(value, null, null, null); }
    public int SelectionY { get => Selection?.Bounds.Top ?? 0; set => SetSelectionBounds(null, value, null, null); }
    public int SelectionWidth { get => Selection?.Bounds.Width ?? 0; set => SetSelectionBounds(null, null, value, null); }
    public int SelectionHeight { get => Selection?.Bounds.Height ?? 0; set => SetSelectionBounds(null, null, null, value); }

    public RelayCommand SelectAllCommand { get; private set; } = null!;
    public RelayCommand ClearSelectionCommand { get; private set; } = null!;

    void InitializeRepairSelection()
    {
        SelectAllCommand = new(() => { var m = CanvasSize(); if (m == null) return; EnsureSelection().Select(new(0, 0, m.Value.Width, m.Value.Height)); SelectionChanged(); }, () => editWorkspace && CanCompare);
        ClearSelectionCommand = new(() => { selection?.Clear(); SelectionChanged(); }, () => HasSelection);
        PropertyChanged += (_, e) => { if (e.PropertyName is nameof(EditMode) or nameof(CanCompare)) { SelectAllCommand.Refresh(); ClearSelectionCommand.Refresh(); } };
    }

    (int Width, int Height)? CanvasSize() => CanvasSource is { } s ? (s.Width, s.Height) : null;

    CanvasMask EnsureSelection()
    {
        var size = CanvasSize() ?? throw new InvalidOperationException("Open a character first.");
        if (selection == null || selection.Width != size.Width || selection.Height != size.Height) selection = new(size.Width, size.Height);
        return selection;
    }

    /// <summary>Selects exactly this rectangle (canvas pixels), for example from numeric input.</summary>
    public void SelectRectangle(int x, int y, int width, int height)
    {
        if (CanvasSize() == null || width < 1 || height < 1) return;
        EnsureSelection().Select(new(x, y, x + width, y + height)); SelectionChanged();
    }

    /// <summary>Replaces the selection with a copy of <paramref name="mask"/> (same canvas size), for example a region preset.</summary>
    public bool SelectMask(CanvasMask mask)
    {
        if (CanvasSize() is not { } size || mask.Width != size.Width || mask.Height != size.Height) return false;
        EnsureSelection().Assign(mask); SelectionChanged(fromPreset: true); return true;
    }

    void SetSelectionBounds(int? x, int? y, int? width, int? height)
    {
        if (Selection is not { } s || CanvasSize() is not { } size) { Changed(nameof(SelectionX)); return; }
        var b = s.Bounds; int left = x ?? b.Left, top = y ?? b.Top, w = Math.Max(1, width ?? b.Width), h = Math.Max(1, height ?? b.Height);
        left = Math.Clamp(left, 0, size.Width - 1); top = Math.Clamp(top, 0, size.Height - 1); w = Math.Min(w, size.Width - left); h = Math.Min(h, size.Height - top);
        var target = new BoundsRect(left, top, left + w, top + h); if (target == b) return;
        if (s.IsRectangle) s.Select(target);
        else if (target.Width == b.Width && target.Height == b.Height) s.Offset(target.Left - b.Left, target.Top - b.Top);
        else s.Assign(s.Resized(target));
        SelectionChanged();
    }

    // ---- Pointer dispatch: the view reports canvas coordinates (sub-pixel) and a handle tolerance in canvas pixels. ----

    /// <summary>Starts a pointer gesture at canvas point (x, y). Handles (selection, transform, reference placement) are hit-tested
    /// within <paramref name="tolerance"/> canvas pixels so they stay a practical screen size at every zoom.</summary>
    public bool BeginCanvasPointer(double x, double y, bool shift, bool alt, double tolerance)
    {
        if (!editWorkspace) return false;
        if (canvasTool == CanvasTool.TransformHandles)
        { var h = HitTestTransform(x, y, tolerance); if (h != TransformHandle.None && BeginTransformGesture(h, x, y)) { pointer = PointerGesture.Transform; return true; } return false; }
        if (canvasTool == CanvasTool.PlaceReference)
        { var h = HitTestReference(x, y, tolerance); if (h != SelectionHandle.None && BeginReferenceGesture(h, x, y)) { pointer = PointerGesture.Reference; return true; } return false; }
        if (canvasTool == CanvasTool.Rectangle && !shift && !alt && HitTestSelection(x, y, tolerance) is var handle and not SelectionHandle.None && Selection is { } s)
        { selectionGesture = (handle, x, y, s.Clone()); pointer = PointerGesture.Selection; return true; }
        var (px, py) = Pixel(x, y);
        if (!BeginCanvasGesture(px, py, shift, alt)) return false;
        pointer = PointerGesture.Canvas; return true;
    }

    public void UpdateCanvasPointer(double x, double y)
    {
        switch (pointer)
        {
            case PointerGesture.Transform: UpdateTransformGesture(x, y); break;
            case PointerGesture.Reference: UpdateReferenceGesture(x, y); break;
            case PointerGesture.Selection: UpdateSelectionGesture(x, y); break;
            case PointerGesture.Canvas: var (px, py) = Pixel(x, y); UpdateCanvasGesture(px, py); break;
        }
    }

    public void EndCanvasPointer(double x, double y)
    {
        var gesture = pointer; pointer = PointerGesture.None;
        switch (gesture)
        {
            case PointerGesture.Transform: UpdateTransformGesture(x, y); EndTransformGesture(); break;
            case PointerGesture.Reference: UpdateReferenceGesture(x, y); EndReferenceGesture(); break;
            case PointerGesture.Selection: UpdateSelectionGesture(x, y); selectionGesture = null; SelectionChanged(); break;
            case PointerGesture.Canvas: var (px, py) = Pixel(x, y); EndCanvasGesture(px, py); break;
        }
    }

    /// <summary>Cancels the active pointer gesture, restoring what it changed (Esc, lost capture, tab or tool change).</summary>
    public void CancelCanvasPointer()
    {
        var gesture = pointer; pointer = PointerGesture.None;
        if (gesture == PointerGesture.Transform) CancelTransformGesture();
        if (gesture == PointerGesture.Reference) CancelReferenceGesture();
        if (selectionGesture is { } g) { selection?.Assign(g.Original); selectionGesture = null; SelectionChanged(); }
        CancelCanvasGesture();
    }

    public bool IsPointerActive => pointer != PointerGesture.None;

    (int X, int Y) Pixel(double x, double y)
    {
        var size = CanvasSize() ?? (1, 1);
        return (Math.Clamp((int)Math.Floor(x), 0, size.Width - 1), Math.Clamp((int)Math.Floor(y), 0, size.Height - 1));
    }

    /// <summary>The selection handle at canvas point (x, y): corners and edges within <paramref name="tolerance"/>, Move inside.</summary>
    public SelectionHandle HitTestSelection(double x, double y, double tolerance) => Selection is { } s ? HitTestBox(s.Bounds, x, y, tolerance, true) : SelectionHandle.None;

    internal static SelectionHandle HitTestBox(BoundsRect b, double x, double y, double tolerance, bool edges)
    {
        if (b.IsEmpty) return SelectionHandle.None;
        bool l = Math.Abs(x - b.Left) <= tolerance, r = Math.Abs(x - b.Right) <= tolerance, t = Math.Abs(y - b.Top) <= tolerance, bo = Math.Abs(y - b.Bottom) <= tolerance;
        bool inX = x >= b.Left - tolerance && x <= b.Right + tolerance, inY = y >= b.Top - tolerance && y <= b.Bottom + tolerance;
        if (l && t) return SelectionHandle.TopLeft; if (r && t) return SelectionHandle.TopRight; if (l && bo) return SelectionHandle.BottomLeft; if (r && bo) return SelectionHandle.BottomRight;
        if (edges && l && inY) return SelectionHandle.Left; if (edges && r && inY) return SelectionHandle.Right; if (edges && t && inX) return SelectionHandle.Top; if (edges && bo && inX) return SelectionHandle.Bottom;
        return x >= b.Left && x < b.Right && y >= b.Top && y < b.Bottom ? SelectionHandle.Move : SelectionHandle.None;
    }

    void UpdateSelectionGesture(double x, double y)
    {
        if (selectionGesture is not { } g || selection == null || CanvasSize() is not { } size) return;
        var b = g.Original.Bounds; int dx = (int)Math.Round(x - g.X), dy = (int)Math.Round(y - g.Y);
        if (g.Handle == SelectionHandle.Move)
        {
            // Moving clips the offset so the selection stays on the canvas.
            dx = Math.Clamp(dx, -b.Left, size.Width - b.Right); dy = Math.Clamp(dy, -b.Top, size.Height - b.Bottom);
            var moved = g.Original.Clone(); moved.Offset(dx, dy); selection.Assign(moved);
        }
        else
        {
            int left = b.Left, top = b.Top, right = b.Right, bottom = b.Bottom;
            if (g.Handle is SelectionHandle.Left or SelectionHandle.TopLeft or SelectionHandle.BottomLeft) left = Math.Clamp(b.Left + dx, 0, right - 1);
            if (g.Handle is SelectionHandle.Right or SelectionHandle.TopRight or SelectionHandle.BottomRight) right = Math.Clamp(b.Right + dx, left + 1, size.Width);
            if (g.Handle is SelectionHandle.Top or SelectionHandle.TopLeft or SelectionHandle.TopRight) top = Math.Clamp(b.Top + dy, 0, bottom - 1);
            if (g.Handle is SelectionHandle.Bottom or SelectionHandle.BottomLeft or SelectionHandle.BottomRight) bottom = Math.Clamp(b.Bottom + dy, top + 1, size.Height);
            var target = new BoundsRect(left, top, right, bottom);
            if (g.Original.IsRectangle) selection.Select(target); else selection.Assign(g.Original.Resized(target));
        }
        SelectionChanged(duringGesture: true);
    }

    /// <summary>Starts a canvas gesture at canvas pixel (x, y). Rectangle: <paramref name="add"/>/<paramref name="subtract"/> combine with the selection.</summary>
    public bool BeginCanvasGesture(int x, int y, bool add = false, bool subtract = false)
    {
        if (!editWorkspace || CanvasSize() == null) return false;
        switch (canvasTool)
        {
            case CanvasTool.Rectangle:
                rectangleGesture = (x, y, Combine(add, subtract)); GestureRectangle = Rect(x, y, x, y); return true;
            case CanvasTool.SelectColor or CanvasTool.MagicWand:
                SelectColorAt(x, y, Combine(add, subtract)); return false;
            case CanvasTool.Lasso:
                BeginLasso(x, y, Combine(add, subtract)); return true;
            case CanvasTool.AddToMask or CanvasTool.SubtractFromMask:
                EnsureSelection().Brush(x, y, brushSize, canvasTool == CanvasTool.AddToMask, brushShape); lastBrushPoint = (x, y); SelectionChanged(); return true;
            case CanvasTool.RestoreBrush or CanvasTool.CloneBrush:
                return BeginRepairStroke(x, y, subtract);
            case CanvasTool.MoveLayer or CanvasTool.TransformHandles or CanvasTool.PlaceReference:
                return false;
            default:
                return BeginBitmapGesture(x, y, subtract);
        }
    }

    public void UpdateCanvasGesture(int x, int y)
    {
        if (rectangleGesture is { } r) { GestureRectangle = Rect(r.X, r.Y, x, y); return; }
        if (lasso != null) { UpdateLasso(x, y); return; }
        if (lastBrushPoint is { } p && canvasTool is CanvasTool.AddToMask or CanvasTool.SubtractFromMask)
        { EnsureSelection().Stroke(p.X, p.Y, x, y, brushSize, canvasTool == CanvasTool.AddToMask, brushShape); lastBrushPoint = (x, y); SelectionChanged(); return; }
        if (canvasTool is CanvasTool.RestoreBrush or CanvasTool.CloneBrush) UpdateRepairStroke(x, y);
        else UpdateBitmapGesture(x, y);
    }

    public void EndCanvasGesture(int x, int y)
    {
        if (rectangleGesture is { } r)
        {
            rectangleGesture = null; var rect = Rect(r.X, r.Y, x, y); GestureRectangle = BoundsRect.Empty;
            var mask = EnsureSelection();
            if (r.Mode == SelectionCombine.Replace) mask.Select(rect);
            else if (r.Mode == SelectionCombine.Intersect) mask.Assign(mask.Intersect(CanvasMask.FromRectangle(mask.Width, mask.Height, rect)));
            else mask.SetRectangle(rect, r.Mode == SelectionCombine.Add);
            SelectionChanged(); return;
        }
        if (lasso != null) { EndLasso(x, y); return; }
        if (lastBrushPoint != null) { lastBrushPoint = null; return; }
        if (canvasTool is CanvasTool.RestoreBrush or CanvasTool.CloneBrush) EndRepairStroke(x, y);
        else EndBitmapGesture(x, y);
    }

    public void CancelCanvasGesture() { rectangleGesture = null; lastBrushPoint = null; GestureRectangle = BoundsRect.Empty; CancelRepairStroke(); CancelBitmapGesture(); CancelLasso(); }

    /// <summary>Selection modifiers: Shift adds, Alt subtracts, Shift+Alt intersects.</summary>
    static SelectionCombine Combine(bool add, bool subtract) => add && subtract ? SelectionCombine.Intersect : add ? SelectionCombine.Add : subtract ? SelectionCombine.Subtract : SelectionCombine.Replace;

    /// <summary>Moves the selection by whole canvas pixels.</summary>
    public bool NudgeSelection(int dx, int dy)
    {
        if (Selection is not { } s) return false;
        s.Offset(dx, dy); SelectionChanged(); return true;
    }

    static BoundsRect Rect(int x0, int y0, int x1, int y1) => new(Math.Min(x0, x1), Math.Min(y0, y1), Math.Max(x0, x1) + 1, Math.Max(y0, y1) + 1);

    void SelectionChanged(bool duringGesture = false, bool fromPreset = false)
    {
        Changed(nameof(Selection)); Changed(nameof(HasSelection)); Changed(nameof(SelectionText)); Changed(nameof(SelectionShortText));
        foreach (var name in new[] { nameof(SelectionX), nameof(SelectionY), nameof(SelectionWidth), nameof(SelectionHeight) }) Changed(name);
        SelectionOverlay = showSelectionOutline && selection is { IsEmpty: false } s && !s.IsRectangle ? MaskPicture(s) : null;
        Changed(nameof(ToolStatusText));
        if (duringGesture) return;
        ClearSelectionCommand?.Refresh(); InvalidateAnalysis();
        if (!fromPreset) SelectionEditedByUser();
        if (compareScope == CompareScope.Selection || transformUseSelection) { RefreshComparison(true); if (transformActive) TransformChanged(); }
        RefreshRepairCommands(); RefreshRegionPresetCommands();
    }

    static BitmapSource MaskPicture(CanvasMask mask)
    {
        var pixels = new byte[mask.Width * mask.Height * 4]; var b = mask.Bounds;
        for (int y = b.Top; y < b.Bottom; y++) for (int x = b.Left; x < b.Right; x++)
        {
            int i = y * mask.Width + x; if (!mask[i]) continue;
            bool edge = !mask.Contains(x - 1, y) || !mask.Contains(x + 1, y) || !mask.Contains(x, y - 1) || !mask.Contains(x, y + 1);
            int at = i * 4; pixels[at] = 0xE0; pixels[at + 1] = 0x8A; pixels[at + 2] = 0x1E; pixels[at + 3] = (byte)(edge ? 220 : 70); // BGRA blue
        }
        var source = BitmapSource.Create(mask.Width, mask.Height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, mask.Width * 4); source.Freeze(); return source;
    }

    public string FormatCanvasPoint(int x, int y) => string.Create(CultureInfo.InvariantCulture, $"{x}, {y}");
}

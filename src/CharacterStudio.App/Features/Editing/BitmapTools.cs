using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App;

/// <summary>One entry of the character palette in the palette selector (index-addressed, so duplicate colors stay distinct).</summary>
public sealed record PaletteEntry(int Index, Brush Swatch, bool IsTransparent, string ToolTip)
{
    public override string ToString() => IsTransparent ? $"Palette index {Index} (transparent)" : $"Palette index {Index}";
}

/// <summary>
/// Bitmap editing on the Character Preview canvas: Pencil, Brush, Eraser, Eyedropper, Flood Fill, Line, Rectangle and Filled
/// Rectangle. Every tool works in character-canvas pixels on the selected layer of the current frame, inside the selection when there is
/// one, with the active palette index (the Eraser writes the character's transparent index). A stroke or shape is previewed live (the
/// full composite, so erased pixels show the layers behind them) and committed ONCE through the repair path and
/// <see cref="ProjectDocument.ApplyCanvasEdit"/>: one Undo step, copy-on-write for shared images unless "Change shared image everywhere"
/// is on, the image grows when paint reaches outside it, and other layers and frames are never touched. Nothing is committed per pointer
/// move, and a cancelled stroke changes nothing.
/// </summary>
public sealed partial class CharacterEditorViewModel
{
    int activePaletteIndex = -1;
    SampleSource sampleSource = SampleSource.Composite;
    PaletteEntry[] paletteEntries = []; uint[]? paletteEntriesFor; byte paletteKeyFor;
    readonly List<int> recentIndices = [];
    // Live preview of an unfinished stroke or shape: the full composite in BGRA (dirty-rectangle updates).
    WriteableBitmap? paintPreview; byte[]? paintBuffer, paintBase;
    CanvasMask? paintMask; (int X, int Y)? paintLast, shapeStart; BoundsRect shapeBounds = BoundsRect.Empty;
    (int Animation, int Frame, int Layer, byte Index)? paintTarget;
    FrameCanvas? paintCanvas;

    public static IReadOnlyList<ChoiceOption<SampleSource>> SampleSourceOptions { get; } =
        [new(SampleSource.SelectedLayer, "Selected layer"), new(SampleSource.Composite, "Visible frame"), new(SampleSource.Reference, "Reference")];
    public SampleSource SampleSource { get => sampleSource; set => Set(ref sampleSource, value); }

    /// <summary>The palette index painted by Pencil, Brush, Fill and the shape tools (the actual index, never a color lookup).</summary>
    public int ActivePaletteIndex
    {
        get { EnsurePaletteEntries(); return activePaletteIndex; }
        set
        {
            EnsurePaletteEntries();
            if (CanvasSource is not { } c || value < 0 || value > 255 || value >= c.Palette.Count && value != c.TransparentIndex) { Changed(); return; }
            if (!Set(ref activePaletteIndex, value)) return;
            recentIndices.Remove(value); recentIndices.Insert(0, value); if (recentIndices.Count > 8) recentIndices.RemoveAt(8);
            Changed(nameof(ActivePaletteEntry)); Changed(nameof(RecentPaletteEntries)); Changed(nameof(ActivePaletteText));
        }
    }
    public PaletteEntry? ActivePaletteEntry => PaletteEntries.ElementAtOrDefault(ActivePaletteIndex);
    public string ActivePaletteText => ActivePaletteEntry is { } e ? (e.IsTransparent ? $"{e.Index} · transparent" : $"{e.Index} · #{RgbOf(e.Index):X6}") : "No palette";
    /// <summary>The full character palette (index order, duplicates kept, transparent index marked).</summary>
    public PaletteEntry[] PaletteEntries { get { EnsurePaletteEntries(); return paletteEntries; } }
    /// <summary>Recently chosen palette indices, most recent first.</summary>
    public PaletteEntry[] RecentPaletteEntries => recentIndices.Where(i => i < PaletteEntries.Length).Select(i => paletteEntries[i]).ToArray();
    /// <summary>The live stroke/shape preview, or null.</summary>
    public WriteableBitmap? PaintPreview => paintPreview;
    public bool IsPaintPreviewActive => paintPreview != null;
    /// <summary>Which layer the bitmap tools paint on, and whether its image is shared (copy-on-write) — for the Tools tab.</summary>
    public string PaintTargetText
    {
        get
        {
            if (document?.Project is not { } project || EditableFrame is not { } frame) return IsInspectionOnly ? "Read-only ACS" : "";
            if (PaintLayer(out string? why) is not int layer) return why ?? "";
            string id = frame.Layers[layer].ImageId; int uses = ProjectCanvasRenderer.ImageUses(project.Model)[id];
            return $"Layer {layer + 1}" + (uses > 1 ? $" · image shared {uses}× ({(modifySharedImages ? "every use changes" : "copied for this frame")})" : "");
        }
    }
    public bool PaintTargetIsShared => document?.Project is { } p && EditableFrame is { } f && PaintLayer(out _) is int l && ProjectCanvasRenderer.ImageUses(p.Model)[f.Layers[l].ImageId] > 1;

    int RgbOf(int index) => CanvasSource is { } c && index < c.Palette.Count ? (int)(c.Palette[index] & 0xFFFFFF) : 0;

    void EnsurePaletteEntries()
    {
        var source = canvasRenderer ?? (IFrameCanvasSource?)acsRenderer ?? CanvasSource; if (source == null) { if (paletteEntries.Length > 0) { paletteEntries = []; paletteEntriesFor = null; } return; }
        var palette = source.Palette.ToArray(); byte key = source.TransparentIndex;
        if (paletteEntriesFor != null && paletteKeyFor == key && paletteEntriesFor.AsSpan().SequenceEqual(palette)) return;
        paletteEntriesFor = palette; paletteKeyFor = key;
        int count = Math.Max(palette.Length, key + 1);
        paletteEntries = Enumerable.Range(0, count).Select(i =>
        {
            bool transparent = i == key; uint c = i < palette.Length ? palette[i] : 0;
            Brush swatch = transparent ? Brushes.Transparent : new SolidColorBrush(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c));
            swatch.Freeze();
            int duplicates = transparent ? 0 : palette.Count(p => (p & 0xFFFFFF) == (c & 0xFFFFFF)) - 1;
            return new PaletteEntry(i, swatch, transparent, transparent ? $"Index {i} · transparent (erases)" : $"Index {i} · #{c & 0xFFFFFF:X6} · RGB {c >> 16 & 255}, {c >> 8 & 255}, {c & 255}" + (duplicates > 0 ? $" · {duplicates} other index(es) have this color" : ""));
        }).ToArray();
        recentIndices.RemoveAll(i => i >= count);
        if (activePaletteIndex < 0 || activePaletteIndex >= count) activePaletteIndex = key == 0 && count > 1 ? 1 : 0;
        Changed(nameof(PaletteEntries)); Changed(nameof(ActivePaletteIndex)); Changed(nameof(ActivePaletteEntry)); Changed(nameof(RecentPaletteEntries)); Changed(nameof(ActivePaletteText));
    }

    void InitializeBitmapTools()
    {
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LoadedCharacter) or nameof(IsProject)) { paletteEntriesFor = null; EnsurePaletteEntries(); }
            if (e.PropertyName is nameof(SelectedFrameIndex) or nameof(SelectedAnimationIndex) or nameof(SelectedLayerIndex) or nameof(LayerRows) or nameof(ModifySharedImages) or nameof(LoadedCharacter))
            { if (paintTarget is { } t && (t.Animation != selectedIndex || t.Frame != selectedFrame)) CancelBitmapGesture(); Changed(nameof(PaintTargetText)); Changed(nameof(PaintTargetIsShared)); }
        };
    }

    /// <summary>The layer bitmap tools paint on: the selected layer, or the only layer. Ambiguous or impossible targets explain why.</summary>
    int? PaintLayer(out string? why)
    {
        why = null;
        if (EditableFrame is not { } frame) { why = "No editable frame"; return null; }
        if (FrameCanvasOf(selectedIndex, selectedFrame) is { HasOwnLayers: false } canvas)
        { why = canvas.SourceFrame >= 0 ? $"Frame {selectedFrame + 1} holds the pose of frame {canvas.SourceFrame + 1}; paint that frame." : $"Frame {selectedFrame + 1} has no image layers; add one in the Frame Editor."; return null; }
        if (frame.Layers.Count == 0) { why = $"Frame {selectedFrame + 1} has no image layers; add one in the Frame Editor."; return null; }
        if ((uint)selectedLayer < (uint)frame.Layers.Count) return selectedLayer;
        if (frame.Layers.Count == 1) return 0;
        why = "Select the layer to paint on (layer picker or Frame Editor)."; return null;
    }

    bool CanPaint(out string why)
    {
        why = "";
        if (IsInspectionOnly) { why = "Read-only ACS: decompile it to edit pixels."; return false; }
        if (!CanRepair) { why = transformActive ? "Apply or cancel the transform first." : "Bitmap tools need an editable frame with no pending drafts and no running operation."; return false; }
        if (PaintLayer(out var reason) == null) { why = reason ?? ""; return false; }
        return true;
    }

    /// <summary>Starts a bitmap tool gesture at canvas pixel (x, y). Alt+click with a painting tool samples the visible frame.</summary>
    bool BeginBitmapGesture(int x, int y, bool alt)
    {
        if (canvasTool == CanvasTool.Eyedropper || alt && UsesPalette) { SampleAt(x, y, canvasTool == CanvasTool.Eyedropper ? sampleSource : SampleSource.Composite); return false; }
        if (!CanPaint(out var why)) { StructureStatus = why; return false; }
        CancelRepairPreview();
        int layer = PaintLayer(out _)!.Value; byte key = CanvasSource!.TransparentIndex;
        byte index = canvasTool == CanvasTool.Eraser ? key : (byte)ActivePaletteIndex;
        if (canvasTool != CanvasTool.Eraser && index != key && index >= CanvasSource.Palette.Count) { StructureStatus = "Choose a palette index first."; return false; }
        paintTarget = (selectedIndex, selectedFrame, layer, index);
        if (canvasTool == CanvasTool.Fill)
        {
            try
            {
                var region = ProjectBitmapEditing.FillRegion(CanvasRenderer!, selectedIndex, selectedFrame, layer, x, y, Selection);
                paintTarget = null;
                if (region.IsEmpty) { StructureStatus = "The fill starts outside the selection; nothing changed."; return false; }
                EditorTask = CommitPaintAsync(region, (selectedIndex, selectedFrame, layer, index), $"Fill ({region.Count:N0} px)", PatchOperationKind.Fill, "Fill");
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { paintTarget = null; StructureStatus = "Cannot fill: " + ex.Message; }
            return false;
        }
        StartPaintPreview();
        if (canvasTool is CanvasTool.Line or CanvasTool.RectangleShape or CanvasTool.FilledRectangle) { shapeStart = (x, y); UpdateShape(x, y); }
        else { paintMask = new CanvasMask(paintCanvas!.Raster.Width, paintCanvas.Raster.Height); paintLast = (x, y); PaintSegment(x, y, x, y); }
        return true;
    }

    void UpdateBitmapGesture(int x, int y)
    {
        if (paintTarget == null || paintPreview == null) return;
        if (shapeStart != null) { UpdateShape(x, y); return; }
        if (paintLast is { } p) { PaintSegment(p.X, p.Y, x, y); paintLast = (x, y); }
    }

    void EndBitmapGesture(int x, int y)
    {
        if (paintTarget is not { } target) return;
        UpdateBitmapGesture(x, y);
        CanvasMask? region = null; string label; PatchOperationKind kind;
        if (shapeStart is { } s)
        {
            region = ProjectBitmapEditing.Shape(paintCanvas!.Raster.Width, paintCanvas.Raster.Height, ShapeName, s.X, s.Y, x, y, Selection);
            label = canvasTool switch { CanvasTool.Line => "Line", CanvasTool.RectangleShape => "Rectangle", _ => "Filled rectangle" };
            kind = canvasTool switch { CanvasTool.Line => PatchOperationKind.Line, CanvasTool.RectangleShape => PatchOperationKind.Rectangle, _ => PatchOperationKind.FilledRectangle };
        }
        else
        {
            region = paintMask == null ? null : Selection is { } sel ? paintMask.Intersect(sel) : paintMask;
            label = canvasTool switch { CanvasTool.Pencil => "Pencil stroke", CanvasTool.Eraser => "Eraser stroke", _ => "Brush stroke" };
            kind = canvasTool switch { CanvasTool.Pencil => PatchOperationKind.Pencil, CanvasTool.Eraser => PatchOperationKind.Eraser, _ => PatchOperationKind.Brush };
        }
        paintTarget = null; paintMask = null; paintLast = null; shapeStart = null;
        if (region == null || region.IsEmpty) { ClearPaintPreview(); StructureStatus = "The stroke is outside the selection; nothing changed."; return; }
        EditorTask = CommitPaintAsync(region, target, $"{label} ({region.Count:N0} px)", kind, label);
    }

    /// <summary>Cancels an unfinished stroke or shape: the preview disappears and the project is not changed.</summary>
    void CancelBitmapGesture()
    {
        if (paintTarget == null && paintPreview == null) return;
        paintTarget = null; paintMask = null; paintLast = null; shapeStart = null; ClearPaintPreview();
    }

    string ShapeName => canvasTool switch { CanvasTool.Line => "line", CanvasTool.RectangleShape => "rectangle", _ => "filled" };

    async Task CommitPaintAsync(CanvasMask region, (int Animation, int Frame, int Layer, byte Index) target, string label, PatchOperationKind kind, string operationLabel)
    {
        try
        {
            if (CanvasRenderer is not { } renderer) return;
            var proposal = ProjectBitmapEditing.ProposePaint(renderer, target.Animation, target.Frame, target.Layer, region, target.Index);
            if (proposal.Refusal != null) { StructureStatus = proposal.Refusal; return; }
            // Pixels hidden behind a layer in front change the layer without changing the composite: they are committed all the same
            // (ApplyCanvasEdit reports "no change" when the layer pixels are identical).
            await CommitRepairAsync([proposal with { ChangedPixels = Math.Max(1, proposal.ChangedPixels) }], label, markRepaired: false,
                operation: new(kind, operationLabel, region, target.Layer, target.Index));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { StructureStatus = "Cannot paint: " + ex.Message; }
        finally { ClearPaintPreview(); }
    }

    /// <summary>Eyedropper: reads the palette index at (x, y) without changing anything (no history entry).</summary>
    public SampledIndex? SampleAt(int x, int y, SampleSource source)
    {
        if (CanvasRenderer is not { } renderer) { StructureStatus = IsInspectionOnly ? "Read-only ACS: there is no palette to paint with." : "Open a project first."; return null; }
        try
        {
            int layer = source == SampleSource.SelectedLayer ? PaintLayer(out var why) ?? throw new ArgumentException(why) : selectedLayer;
            var reference = source == SampleSource.Reference ? ReferenceCanvas() : null;
            if (source == SampleSource.Reference && reference == null) throw new ArgumentException("Choose a reference to sample.");
            var sample = ProjectBitmapEditing.Sample(renderer, selectedIndex, selectedFrame, layer, source, x, y, reference);
            ActivePaletteIndex = sample.Index;
            string from = source switch { SampleSource.SelectedLayer => $"layer {layer + 1}", SampleSource.Reference => "the reference", _ => sample.Layer >= 0 ? $"layer {sample.Layer + 1}" : sample.Layer == MouthCanvas.OverlayOwner ? "the mouth overlay" : "the frame" };
            StructureStatus = sample.Transparent ? $"Sampled the transparent index {sample.Index} at {x}, {y} from {from}."
                : $"Sampled index {sample.Index} (#{sample.Rgb:X6}) at {x}, {y} from {from}" + (sample.Approximated ? " — the reference color was approximated by the nearest palette entry." : ".");
            return sample;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or ArgumentOutOfRangeException) { StructureStatus = "Cannot sample: " + ex.Message; return null; }
    }

    void StartPaintPreview()
    {
        paintCanvas = FrameCanvasOf(selectedIndex, selectedFrame)!; var raster = paintCanvas.Raster;
        paintBase = new byte[raster.PixelCount * 4];
        for (int i = 0; i < raster.PixelCount; i++) WriteBgra(paintBase, i, raster.IsOpaque(i) ? raster.IndexAt(i) : -1);
        paintBuffer = paintBase.ToArray();
        paintPreview = new WriteableBitmap(raster.Width, raster.Height, 96, 96, PixelFormats.Bgra32, null);
        paintPreview.WritePixels(new Int32Rect(0, 0, raster.Width, raster.Height), paintBuffer, raster.Width * 4, 0);
        Changed(nameof(PaintPreview)); Changed(nameof(IsPaintPreviewActive)); RaiseCanvasFlags();
    }

    void ClearPaintPreview()
    {
        if (paintPreview == null && paintBuffer == null) return;
        paintPreview = null; paintBuffer = null; paintBase = null; paintCanvas = null; shapeBounds = BoundsRect.Empty;
        Changed(nameof(PaintPreview)); Changed(nameof(IsPaintPreviewActive)); RaiseCanvasFlags();
    }

    void WriteBgra(byte[] buffer, int pixel, int index)
    {
        int at = pixel * 4;
        if (index < 0) { buffer[at] = buffer[at + 1] = buffer[at + 2] = buffer[at + 3] = 0; return; }
        int c = RgbOf(index); buffer[at] = (byte)c; buffer[at + 1] = (byte)(c >> 8); buffer[at + 2] = (byte)(c >> 16); buffer[at + 3] = 255;
    }

    /// <summary>The composite index at pixel i after writing the target index into the target layer (-1 transparent): layers in front of
    /// the target still cover it, and erasing reveals the first opaque layer behind it.</summary>
    int PreviewIndex(int pixel)
    {
        var (a, f, layer, value) = paintTarget!.Value; var canvas = paintCanvas!; byte key = canvas.Raster.TransparentIndex;
        int owner = canvas.Owner.Length == 0 ? -1 : canvas.Owner[pixel];
        if (owner >= 0 && owner < layer) return canvas.Raster.IndexAt(pixel);
        if (value != key) return value;
        var layers = document!.Project!.Model.Animations[a].Frames[f].Layers; int width = canvas.Raster.Width, x = pixel % width, y = pixel / width;
        for (int l = layer + 1; l < layers.Count; l++)
        {
            var px = CanvasRenderer!.Pixels(layers[l].ImageId); int u = x - layers[l].X, v = y - layers[l].Y;
            if ((uint)u < (uint)px.Width && (uint)v < (uint)px.Height && px.Visible[v * px.Width + u] != key) return px.Visible[v * px.Width + u];
        }
        return -1;
    }

    /// <summary>Adds the dabs between two points (inclusive, interpolated so fast strokes have no gaps) and updates the dirty rectangle.</summary>
    void PaintSegment(int x0, int y0, int x1, int y1)
    {
        if (paintMask == null || paintBuffer == null) return;
        int width = paintMask.Width, height = paintMask.Height, left = width, top = height, right = 0, bottom = 0; var sel = Selection;
        var footprint = CanvasMask.Footprint(ActiveDiameter, ActiveShape).ToArray();
        foreach (var (px, py) in CanvasMask.LinePoints(x0, y0, x1, y1))
        {
            foreach (var (dx, dy) in footprint)
            {
                int x = px + dx, y = py + dy; if ((uint)x >= (uint)width || (uint)y >= (uint)height) continue;
                int i = y * width + x; if (paintMask[i] || sel != null && !sel[i]) continue;
                WriteBgra(paintBuffer, i, PreviewIndex(i)); left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x + 1); bottom = Math.Max(bottom, y + 1);
            }
            paintMask.Brush(px, py, ActiveDiameter, true, ActiveShape);
        }
        Flush(new(left, top, right, bottom));
    }

    void UpdateShape(int x, int y)
    {
        if (shapeStart is not { } s || paintBuffer == null || paintBase == null || paintCanvas == null) return;
        int width = paintCanvas.Raster.Width;
        // Restore the previous shape's rectangle from the unpainted composite, then draw the new shape.
        var old = shapeBounds;
        for (int row = old.Top; row < old.Bottom; row++) Buffer.BlockCopy(paintBase, (row * width + old.Left) * 4, paintBuffer, (row * width + old.Left) * 4, old.Width * 4);
        var mask = ProjectBitmapEditing.Shape(width, paintCanvas.Raster.Height, ShapeName, s.X, s.Y, x, y, Selection); var b = mask.Bounds;
        for (int row = b.Top; row < b.Bottom; row++) for (int col = b.Left; col < b.Right; col++) { int i = row * width + col; if (mask[i]) WriteBgra(paintBuffer, i, PreviewIndex(i)); }
        shapeBounds = Union(old, b); Flush(shapeBounds); shapeBounds = b;
    }

    static BoundsRect Union(BoundsRect a, BoundsRect b) => a.IsEmpty ? b : b.IsEmpty ? a : new(Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top), Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom));

    void Flush(BoundsRect dirty)
    {
        if (paintPreview == null || paintBuffer == null || dirty.IsEmpty) return;
        int width = paintPreview.PixelWidth;
        paintPreview.WritePixels(new Int32Rect(dirty.Left, dirty.Top, dirty.Width, dirty.Height), paintBuffer, width * 4, (dirty.Top * width + dirty.Left) * 4);
    }
}

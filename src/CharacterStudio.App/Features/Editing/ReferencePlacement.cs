namespace CharacterStudio.App;

/// <summary>
/// Precise placement of an external reference PNG (such as Master.png) with the Place Reference tool of the Compare tab: drag inside
/// the placed PNG to move it, drag a corner to resize it proportionally about the opposite corner, arrow keys nudge it. Only the reference
/// presentation changes; the character, its palette and the PNG file are never modified. While dragging, the view shows a light ghost and
/// the numbers update; the comparison is rendered once on release.
/// </summary>
public sealed partial class CharacterEditorViewModel
{
    (SelectionHandle Handle, double X, double Y, double Scale, int OffsetX, int OffsetY)? referenceGesture;

    /// <summary>True while the reference placement is dragged (the view shows the ghost at <see cref="ExternalBounds"/>).</summary>
    public bool IsReferenceDragging => referenceGesture != null;

    public SelectionHandle HitTestReference(double x, double y, double tolerance) => HasExternalReference ? HitTestBox(ExternalBounds, x, y, tolerance, false) : SelectionHandle.None;

    public bool BeginReferenceGesture(SelectionHandle handle, double x, double y)
    {
        if (!HasExternalReference || handle == SelectionHandle.None) return false;
        referenceGesture = (handle, x, y, externalScale, externalX, externalY); Changed(nameof(IsReferenceDragging)); return true;
    }

    public void UpdateReferenceGesture(double x, double y)
    {
        if (referenceGesture is not { } g || externalSource is not { } source) return;
        if (g.Handle == SelectionHandle.Move) { SetExternalPlacement(g.Scale, g.OffsetX + (int)Math.Round(x - g.X), g.OffsetY + (int)Math.Round(y - g.Y), render: false); return; }
        // Proportional resize about the opposite corner: the new width follows the pointer's horizontal or vertical distance, whichever is larger.
        double w0 = source.Rgba.Width * g.Scale / 100, h0 = source.Rgba.Height * g.Scale / 100;
        bool left = g.Handle is SelectionHandle.TopLeft or SelectionHandle.BottomLeft, top = g.Handle is SelectionHandle.TopLeft or SelectionHandle.TopRight;
        double ax = left ? g.OffsetX + w0 : g.OffsetX, ay = top ? g.OffsetY + h0 : g.OffsetY; // the fixed corner
        double factor = Math.Max(Math.Abs(x - ax) / Math.Max(1, w0), Math.Abs(y - ay) / Math.Max(1, h0));
        double scale = Math.Clamp(g.Scale * factor, 1, 2000), w = source.Rgba.Width * scale / 100, h = source.Rgba.Height * scale / 100;
        SetExternalPlacement(scale, (int)Math.Round(left ? ax - w : ax), (int)Math.Round(top ? ay - h : ay), render: false);
    }

    public void EndReferenceGesture()
    {
        if (referenceGesture == null) return;
        referenceGesture = null; Changed(nameof(IsReferenceDragging));
        if (externalSource != null) { PlaceExternalReference(); RefreshComparison(true); CompareStatus("Reference placed: " + ExternalReferenceInfo + "."); }
    }

    public void CancelReferenceGesture()
    {
        if (referenceGesture is not { } g) return;
        referenceGesture = null; Changed(nameof(IsReferenceDragging)); SetExternalPlacement(g.Scale, g.OffsetX, g.OffsetY);
        if (externalSource != null) { PlaceExternalReference(); RefreshComparison(true); }
    }

    /// <summary>Moves the reference PNG by whole canvas pixels (arrow keys with the Place Reference tool).</summary>
    public bool NudgeReference(int dx, int dy)
    {
        if (!HasExternalReference) return false;
        SetExternalPlacement(externalScale, externalX + dx, externalY + dy); return true;
    }
}

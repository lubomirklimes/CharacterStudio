using System.Windows.Input;

namespace CharacterStudio.App;

/// <summary>What one mouse-wheel notch over the character canvas does, decided from the modifier keys alone.</summary>
public enum CanvasWheelAction { ScrollVertical, ScrollHorizontal, Zoom, None }

/// <summary>
/// Zoom levels and the arithmetic of canvas navigation (wheel routing, cursor-anchored zoom, pan offsets, fit). Pure functions on
/// numbers so the behaviour is testable without a window; <c>CharacterEditorWindow</c> (Features/Navigation/CanvasNavigationView.cs) supplies
/// the WPF positions. The zoom itself stays the one <see cref="CharacterEditorViewModel.Zoom"/> property: the magnification of canvas
/// pixels drawn nearest-neighbor (below 100 % the canvas is reduced to see a large character whole).
/// </summary>
public static class CanvasNavigation
{
    /// <summary>Discrete zoom steps from 10 % to 3200 %. From 100 % up, integer factors only (unit steps, then roughly ×1.33–1.5 per
    /// step), so every canvas pixel covers an identical square of screen pixels; 24× and 32× serve single-pixel work on 512 × 512
    /// characters (16,384 DIPs, which WPF renders without allocating that bitmap). Below 100 % the steps reduce a large canvas to fit.</summary>
    public static readonly double[] Levels = [0.1, 0.125, 0.25, 1.0 / 3, 0.5, 2.0 / 3, 0.75, 1, 2, 3, 4, 6, 8, 12, 16, 24, 32];
    public static double MinZoom => Levels[0];
    public static double MaxZoom => Levels[^1];

    /// <summary>A zoom as a percentage, e.g. "67 %" or "800 %".</summary>
    public static string Percent(double zoom) => $"{Math.Round(zoom * 100):0} %";

    /// <summary>One wheel notch (Windows WHEEL_DELTA).</summary>
    public const int WheelDelta = 120;
    /// <summary>WPF's ScrollViewer line height: an unmodified notch scrolls <see cref="System.Windows.SystemParameters.WheelScrollLines"/> lines of this many DIPs.</summary>
    public const double LineDelta = 16;

    /// <summary>Explicit modifier policy: none → vertical scroll, Shift → horizontal scroll, Ctrl → zoom; every other combination
    /// (Alt, Ctrl+Shift, Ctrl+Alt, Windows key …) is consumed and does nothing, so no combination falls through to a default handler.</summary>
    public static CanvasWheelAction Classify(ModifierKeys modifiers) => modifiers switch
    {
        ModifierKeys.None => CanvasWheelAction.ScrollVertical,
        ModifierKeys.Shift => CanvasWheelAction.ScrollHorizontal,
        ModifierKeys.Control => CanvasWheelAction.Zoom,
        _ => CanvasWheelAction.None,
    };

    /// <summary>Scroll distance in DIPs for a wheel delta (positive delta = wheel away from the user = scroll up/left), matching the
    /// ScrollViewer default (lines × 16 DIPs per notch) and proportional for high-resolution wheels.</summary>
    public static double ScrollDistance(int wheelDelta, int wheelScrollLines) => -wheelDelta / (double)WheelDelta * Math.Max(1, wheelScrollLines) * LineDelta;

    /// <summary>Index of the step a zoom belongs to: its own level, or the highest level below it (5× → 4×).</summary>
    public static int StepIndex(double zoom)
    {
        int index = 0;
        for (int i = 0; i < Levels.Length; i++) if (Levels[i] <= zoom + 1e-9) index = i;
        return index;
    }

    public static double LevelAt(int index) => Levels[Math.Clamp(index, 0, Levels.Length - 1)];

    /// <summary>The next level above (<paramref name="steps"/> &gt; 0) or below the zoom, clamped to the limits. A zoom between two
    /// levels steps to the nearest level in that direction.</summary>
    public static double Step(double zoom, int steps)
    {
        double result = Math.Clamp(zoom, MinZoom, MaxZoom);
        for (int i = 0; i < Math.Abs(steps); i++)
            result = steps > 0 ? Levels.FirstOrDefault(l => l > result + 1e-9, MaxZoom) : Levels.LastOrDefault(l => l < result - 1e-9, MinZoom);
        return result;
    }

    public static bool IsValidZoom(double zoom) => double.IsFinite(zoom) && zoom >= MinZoom - 1e-9 && zoom <= MaxZoom + 1e-9;

    /// <summary>Largest level at which a canvas of the given size fits the available area (the smallest level when even that does not fit).</summary>
    public static double FitZoom(int canvasWidth, int canvasHeight, double availableWidth, double availableHeight)
    {
        if (canvasWidth <= 0 || canvasHeight <= 0 || availableWidth <= 0 || availableHeight <= 0) return MinZoom;
        double fit = Math.Min(availableWidth / canvasWidth, availableHeight / canvasHeight);
        return Levels.LastOrDefault(l => l <= fit + 1e-9, MinZoom);
    }

    /// <summary>Largest scroll offset of one axis.</summary>
    public static double MaxOffset(double extent, double viewport) => Math.Max(0, extent - viewport);

    public static double ClampOffset(double offset, double extent, double viewport) => Math.Clamp(offset, 0, MaxOffset(extent, viewport));

    /// <summary>
    /// Scroll offset of one axis that puts canvas coordinate <paramref name="canvas"/> (canvas pixels, sub-pixel) under viewport
    /// position <paramref name="cursor"/> at <paramref name="zoom"/>, clamped to the scrollable range. <paramref name="surfaceOrigin"/> is
    /// where the canvas surface starts inside the scrolled content after the zoom change (padding, border and the centering of a
    /// surface smaller than the viewport).
    /// </summary>
    public static double AnchoredOffset(double surfaceOrigin, double canvas, double zoom, double cursor, double extent, double viewport) =>
        ClampOffset(surfaceOrigin + canvas * zoom - cursor, extent, viewport);

    /// <summary>Offset of one axis while panning: the content follows the pointer (drag right → content moves right → offset decreases).</summary>
    public static double PanOffset(double startOffset, double startPointer, double pointer, double extent, double viewport) =>
        ClampOffset(startOffset - (pointer - startPointer), extent, viewport);

    /// <summary>Accumulates high-resolution wheel deltas into whole zoom notches; the remainder carries over, a direction change resets it.</summary>
    public sealed class WheelAccumulator
    {
        int pending;
        public int Add(int delta)
        {
            if (pending != 0 && Math.Sign(pending) != Math.Sign(delta)) pending = 0;
            pending += delta; int notches = pending / WheelDelta; pending -= notches * WheelDelta; return notches;
        }
        public void Reset() => pending = 0;
    }
}

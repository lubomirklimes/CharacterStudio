using System.Windows.Input;

namespace CharacterStudio.App;

/// <summary>What one mouse-wheel notch over the character canvas does, decided from the modifier keys alone.</summary>
public enum CanvasWheelAction { ScrollVertical, ScrollHorizontal, Zoom, None }

/// <summary>
/// Zoom levels and the arithmetic of canvas navigation (wheel routing, cursor-anchored zoom, pan offsets, fit). Pure functions on
/// numbers so the behaviour is testable without a window; <c>MainWindow</c> (Features/Navigation/CanvasNavigationView.cs) supplies
/// the WPF positions. The zoom itself stays the one <see cref="MainWindowViewModel.Zoom"/> property: integer magnification of
/// canvas pixels drawn nearest-neighbor.
/// </summary>
public static class CanvasNavigation
{
    /// <summary>Discrete zoom steps: unit steps at low magnification, then roughly ×1.33–1.5 per step. Integer factors only, so every
    /// canvas pixel covers an identical square of screen pixels. 24× and 32× extend the former 16× limit for single-pixel work on
    /// 512 × 512 characters (a 512 px canvas at 32× is 16,384 DIPs, which WPF renders without allocating that bitmap).</summary>
    public static readonly int[] Levels = [1, 2, 3, 4, 6, 8, 12, 16, 24, 32];
    public static int MinZoom => Levels[0];
    public static int MaxZoom => Levels[^1];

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
    public static int StepIndex(int zoom)
    {
        int index = 0;
        for (int i = 0; i < Levels.Length; i++) if (Levels[i] <= zoom) index = i;
        return index;
    }

    public static int LevelAt(int index) => Levels[Math.Clamp(index, 0, Levels.Length - 1)];

    /// <summary>The next level above (<paramref name="steps"/> &gt; 0) or below the zoom, clamped to the limits. A zoom between two
    /// levels steps to the nearest level in that direction.</summary>
    public static int Step(int zoom, int steps)
    {
        int result = Math.Clamp(zoom, MinZoom, MaxZoom);
        for (int i = 0; i < Math.Abs(steps); i++)
            result = steps > 0 ? Levels.FirstOrDefault(l => l > result, MaxZoom) : Levels.LastOrDefault(l => l < result, MinZoom);
        return result;
    }

    public static bool IsValidZoom(int zoom) => zoom >= MinZoom && zoom <= MaxZoom;

    /// <summary>Largest level at which a canvas of the given size fits the available area (1× when even that does not fit).</summary>
    public static int FitZoom(int canvasWidth, int canvasHeight, double availableWidth, double availableHeight)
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
    public static double AnchoredOffset(double surfaceOrigin, double canvas, int zoom, double cursor, double extent, double viewport) =>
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

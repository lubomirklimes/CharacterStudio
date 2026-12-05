namespace CharacterStudio.App;

/// <summary>
/// Zoom toolbar state. Everything here is a view of the single <see cref="Zoom"/> property: the slider position
/// (<see cref="ZoomStepIndex"/>), the displayed value and the step commands all read and write it, so the slider, the buttons,
/// Ctrl + mouse wheel and the status bar can never disagree. Zoom is a view setting: it never touches project data or the history.
/// </summary>
public sealed partial class CharacterEditorViewModel
{
    public RelayCommand ZoomInCommand { get; private set; } = null!;
    public RelayCommand ZoomOutCommand { get; private set; } = null!;
    public RelayCommand ActualSizeCommand { get; private set; } = null!;

    public int MinZoomStep => 0;
    public int MaxZoomStep => CanvasNavigation.Levels.Length - 1;

    /// <summary>Slider position: the index of the current zoom in <see cref="CanvasNavigation.Levels"/>.</summary>
    public int ZoomStepIndex
    {
        get => CanvasNavigation.StepIndex(Zoom);
        set => Zoom = CanvasNavigation.LevelAt(value);
    }

    /// <summary>The zoom as a percentage of actual size, e.g. "67 %" or "800 %".</summary>
    public string ZoomText => CanvasNavigation.Percent(Zoom);
    public string ZoomToolTip => $"Zoom {CanvasNavigation.Percent(Zoom)} · {CanvasNavigation.Percent(CanvasNavigation.MinZoom)} to {CanvasNavigation.Percent(CanvasNavigation.MaxZoom)}\n"
        + "Ctrl + mouse wheel: zoom at the pointer\nMouse wheel: scroll up and down · Shift + wheel: scroll left and right\nMiddle button + drag: pan with any tool\nFit to view: the largest zoom that shows the whole canvas";

    void InitializeCanvasZoom()
    {
        ZoomInCommand = new(() => Zoom = CanvasNavigation.Step(Zoom, 1), () => Zoom < CanvasNavigation.MaxZoom);
        ZoomOutCommand = new(() => Zoom = CanvasNavigation.Step(Zoom, -1), () => Zoom > CanvasNavigation.MinZoom);
        ActualSizeCommand = new(() => Zoom = 1, () => Zoom != 1);
    }

    /// <summary>Largest zoom level at which the canvas fits the given area (DIPs).</summary>
    public double FitZoomFor(double availableWidth, double availableHeight) =>
        document?.Character is { } c ? CanvasNavigation.FitZoom(c.Width, c.Height, availableWidth, availableHeight) : CanvasNavigation.MinZoom;

    void OnZoomChanged()
    {
        Changed(nameof(ZoomStepIndex)); Changed(nameof(ZoomText)); Changed(nameof(ZoomToolTip));
        ZoomInCommand?.Refresh(); ZoomOutCommand?.Refresh(); ActualSizeCommand?.Refresh();
    }
}

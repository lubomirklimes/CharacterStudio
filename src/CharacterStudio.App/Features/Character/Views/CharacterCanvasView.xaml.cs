using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace CharacterStudio.App;

/// <summary>The character canvas of the Character editor: mode row, editing strip and the preview/reference viewports. The pointer tools
/// and overlays (Compare/CompareView.cs), layer and mouth direct manipulation (FrameEditor/DirectManipulation.cs) and wheel/pan
/// navigation (Navigation/CanvasNavigationView.cs) are partial files of this view; all state lives in the view model.</summary>
public partial class CharacterCanvasView : UserControl
{
    public CharacterCanvasView()
    {
        InitializeComponent();
        InitializeDirectManipulation();
        InitializeCompareView();
        InitializeCanvasNavigation();
        PreviewViewport.SizeChanged += (_, _) => FitOpenedDocument();
    }

    /// <summary>The zoom a newly opened document never exceeds (the view model's initial zoom).</summary>
    public const double OpeningZoomLimit = 2;
    // A document was installed and waits for its opening zoom; the zoom it had then (a change in between is the user's choice and wins).
    double? pendingFitFrom;

    /// <summary>A character or project was opened: once the viewport is laid out, it shows the whole canvas at the largest zoom level
    /// up to <see cref="OpeningZoomLimit"/> (the Fit logic); later zoom changes are the user's.</summary>
    internal void FitNewDocument()
    {
        if (ActiveEditor is not { } vm) return;
        pendingFitFrom = vm.Zoom;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, FitOpenedDocument);
    }

    void FitOpenedDocument()
    {
        if (pendingFitFrom is not { } from || ActiveEditor is not { LoadedCharacter: not null } vm) return;
        if (vm.Zoom != from) { pendingFitFrom = null; return; }
        double width = PreviewViewport.ActualWidth - 44, height = PreviewViewport.ActualHeight - 44;
        if (width <= 0 || height <= 0) return; // not laid out yet: SizeChanged retries
        pendingFitFrom = null;
        vm.Zoom = Math.Min(OpeningZoomLimit, vm.FitZoomFor(width, height));
    }

    CharacterEditorViewModel? ActiveEditor => DataContext as CharacterEditorViewModel;

    /// <summary>Window-wide keys of the canvas (the window forwards its PreviewKeyDown): Edit tool shortcuts, then Escape to cancel a pan.</summary>
    internal void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        WorkspaceKeyDown(e);
        if (!e.Handled) NavigationKeyDown(e);
    }

    /// <summary>The window lost activation: a middle-button pan ends where it is.</summary>
    internal void OnWindowDeactivated() => EndPan(cancel: false);
}

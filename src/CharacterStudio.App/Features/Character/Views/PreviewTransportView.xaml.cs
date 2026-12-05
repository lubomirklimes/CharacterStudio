using System.Windows.Controls;

namespace CharacterStudio.App;

/// <summary>Preview transport (play, pause, stop, restart, step), loop and checkerboard toggles, the zoom control and the preview position.
/// Fit to viewport is a routed command: the window measures the canvas viewport.</summary>
public partial class PreviewTransportView : UserControl
{
    public PreviewTransportView() => InitializeComponent();
}

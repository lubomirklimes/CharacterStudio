using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace CharacterStudio.App;

/// <summary>The inspector tabs on the right of the Character editor and navigation into their sections (Playback links, authoring checks).</summary>
public partial class CharacterInspectorView : UserControl
{
    public CharacterInspectorView()
    {
        InitializeComponent();
        // A panel (Playback) asks for an editor section; the request bubbles up to this inspector.
        AddHandler(EditorNavigation.EditorSectionRequestedEvent, new EventHandler<EditorSectionRequestedEventArgs>((_, e) => { ShowEditorSection(e.Section); e.Handled = true; }));
    }

    /// <summary>Selects the Playback tab (every newly opened character or project starts there).</summary>
    public void ShowPlayback() => DetailsTabs.SelectedItem = PlaybackTab;

    /// <summary>Selects the Findings tab (the Diagnostics results).</summary>
    public void ShowDiagnosticsResults() => DetailsTabs.SelectedItem = DiagnosticsResultsTab;

    /// <summary>Opens the editor section a Playback link points to: selects its tab, expands the section, scrolls it into view and
    /// focuses its first field.</summary>
    public void ShowEditorSection(EditorSection section)
    {
        DetailsTabs.SelectedItem = section == EditorSection.AnimationReturn ? PropertiesTab : FrameEditorTab;
        DetailsTabs.UpdateLayout();
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (section == EditorSection.AnimationReturn) PropertiesPane.RevealAnimation(); else FrameEditorPane.Reveal(section);
        }));
    }

    /// <summary>Shows where an authoring check points: the frame in the Frame Editor, the States tab, or a Properties section.</summary>
    public void ShowDiagnosticTarget(string target)
    {
        switch (target)
        {
            case "frame": DetailsTabs.SelectedItem = FrameEditorTab; break;
            case "states": DetailsTabs.SelectedItem = StatesTab; break;
            default:
                DetailsTabs.SelectedItem = PropertiesTab; DetailsTabs.UpdateLayout();
                switch (target)
                {
                    case "animation": PropertiesPane.RevealAnimation(); break;
                    case "metadata": PropertiesPane.RevealMetadata(); break;
                    case "palette" or "character": PropertiesPane.RevealCharacter(target == "palette"); break;
                    default: PropertiesPane.RevealAssets(); break;
                }
                break;
        }
    }
}

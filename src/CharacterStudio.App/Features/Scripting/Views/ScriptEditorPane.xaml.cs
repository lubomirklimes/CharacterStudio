using System.Windows.Controls;

namespace CharacterStudio.App;

/// <summary>The code pane of the Script editor over a <see cref="ScriptWorkspaceViewModel"/> DataContext: the workspace's
/// <see cref="ScriptEditor"/> (AvalonEdit), or a hint when no script is open.</summary>
public partial class ScriptEditorPane : UserControl
{
    public ScriptEditorPane() => InitializeComponent();
}

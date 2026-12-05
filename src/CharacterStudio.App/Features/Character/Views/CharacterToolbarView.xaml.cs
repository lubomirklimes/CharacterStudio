using System.Windows.Controls;

namespace CharacterStudio.App;

/// <summary>The document toolbar of the Character editor; its commands are bound to the view model and the window's routed commands.</summary>
public partial class CharacterToolbarView : UserControl
{
    public CharacterToolbarView() => InitializeComponent();
}

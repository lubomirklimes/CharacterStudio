using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CharacterStudio.App;

public partial class StartFooterView : UserControl
{
    public StartFooterView() => InitializeComponent();

    /// <summary>The Documentation link drops down its menu of published documents.</summary>
    void DocumentationClick(object sender, RoutedEventArgs e)
    {
        DocumentationMenu.PlacementTarget = DocumentationLink;
        DocumentationMenu.Placement = PlacementMode.Top;
        DocumentationMenu.IsOpen = true;
    }
}

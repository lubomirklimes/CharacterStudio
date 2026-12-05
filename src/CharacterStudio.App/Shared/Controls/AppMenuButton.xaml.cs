using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CharacterStudio.App;

/// <summary>The shared application menu button of the editor toolbars (see AppMenuButton.xaml).</summary>
public partial class AppMenuButton : UserControl
{
    public AppMenuButton() => InitializeComponent();

    void OpenMenu(object sender, RoutedEventArgs e)
    {
        Menu.PlacementTarget = MenuButton;
        // the button sits at the right end of the toolbar: the menu opens below it, aligned to its right edge
        Menu.Placement = PlacementMode.Custom;
        Menu.CustomPopupPlacementCallback = (popup, target, _) =>
            [new CustomPopupPlacement(new Point(target.Width - popup.Width, target.Height), PopupPrimaryAxis.Horizontal)];
        Menu.IsOpen = true;
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CharacterStudio.App;

/// <summary>Selection commands, numeric selection bounds and the region preset selector, shared by the Tools, Compare, Transform and Repair tabs.</summary>
public partial class SelectionGroupView : UserControl
{
    public SelectionGroupView() { InitializeComponent(); }

    /// <summary>The region preset menu (also used by tests).</summary>
    public ContextMenu BuildPresetMenu()
    {
        var vm = DataContext as CharacterEditorViewModel; var menu = new ContextMenu { DataContext = vm, Name = "RegionPresetMenu" };
        if (vm == null) return menu;
        menu.Items.Add(new MenuItem { Header = "_Save Selection as New Region…", Command = vm.SaveRegionPresetCommand });
        menu.Items.Add(new MenuItem { Header = "_Update Region from Selection", Command = vm.UpdateRegionPresetCommand });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "_Rename Region…", Command = vm.RenameRegionPresetCommand });
        menu.Items.Add(new MenuItem { Header = "D_uplicate Region", Command = vm.DuplicateRegionPresetCommand });
        menu.Items.Add(new MenuItem { Header = "_Delete Region", Command = vm.DeleteRegionPresetCommand });
        return menu;
    }

    void PresetMenuClick(object sender, RoutedEventArgs e)
    {
        var menu = BuildPresetMenu(); menu.PlacementTarget = PresetMenuButton; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true;
    }
}

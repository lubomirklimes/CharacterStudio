using System.Windows;
using System.Windows.Controls;

namespace CharacterStudio.App;

/// <summary>The shared brush-size slider with ± steps and the round/square toggle. All values live in the view model.</summary>
public partial class BrushSizeControl : UserControl
{
    public BrushSizeControl() { InitializeComponent(); }
    void SmallerClick(object sender, RoutedEventArgs e) { if (DataContext is CharacterEditorViewModel vm) vm.BrushSize--; }
    void LargerClick(object sender, RoutedEventArgs e) { if (DataContext is CharacterEditorViewModel vm) vm.BrushSize++; }
}

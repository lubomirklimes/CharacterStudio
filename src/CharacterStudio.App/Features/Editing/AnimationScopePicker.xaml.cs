using System.Windows;
using System.Windows.Controls;

namespace CharacterStudio.App;

/// <summary>Checkbox list of the animations in the "Selected animations" scope (Transform and Repair).</summary>
public partial class AnimationScopePicker : UserControl
{
    public AnimationScopePicker() { InitializeComponent(); }
    void AllClick(object sender, RoutedEventArgs e) { if (DataContext is CharacterEditorViewModel vm) vm.SetAnimationScope(vm.AnimationScopeItems.Select(a => a.Index)); }
    void NoneClick(object sender, RoutedEventArgs e) { if (DataContext is CharacterEditorViewModel vm) vm.SetAnimationScope([]); }
}

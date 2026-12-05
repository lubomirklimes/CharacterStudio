using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace CharacterStudio.App;

/// <summary>The package contents tree. The selection is the view model's <see cref="PackageWorkspaceViewModel.SelectedNode"/>
/// (a TreeView's selected item is read-only, so it is forwarded here; the nodes' IsSelected follows the model).</summary>
public partial class PackageContentsTreeView : UserControl
{
    public PackageContentsTreeView() => InitializeComponent();

    PackageWorkspaceViewModel? Model => DataContext as PackageWorkspaceViewModel;

    void OnTreeSelection(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (Model is { } model && e.NewValue is PackageTreeNode node && !ReferenceEquals(model.SelectedNode, node)) model.SelectedNode = node;
    }

    void OnTreeKey(object sender, KeyEventArgs e)
    {
        if (Model is not { } model) return;
        if (e.Key == Key.Delete && model.RemoveCommand.CanExecute(null)) { model.RemoveCommand.Execute(null); e.Handled = true; }
        if (e.Key == Key.Enter && model.OpenScriptCommand.CanExecute(null)) { model.OpenScriptCommand.Execute(null); e.Handled = true; }
    }
}

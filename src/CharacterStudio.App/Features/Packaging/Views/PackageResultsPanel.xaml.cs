using System.Windows.Controls;
using System.Windows.Input;

namespace CharacterStudio.App;

/// <summary>Lower panel of the Package editor: the validation diagnostics (selecting a row selects its item; double-click or Enter goes to
/// it, opening a script at the reported line) and the build output.</summary>
public partial class PackageResultsPanel : UserControl
{
    public PackageResultsPanel() => InitializeComponent();

    PackageWorkspaceViewModel? Model => DataContext as PackageWorkspaceViewModel;

    void OnDiagnosticSelected(object sender, SelectionChangedEventArgs e)
    {
        if (DiagnosticGrid.SelectedItem is PackageDiagnosticRow row && row.Diagnostic.Item is { } key) Model?.Select(key);
    }

    void OnDiagnosticDoubleClick(object sender, MouseButtonEventArgs e) => Model?.Navigate(DiagnosticGrid.SelectedItem as PackageDiagnosticRow);

    void OnDiagnosticKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || DiagnosticGrid.SelectedItem is not PackageDiagnosticRow row) return;
        Model?.Navigate(row); e.Handled = true;
    }
}

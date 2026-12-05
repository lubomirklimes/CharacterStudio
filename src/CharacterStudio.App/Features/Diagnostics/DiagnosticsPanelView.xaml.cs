using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace CharacterStudio.App;

/// <summary>The right-side Diagnostics panel: findings with filters, grouping and details. The list is rebuilt when the view model's filtered
/// rows change; the multi-selection is passed to the view model (repairs of several findings, ignore).</summary>
public partial class DiagnosticsPanelView : UserControl
{
    CharacterEditorViewModel? model;
    bool syncing;

    public DiagnosticsPanelView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (model != null) model.PropertyChanged -= OnModelChanged;
            model = e.NewValue as CharacterEditorViewModel; if (model != null) { model.PropertyChanged += OnModelChanged; Rebuild(); }
        };
        FindingList.SelectionChanged += (_, _) => { if (!syncing && model != null) model.SetSelectedDiagnostics(FindingList.SelectedItems.OfType<FindingRow>()); };
    }

    void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CharacterEditorViewModel.FindingRows) or nameof(CharacterEditorViewModel.DiagnosticGroupBy)) Rebuild();
        if (e.PropertyName is nameof(CharacterEditorViewModel.SelectedDiagnostic) && model?.SelectedDiagnostic is { } row) FindingList.ScrollIntoView(row);
    }

    void Rebuild()
    {
        if (model == null) return; syncing = true;
        try
        {
            var view = new ListCollectionView(model.FindingRows);
            if (model.DiagnosticGroupBy != "None") view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(FindingRow.GroupKey)));
            FindingList.ItemsSource = view; if (model.SelectedDiagnostic != null) FindingList.SelectedItem = model.SelectedDiagnostic;
        }
        finally { syncing = false; }
    }
}

using System.ComponentModel;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using CharacterStudio.Core.Packaging;

namespace CharacterStudio.App;

/// <summary>Centre panel of the Package editor for the localization node: the package languages and the localization table (one column
/// per language, rebuilt when the languages change). Double-clicking a cell selects its variant or offers to create it.</summary>
public partial class PackageLocalizationPanel : UserControl
{
    PackageWorkspaceViewModel? model;

    public PackageLocalizationPanel()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as PackageWorkspaceViewModel);
    }

    void Attach(PackageWorkspaceViewModel? next)
    {
        if (model is not null) model.PropertyChanged -= OnModelChanged;
        model = next;
        if (model is not null) model.PropertyChanged += OnModelChanged;
        BuildColumns();
    }

    void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PackageWorkspaceViewModel.LocalizationColumns)
            || (e.PropertyName is nameof(PackageWorkspaceViewModel.Centre) && model?.Centre == PackageCentreKind.Localization)) BuildColumns();
    }

    void BuildColumns()
    {
        LocalizationGrid.Columns.Clear();
        if (model is null) return;
        LocalizationGrid.Columns.Add(new DataGridTextColumn { Header = "Id", Binding = new Binding(nameof(PackageLocalizationRow.Id)), Width = new DataGridLength(140) });
        LocalizationGrid.Columns.Add(new DataGridTextColumn { Header = "Type", Binding = new Binding(nameof(PackageLocalizationRow.Type)), Width = new DataGridLength(100) });
        foreach (string language in model.LocalizationColumns)
            LocalizationGrid.Columns.Add(new DataGridTextColumn
            {
                Header = language.Length == 0 ? "neutral" : language, Width = new DataGridLength(72),
                Binding = new Binding($"[{language}].Text"),
            });
    }

    void OnLocalizationDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (model?.Document is not { } document || LocalizationGrid.CurrentCell is not { Item: PackageLocalizationRow row, Column: { } column }) return;
        int index = LocalizationGrid.Columns.IndexOf(column) - 2;
        if (index < 0 || index >= model.LocalizationColumns.Count) return;
        string language = model.LocalizationColumns[index];
        var c = document.Content;
        PackageItem? item = row.IsScript
            ? c.Scripts.FirstOrDefault(s => s.Id == row.Id && Same(s.Language, language))
            : c.Resources.FirstOrDefault(r => r.Id == row.Id && Same(r.Language, language));
        if (item is not null) { model.Select(item.Key); return; }
        if (model.Confirm?.Invoke($"There is no {(language.Length == 0 ? "language-neutral" : language)} variant of {row.Id}. Create it as a copy to translate?", "Localization") == true)
            model.AddVariant(row, language);
        static bool Same(string? a, string b) => b.Length == 0 ? a is null : a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}

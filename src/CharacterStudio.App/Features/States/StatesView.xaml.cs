using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace CharacterStudio.App;

// States tab: searchable state list bound to the shared state selection, plus routing for name dialogs.
public partial class StatesView : UserControl
{
    CharacterEditorViewModel? observed;
    bool syncing;
    public StatesView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Observe(DataContext as CharacterEditorViewModel);
        Loaded += (_, _) => Observe(DataContext as CharacterEditorViewModel);
    }
    void Observe(CharacterEditorViewModel? model)
    {
        if (ReferenceEquals(observed, model)) return;
        if (observed != null) observed.PropertyChanged -= ModelChanged;
        observed = model;
        if (observed != null) { observed.PropertyChanged += ModelChanged; RefreshStates(); RefreshAnimations(); }
    }
    void ModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CharacterEditorViewModel.StateNames) or nameof(CharacterEditorViewModel.SelectedStateIndex)) RefreshStates();
        if (e.PropertyName is nameof(CharacterEditorViewModel.AnimationNames)) RefreshAnimations();
    }
    void RefreshAnimations()
    {
        if (observed == null) return;
        MappingAnimationPicker.ItemsSource = observed.AnimationNames.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
    }
    /// <summary>Shows the states matching the search text and selects the shared selected state.</summary>
    void RefreshStates()
    {
        if (observed == null) return;
        string filter = StateSearch.Text.Trim();
        var visible = observed.StateNames.Where(n => filter.Length == 0 || n.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToArray();
        syncing = true;
        try
        {
            if (!(StateList.ItemsSource is string[] current && current.SequenceEqual(visible))) StateList.ItemsSource = visible;
            StateList.SelectedItem = observed.StateNames.ElementAtOrDefault(observed.SelectedStateIndex) is { } name && visible.Contains(name) ? name : null;
            if (StateList.SelectedItem != null) StateList.ScrollIntoView(StateList.SelectedItem);
        }
        finally { syncing = false; }
        NoStateMatch.Visibility = visible.Length == 0 && observed.StateNames.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    void StateSearchChanged(object sender, TextChangedEventArgs e) => RefreshStates();
    void StateListSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (syncing || observed == null || StateList.SelectedItem is not string name) return;
        int index = Array.IndexOf(observed.StateNames, name);
        if (index >= 0) observed.SelectedStateIndex = index;
    }
    void NewStateClick(object sender, RoutedEventArgs e)
    {
        if (observed == null) return;
        var dialog = new AnimationNameDialog(new("New state", "Create", "", n => observed.ValidateStateName(n, false), "State name")) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true && dialog.AcceptedName is { } name && observed.CreateState(name)) { StateSearch.Text = ""; RefreshStates(); }
    }
    void RenameStateClick(object sender, RoutedEventArgs e)
    {
        if (observed == null || observed.SelectedStateName.Length == 0) return;
        var dialog = new AnimationNameDialog(new("Rename state", "Rename", observed.SelectedStateName, n => observed.ValidateStateName(n, true), "State name")) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true && dialog.AcceptedName is { } name) observed.RenameState(name);
    }
}

using System.Globalization;
using System.Windows;
using System.Windows.Data;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>Focused editor of the active diagnostic profile: rules and thresholds, region expectations, pose/loop/transition expectations and
/// suppressions. Saving a built-in profile creates a customized copy; everything is one Undo step.</summary>
public partial class DiagnosticProfileWindow : Window
{
    readonly CharacterEditorViewModel model;
    readonly DiagnosticProfileEditor editor;

    public DiagnosticProfileWindow(CharacterEditorViewModel model)
    {
        this.model = model; editor = model.CreateDiagnosticProfileEditor(); InitializeComponent(); DataContext = editor;
        ProfileNote.Text = editor.IsBuiltIn ? "Built-in profiles are not changed: Save creates this customized copy in the project." : model.IsProject ? "Saved with the project (never compiled into the ACS)." : "Read-only ACS: kept for this session only.";
    }

    async void SaveClick(object sender, RoutedEventArgs e)
    {
        IsEnabled = false;
        try
        {
            RulesGrid.CommitEdit(); RegionsGrid.CommitEdit(); SequencesGrid.CommitEdit();
            if (await model.SaveDiagnosticEditorAsync(editor) != null) { DialogResult = true; return; }
            ErrorText.Text = model.ActivityText;
        }
        finally { IsEnabled = true; }
    }

    void AddRegionClick(object sender, RoutedEventArgs e) => editor.Regions.Add(new() { RegionId = editor.RegionIds.FirstOrDefault() ?? "", Animations = model.SelectedAnimationIndex >= 0 && model.SelectedAnimationIndex < model.AnimationNames.Length ? model.AnimationNames[model.SelectedAnimationIndex] : "all" });
    void RemoveRegionClick(object sender, RoutedEventArgs e) { if (RegionsGrid.SelectedItem is RegionEditRow row) editor.Regions.Remove(row); }
    void LockedReferenceClick(object sender, RoutedEventArgs e)
    {
        if (RegionsGrid.SelectedItem is not RegionEditRow row || model.ResolveReference() is not { } r) { ErrorText.Text = "Select an expectation and lock a reference frame in the Compare tab first."; return; }
        row.Policy = "frame"; row.ReferenceAnimation = model.AnimationNames[r.Animation]; row.ReferenceFrame = r.Frame + 1; RegionsGrid.Items.Refresh();
    }
    void AddSequenceClick(object sender, RoutedEventArgs e)
    {
        string name = model.SelectedAnimationIndex >= 0 && model.SelectedAnimationIndex < model.AnimationNames.Length ? model.AnimationNames[model.SelectedAnimationIndex] : "";
        var reference = model.ResolveReference(); editor.Sequences.Add(new() { Kind = "end-pose", Animation = name, TargetAnimation = reference is { } r ? model.AnimationNames[r.Animation] : name, TargetFrame = (reference?.Frame ?? 0) + 1 });
    }
    void RemoveSequenceClick(object sender, RoutedEventArgs e) { if (SequencesGrid.SelectedItem is SequenceEditRow row) editor.Sequences.Remove(row); }
    void SuggestClick(object sender, RoutedEventArgs e)
    {
        int added = 0;
        foreach (var s in model.SuggestedTransitions.Where(s => !editor.Sequences.Any(x => x.Kind == "transition" && x.Animation.Equals(s.Animation, StringComparison.OrdinalIgnoreCase))))
        { editor.Sequences.Add(new() { Kind = "transition", Animation = s.Animation, TargetAnimation = s.Target!.Animation!, TargetFrame = 1 }); added++; }
        ErrorText.Text = added == 0 ? "No unambiguous return relationships to suggest." : $"{added} transition(s) suggested from the ACS return metadata; review them and Save.";
    }
    void RemoveSuppressionClick(object sender, RoutedEventArgs e) { if (SuppressionList.SelectedItem is DiagnosticSuppression s) editor.Suppressions.Remove(s); }
}

/// <summary>Readable text of a suppression in the list.</summary>
public sealed class SuppressionText : IValueConverter
{
    public static readonly SuppressionText Instance = new();
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is DiagnosticSuppression s ? s.Describe() : "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

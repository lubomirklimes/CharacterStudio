using System.Windows;
using System.Windows.Input;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>Review before a multi-frame operation: every target frame with its status, the exact proposed change, shared-image use and
/// warnings, grouped by animation. The user excludes frames; Apply commits the rest as one Undo step. The A4 region repair uses its own
/// summary; B4 propagation, B5 color replacement and A6 diagnostic repairs pass a <see cref="BulkReview"/>.</summary>
public partial class BulkRepairWindow : Window
{
    readonly MainWindowViewModel model;
    readonly IReadOnlyList<BulkRepairRow> rows;
    readonly BulkReview? review;
    public BulkRepairWindow(MainWindowViewModel model, IReadOnlyList<BulkRepairRow> rows, BulkReview? review = null)
    {
        this.model = model; this.rows = rows; this.review = review; InitializeComponent();
        if (review != null)
        {
            Title = review.Title; HeaderText.Text = review.Header; DetailText.Text = review.Detail; ApplyButton.Content = review.ApplyLabel;
            SkipRiskyButton.Content = review.RiskyLabel; SkipRiskyButton.ToolTip = review.RiskyToolTip; OnlyDifferencesToggle.Content = "Only frames with changes";
        }
        else
        {
            int matching = rows.Count(r => r.Category == BulkRowCategory.NoChange), differing = rows.Count(r => r.Category == BulkRowCategory.Candidate);
            int animations = rows.Select(r => r.Animation).Distinct().Count();
            int applicable = rows.Count(r => r.CanInclude), risky = rows.Count(r => r.IsRisky), unsupported = rows.Count(r => r.Category == BulkRowCategory.Unsupported);
            int shared = rows.Count(r => r.Proposal is { TargetImageUses: > 1 });
            HeaderText.Text = (animations > 1 ? $"{animations} animations · " : "") + $"{rows.Count} target frame(s): {matching} match, {differing} differ, {applicable} can be repaired" + (risky > 0 ? $", {risky} risky (not selected)" : "") + (unsupported > 0 ? $", {unsupported} not comparable" : "");
            DetailText.Text = $"Reference: {model.ReferenceText} · Region: {model.SelectionText} · Pixels: {(model.RepairMode == RepairCopyMode.AllPixels ? "all (incl. transparent)" : "opaque only")}"
                + $" · Layers: {(model.ExactAcrossLayers ? "exact across layers" : "target layer only")}"
                + (shared > 0 ? $" · {shared} frame(s) use a shared image: " + (model.ModifySharedImages ? "it changes for EVERY use" : "copied for the repaired frames only") : "")
                + ". A difference is a candidate for review, not necessarily a defect: check frames where the region contains moving content.";
        }
        Filter();
    }

    void Filter()
    {
        var view = new System.Windows.Data.ListCollectionView((OnlyDifferencesToggle.IsChecked == true ? rows.Where(r => r.Category != BulkRowCategory.NoChange) : rows).ToList());
        if (rows.Select(r => r.Animation).Distinct().Count() > 1) view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(BulkRepairRow.AnimationName)));
        Rows.ItemsSource = view;
    }
    void FilterClick(object sender, RoutedEventArgs e) => Filter();
    void SkipRiskyClick(object sender, RoutedEventArgs e) { foreach (var r in rows.Where(r => r.IsRisky)) r.Include = false; }
    void SelectAllClick(object sender, RoutedEventArgs e) { foreach (var r in rows.Where(r => r.CanInclude)) r.Include = true; }

    async void ApplyClick(object sender, RoutedEventArgs e)
    {
        IsEnabled = false;
        try { if (await (review != null ? review.Apply(rows) : model.ApplyBulkRepairAsync(rows))) { DialogResult = true; return; } }
        finally { IsEnabled = true; }
        MessageBox.Show(this, model.ActivityText, Title, MessageBoxButton.OK, MessageBoxImage.Information);
    }

    void ReviewEachClick(object sender, RoutedEventArgs e)
    {
        var first = rows.FirstOrDefault(r => r.Category == BulkRowCategory.Candidate);
        DialogResult = false; if (first != null) _ = model.NavigateToFrameAsync(first.Animation, first.Frame);
    }

    void RowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Navigation to an individual result (any animation of the scope); the review stays open.
        if (Rows.SelectedItem is BulkRepairRow row) _ = model.NavigateToFrameAsync(row.Animation, row.Frame);
    }
}

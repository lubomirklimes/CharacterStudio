using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Microsoft.Win32;

namespace CharacterStudio.App;

/// <summary>The contextual editing strip (Tools, Compare, Transform, Repair) under the Preview | Edit switch. All state lives in the
/// view model. Each command row is a ToolBar: commands that do not fit move into its overflow menu instead of wrapping or clipping.</summary>
public partial class EditingStripView : UserControl
{
    public EditingStripView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            foreach (var bar in Bars(this))
            {
                // A ToolBar decides what overflows when it is measured; a row measured while its tab was hidden (or narrower) keeps that
                // decision, so every row is re-measured when it becomes visible or changes width.
                bar.IsVisibleChanged += (_, _) => Remeasure(bar);
                bar.SizeChanged += (_, e) => { if (e.WidthChanged) Remeasure(bar); };
                bar.Dispatcher.BeginInvoke(() => Remeasure(bar), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        };
        EditingStrip.SizeChanged += (_, e) => { if (e.WidthChanged) ArrangeRows(); };
        // Contextual groups appear and disappear with the tool (for example the color settings): rows that stay visible must re-decide
        // what overflows, or a group measured while collapsed would stay in the overflow menu.
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is System.ComponentModel.INotifyPropertyChanged old) old.PropertyChanged -= ToolChanged;
            if (e.NewValue is System.ComponentModel.INotifyPropertyChanged next) next.PropertyChanged += ToolChanged;
        };
    }

    void ToolChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(CharacterEditorViewModel.CanvasTool) or nameof(CharacterEditorViewModel.IsRepairPreviewActive) or nameof(CharacterEditorViewModel.HasCopiedRepair))) return;
        Dispatcher.BeginInvoke(() => { foreach (var bar in Bars(this)) Remeasure(bar); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Below this strip width each tab's second row joins the first row's band (see <see cref="ArrangeRows"/>).</summary>
    public const double CompactWidth = 640;
    static readonly string[] SecondRows = ["ToolsContextRow", "CompareSelectionControls", "TransformMeasureRow", "MultiFrameControls", "DiagnosticsDisplayRow"];

    /// <summary>A narrow canvas keeps one row of strip commands: the second row of every tab moves behind the first in the same tray band,
    /// where the tray shrinks it to its overflow menu (▾) before the first row loses anything. A wide canvas shows both rows. (The tray
    /// itself writes the band properties, so a style trigger cannot switch them.)</summary>
    void ArrangeRows()
    {
        bool compact = EditingStrip.ActualWidth > 0 && EditingStrip.ActualWidth < CompactWidth;
        foreach (var bar in SecondRows.Select(name => FindName(name)).OfType<ToolBar>())
        {
            int band = compact ? 0 : 1, index = compact ? 1 : 0;
            if (bar.Band != band || bar.BandIndex != index) { bar.Band = band; bar.BandIndex = index; }
        }
        // A row alone in its band spans the strip, so its overflow button sits at the right edge (a tray sizes toolbars to their content).
        double rowWidth = compact ? 0 : Math.Max(0, EditingStrip.ActualWidth - EditingStrip.Padding.Left - EditingStrip.Padding.Right - EditingStrip.BorderThickness.Left - EditingStrip.BorderThickness.Right);
        foreach (var bar in Bars(this)) bar.MinWidth = rowWidth;
    }

    static IEnumerable<ToolBar> Bars(EditingStripView strip) =>
        new[] { "ToolsRow", "ToolsContextRow", "CompareViewControls", "CompareSelectionControls", "TransformRow", "TransformMeasureRow", "RepairControls", "MultiFrameControls", "DiagnosticsRow", "DiagnosticsDisplayRow" }
            .Select(name => strip.FindName(name)).OfType<ToolBar>();

    /// <summary>Items in a closed overflow menu are not measured by layout, so their sizes can be stale (for example measured before the
    /// data context collapsed some of their parts) and they would never return to the row. Re-measure every item, then the row.</summary>
    static void Remeasure(ToolBar bar)
    {
        if (!bar.IsVisible) return;
        foreach (var item in bar.Items.OfType<UIElement>()) { item.InvalidateMeasure(); item.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity)); }
        bar.InvalidateMeasure();
        if (bar.Template?.FindName("PART_ToolBarPanel", bar) is UIElement panel) panel.InvalidateMeasure();
        bar.Dispatcher.BeginInvoke(() => { bar.InvalidateMeasure(); bar.UpdateLayout(); }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    /// <summary>Less common propagation options in one overflow menu.</summary>
    void PropagationMenuClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not CharacterEditorViewModel vm) return;
        var menu = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = PlacementMode.Bottom }; System.Windows.Automation.AutomationProperties.SetName(menu, "Repair propagation menu");
        menu.Items.Add(new MenuItem { Header = "Paste Repair to _Previous Frame", Command = vm.PasteRepairPreviousCommand });
        menu.Items.Add(new MenuItem { Header = vm.IsCapturingRepair ? "_Finish Capture and Copy" : "Start _Capture", Command = vm.ToggleCaptureCommand });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Transfer", IsEnabled = false });
        foreach (var option in CharacterEditorViewModel.TransferModeOptions)
        {
            var item = new MenuItem { Header = option.Label, IsCheckable = true, IsChecked = vm.RepairTransferMode == option.Value };
            if (option.Value == CharacterStudio.Core.RepairTransferMode.ReplayOperation && vm.CopiedRepair is { CanReplay: false } patch)
            { item.IsEnabled = false; item.ToolTip = patch.ReplayRefusal; ToolTipService.SetShowOnDisabled(item, true); }
            item.Click += (_, _) => vm.RepairTransferMode = option.Value; menu.Items.Add(item);
        }
        menu.Items.Add(new Separator()); menu.Items.Add(new MenuItem { Header = "Conflicts", IsEnabled = false });
        foreach (var option in CharacterEditorViewModel.ConflictPolicyOptions)
        {
            var item = new MenuItem { Header = option.Label, IsCheckable = true, IsChecked = vm.PatchConflictPolicy == option.Value }; item.Click += (_, _) => vm.PatchConflictPolicy = option.Value; menu.Items.Add(item);
        }
        var byColor = new MenuItem { Header = "Treat identical colors as equal (visual equivalence)", IsCheckable = true, IsChecked = vm.PatchMatchByColor,
            ToolTip = "Off (default): conflicts compare exact palette indices. On: different indices with the same displayed color count as equal." };
        byColor.Click += (_, _) => vm.PatchMatchByColor = byColor.IsChecked; menu.Items.Add(byColor);
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = vm.LastEditText, IsEnabled = false });
        menu.Items.Add(new MenuItem { Header = "C_lear Copied Repair", Command = vm.ClearCopiedRepairCommand });
        menu.IsOpen = true;
    }

    void ReferencePngClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is not CharacterEditorViewModel vm) return;
        var dialog = new OpenFileDialog { Title = "Reference PNG (read-only)", Filter = "PNG image (*.png)|*.png", CheckFileExists = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) vm.LoadExternalReference(dialog.FileName);
    }
}

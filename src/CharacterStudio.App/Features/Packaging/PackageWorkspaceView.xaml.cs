using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace CharacterStudio.App;

/// <summary>
/// The Package editor's panels: contents tree, the selected item's panel, its properties and the results. Text fields of the item
/// editors commit their drafts when they lose focus or on Enter (one edit each). The panel sizes come from and are saved to the settings;
/// the properties column is hidden while the selection has no properties (localization, groups, no package).
/// </summary>
public partial class PackageWorkspaceView : UserControl
{
    PackageWorkspaceViewModel? model;
    double propertiesWidth;

    public PackageWorkspaceView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as PackageWorkspaceViewModel);
        // drafts are committed when a field loses focus, or on Enter in a single-line field
        AddHandler(LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => { if (e.OriginalSource is TextBox { Tag: "commit" }) Commit(); }), true);
        AddHandler(KeyDownEvent, new KeyEventHandler((_, e) => { if (e.Key == Key.Enter && e.OriginalSource is TextBox { Tag: "commit", AcceptsReturn: false }) Commit(); }), true);
        Layout.SizeChanged += (_, _) => FitPanels();
    }

    /// <summary>True while the properties column is shown.</summary>
    internal bool PropertiesVisible => PropertiesSurface.Visibility == Visibility.Visible;

    void Commit() => (model?.Editor as PackageEditorBase)?.CommitOnce();

    void Attach(PackageWorkspaceViewModel? next)
    {
        if (ReferenceEquals(model, next)) return;
        if (model is not null) { model.PropertyChanged -= OnModelChanged; model.FocusIsOutside = null; }
        model = next;
        if (model is null) return;
        var s = model.Settings;
        TreeColumn.Width = new GridLength(s.PackageTreeWidth); BottomRow.Height = new GridLength(s.PackageBottomHeight);
        propertiesWidth = s.PackagePropertiesWidth;
        model.PropertyChanged += OnModelChanged;
        model.FocusIsOutside = () => !PropertiesPanel.IsKeyboardFocusWithin && !Centre.IsKeyboardFocusWithin;
        ShowProperties();
    }

    void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PackageWorkspaceViewModel.Editor)) ShowProperties();
    }

    void ShowProperties()
    {
        bool show = model?.Editor is not null;
        if (!show && PropertiesVisible && PropertiesColumn.ActualWidth > 0) propertiesWidth = PropertiesColumn.ActualWidth;
        PropertiesSurface.Visibility = PropertiesSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        PropertiesColumn.MinWidth = show ? 200 : 0;
        PropertiesColumn.Width = new GridLength(show ? propertiesWidth : 0);
        PropertiesGap.Width = new GridLength(show ? 6 : 0);
        FitPanels();
    }

    void FitPanels()
    {
        double width = Layout.ActualWidth, height = Layout.ActualHeight;
        if (width <= 0 || height <= 0) return;
        TreeColumn.MaxWidth = Math.Max(TreeColumn.MinWidth, width * 0.26);
        PropertiesColumn.MaxWidth = Math.Max(PropertiesColumn.MinWidth, width * 0.30);
        BottomRow.MaxHeight = Math.Max(BottomRow.MinHeight, height * 0.28);
    }

    void OnSplitterMoved(object sender, DragCompletedEventArgs e)
    {
        if (model is null || !IsLoaded) return;
        if (PropertiesVisible) propertiesWidth = PropertiesColumn.ActualWidth;
        model.SavePanelSizes(TreeColumn.ActualWidth, propertiesWidth, BottomRow.ActualHeight);
    }
}

using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using CharacterRuntime.Core;
using CharacterRuntime.Wpf;
using CharacterStudio.Core.Packaging;
using Microsoft.Win32;

namespace CharacterStudio.App;

/// <summary>The Package workspace layout. Its shortcuts are bound here, so they apply only while the focus is inside the workspace.
/// Text fields commit their drafts when they lose focus or on Enter (one edit each).</summary>
public partial class PackageWorkspaceView : UserControl
{
    PackageWorkspaceViewModel? model;
    AgentStage? previewStage;
    CharacterAgent? previewAgent;

    public static IValueConverter Not { get; } = new NotConverter();
    sealed class NotConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    public PackageWorkspaceView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Attach(DataContext as PackageWorkspaceViewModel);
        // drafts are committed when a field loses focus, or on Enter in a single-line field
        AddHandler(LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((s, e) => { if (e.OriginalSource is TextBox { Tag: "commit" }) Commit(); }), true);
        AddHandler(KeyDownEvent, new KeyEventHandler((s, e) => { if (e.Key == Key.Enter && e.OriginalSource is TextBox { Tag: "commit", AcceptsReturn: false }) Commit(); }), true);
        Layout.SizeChanged += (_, _) => FitPanels();
        Unloaded += (_, _) => ClosePreview();
    }

    void Commit() => (model?.Editor as PackageEditorBase)?.Commit();

    void FitPanels()
    {
        double width = Layout.ActualWidth, height = Layout.ActualHeight;
        if (width <= 0 || height <= 0) return;
        TreeColumn.MaxWidth = Math.Max(TreeColumn.MinWidth, width * 0.24);
        PropertiesColumn.MaxWidth = Math.Max(PropertiesColumn.MinWidth, width * 0.30);
        BottomRow.MaxHeight = Math.Max(BottomRow.MinHeight, height * 0.42);
    }

    void Attach(PackageWorkspaceViewModel? next)
    {
        if (ReferenceEquals(model, next)) return;
        if (model is not null) model.PropertyChanged -= OnModelChanged;
        model = next;
        InputBindings.Clear();
        if (model is null) return;
        var s = model.Settings;
        TreeColumn.Width = new GridLength(s.PackageTreeWidth); PropertiesColumn.Width = new GridLength(s.PackagePropertiesWidth); BottomRow.Height = new GridLength(s.PackageBottomHeight);
        model.PropertyChanged += OnModelChanged;
        model.PickOpenPath = PickOpen;
        model.PickSavePath = PickSave;
        model.PickFiles = PickFiles;
        model.UnsavedPrompt = AskUnsaved;
        model.Confirm = (message, title) => MessageBox.Show(Window.GetWindow(this), message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
        model.Ask = (message, title) => MessageBox.Show(Window.GetWindow(this), message, title, MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch
        { MessageBoxResult.Yes => true, MessageBoxResult.No => false, _ => null };
        model.FocusIsOutside = () => !PropertiesPanel.IsKeyboardFocusWithin && !Centre.IsKeyboardFocusWithin;
        Bind(model.NewCommand, Key.N, ModifierKeys.Control);
        Bind(model.OpenCommand, Key.O, ModifierKeys.Control);
        Bind(model.SaveCommand, Key.S, ModifierKeys.Control);
        Bind(model.SaveAsCommand, Key.S, ModifierKeys.Control | ModifierKeys.Shift);
        Bind(model.BuildCommand, Key.B, ModifierKeys.Control);
        Bind(model.ValidateDeepCommand, Key.F7);
        ShowCentre();
    }

    void Bind(ICommand command, Key key, ModifierKeys modifiers = ModifierKeys.None) => InputBindings.Add(new KeyBinding(command, key, modifiers));

    void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PackageWorkspaceViewModel.Centre) or nameof(PackageWorkspaceViewModel.HasDocument): ShowCentre(); break;
            case nameof(PackageWorkspaceViewModel.SelectedItem) or nameof(PackageWorkspaceViewModel.SelectedBytes): ShowItem(); break;
            case nameof(PackageWorkspaceViewModel.LocalizationColumns): BuildLocalizationColumns(); break;
        }
    }

    void ShowCentre()
    {
        var c = model?.Centre ?? PackageCentreKind.Empty;
        EmptyHint.Visibility = c == PackageCentreKind.Empty ? Visibility.Visible : Visibility.Collapsed;
        GroupHint.Visibility = c == PackageCentreKind.Group ? Visibility.Visible : Visibility.Collapsed;
        MetadataPanel.Visibility = c == PackageCentreKind.Metadata ? Visibility.Visible : Visibility.Collapsed;
        CharacterPanel.Visibility = c == PackageCentreKind.Character ? Visibility.Visible : Visibility.Collapsed;
        ScriptPanel.Visibility = c == PackageCentreKind.Script ? Visibility.Visible : Visibility.Collapsed;
        ResourcePanel.Visibility = c == PackageCentreKind.Resource ? Visibility.Visible : Visibility.Collapsed;
        LocalizationPanel.Visibility = c == PackageCentreKind.Localization ? Visibility.Visible : Visibility.Collapsed;
        ShowItem();
        if (c == PackageCentreKind.Localization) BuildLocalizationColumns();
    }

    // ─────────────── character preview (the runtime's WPF stage) and images ───────────────

    void ShowItem()
    {
        ClosePreview();
        ResourceImage.Source = null;
        if (model?.SelectedItem is PackageCharacter && model.SelectedCharacterInfo is { } info)
        {
            try
            {
                // the runtime's own WPF stage, scaled down to the panel (the character keeps its canvas size inside it)
                previewStage = new AgentStage { Width = info.Width, Height = info.Height };
                previewAgent = previewStage.Host.Create(info.Source, new AgentOptions { Idle = new IdleOptions(Enabled: false), InitialPosition = new AgentPoint(0, 0) });
                previewStage.Add(previewAgent);
                previewAgent.Show(fast: true);
                PreviewHost.Content = new Viewbox { Child = previewStage, Stretch = System.Windows.Media.Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { ClosePreview(); model.Status = "The character cannot be previewed: " + ex.Message; }
        }
        if (model?.SelectedItem is PackageResource r && PackageAssets.IsImage(r.Type))
        {
            try
            {
                var image = new BitmapImage();
                image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = new MemoryStream(r.Bytes.ToArray()); image.EndInit(); image.Freeze();
                ResourceImage.Source = image;
            }
            catch (Exception ex) when (ex is NotSupportedException or FileFormatException or IOException or InvalidOperationException) { model.Status = "The image cannot be shown: " + ex.Message; }
        }
    }

    void OnAnimationSelected(object sender, SelectionChangedEventArgs e)
    {
        if (previewAgent is null || AnimationList.SelectedItem is not string animation) return;
        try { previewAgent.StopAll(); previewAgent.Play(animation); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { if (model is not null) model.Status = $"Cannot play {animation}: {ex.Message}"; }
    }

    void ClosePreview()
    {
        PreviewHost.Content = null;
        previewStage?.Dispose(); previewStage = null; previewAgent = null;
    }

    // ─────────────── tree, diagnostics, localization ───────────────

    void OnTreeSelection(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (model is not null && e.NewValue is PackageTreeNode node && !ReferenceEquals(model.SelectedNode, node)) model.SelectedNode = node;
    }

    void OnTreeKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete && model?.RemoveCommand.CanExecute(null) == true) { model.RemoveCommand.Execute(null); e.Handled = true; }
        if (e.Key == Key.Enter && model?.OpenScriptCommand.CanExecute(null) == true) { model.OpenScriptCommand.Execute(null); e.Handled = true; }
    }

    void OnDiagnosticSelected(object sender, SelectionChangedEventArgs e)
    {
        if (DiagnosticGrid.SelectedItem is PackageDiagnosticRow row && row.Diagnostic.Item is { } key) model?.Select(key);
    }

    void OnDiagnosticDoubleClick(object sender, MouseButtonEventArgs e) => model?.Navigate(DiagnosticGrid.SelectedItem as PackageDiagnosticRow);

    void BuildLocalizationColumns()
    {
        if (model is null) return;
        LocalizationGrid.Columns.Clear();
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
        if (MessageBox.Show(Window.GetWindow(this), $"There is no {(language.Length == 0 ? "language-neutral" : language)} variant of {row.Id}. Create it as a copy to translate?",
            "Localization", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            model.AddVariant(row, language);
        static bool Same(string? a, string b) => b.Length == 0 ? a is null : a is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    void OnSplitterMoved(object sender, DragCompletedEventArgs e)
    {
        if (model is null || !IsLoaded) return;
        model.SavePanelSizes(TreeColumn.ActualWidth, PropertiesColumn.ActualWidth, BottomRow.ActualHeight);
    }

    // ─────────────── dialogs ───────────────

    string? PickOpen()
    {
        var dialog = new OpenFileDialog { Title = "Open CharacterPack", Filter = "CharacterPack (*.charpack)|*.charpack|All files (*.*)|*.*", CheckFileExists = true,
            InitialDirectory = DialogFolders.ForOpen(Path.GetDirectoryName(model?.Document?.FilePath)) };
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
    }

    string? PickSave(string title, string fileName, string? folder)
    {
        var dialog = new SaveFileDialog { Title = title, Filter = "CharacterPack (*.charpack)|*.charpack", DefaultExt = PackageFiles.Extension, AddExtension = true, FileName = fileName,
            InitialDirectory = DialogFolders.ForOutput(folder) };
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
    }

    string[] PickFiles(string title, string filter, bool multiple)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true, Multiselect = multiple,
            InitialDirectory = DialogFolders.ForOpen(Path.GetDirectoryName(model?.Document?.FilePath)) };
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileNames : [];
    }

    Task<UnsavedChoice> AskUnsaved(string title)
    {
        var answer = MessageBox.Show(Window.GetWindow(this), $"The package {title} has unsaved changes.\nYes: Save.\nNo: Discard the changes.\nCancel: Keep it open.",
            "Unsaved package — Save / Discard / Cancel", MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        return Task.FromResult(answer switch { MessageBoxResult.Yes => UnsavedChoice.Save, MessageBoxResult.No => UnsavedChoice.Discard, _ => UnsavedChoice.Cancel });
    }
}

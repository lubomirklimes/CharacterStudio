using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>One GIF row in the Select step (wraps its editable settings).</summary>
public sealed class BatchRow : INotifyPropertyChanged
{
    readonly Action changed;
    public BatchRow(BatchFileSettings settings, BatchSource source, BitmapSource? thumbnail, bool nameExists, Action changed)
    { Settings = settings; Source = source; Thumbnail = thumbnail; this.nameExists = nameExists; this.changed = changed; }
    bool nameExists; string notes = "";
    public BatchFileSettings Settings { get; }
    public BatchSource Source { get; }
    public BitmapSource? Thumbnail { get; }
    public string FileName => Source.FileName;
    public int Frames => Source.Gif.Frames.Count;
    public string DurationText => $"{Source.TotalMs} ms";
    public string SizeText => $"{Source.Gif.Width}×{Source.Gif.Height}";
    public bool Include { get => Settings.Include; set { if (Settings.Include == value) return; Settings.Include = value; Raise(); changed(); } }
    public string Name { get => Settings.Name; set { if (Settings.Name == value) return; Settings.Name = value.Trim(); Raise(); changed(); } }
    public bool Replace { get => Settings.Replace; set { if (Settings.Replace == value) return; Settings.Replace = value; Raise(); Raise(nameof(ActionText)); changed(); } }
    public bool NameExists { get => nameExists; set { if (nameExists == value) return; nameExists = value; Raise(); Raise(nameof(ActionText)); } }
    public string ActionText => !Include ? "Excluded" : NameExists ? Replace ? "" : "Name exists:" : "New";
    public string NotesText { get => notes; set { if (notes == value) return; notes = value; Raise(); } }
    public event PropertyChangedEventHandler? PropertyChanged;
    void Raise([CallerMemberName] string? name = null) { PropertyChanged?.Invoke(this, new(name)); if (name is nameof(Include) or nameof(Name)) PropertyChanged?.Invoke(this, new(nameof(ActionText))); }
}

/// <summary>A Review step row.</summary>
public sealed record BatchReviewRow(string Name, string Action, int Frames, string Timing, string Scale, string Colors, int Halo, string Checks)
{ public override string ToString() => $"{Name}, {Action}"; }
/// <summary>A Compare-all tile.</summary>
public sealed record BatchCompareTile(string Name, BitmapSource Image);

// Import Animations from Folder: Select → Alignment → Image processing → Review & import. Planning runs in the background
// (BatchImportService); the import itself is one Undo step (CharacterEditorViewModel.ImportAnimationBatchAsync).
public partial class BatchImportWindow : Window
{
    readonly CharacterEditorViewModel model;
    readonly ProjectDocument project;
    BatchImportSettings settings;
    List<BatchSource> sources = [];
    readonly ObservableCollection<BatchRow> rows = [];
    BatchPlan? plan;
    readonly DispatcherTimer replanTimer = new() { Interval = TimeSpan.FromMilliseconds(350) };
    readonly DispatcherTimer playTimer = new();
    readonly SemaphoreSlim planGate = new(1, 1);
    CancellationTokenSource? planWork;
    bool loading = true, freshSettings;
    long planVersion;

    public BatchImportWindow(CharacterEditorViewModel model)
    {
        this.model = model;
        project = model.EditableProject ?? throw new InvalidOperationException("Open an editable project to import animations.");
        InitializeComponent();
        var meta = project.Model.Metadata;
        freshSettings = project.Model.ImportSettings == null;
        settings = BatchImportSettings.FromJson(project.Model.ImportSettings) ?? new BatchImportSettings
        {
            CanvasWidth = Math.Max(meta.Width, (ushort)200), CanvasHeight = Math.Max(meta.Height, (ushort)200),
            CharacterHeight = Math.Min(200, Math.Max(meta.Width, meta.Height) * 4 / 5),
        };
        if (project.Model.ImportSettings == null) { settings.AnchorX = settings.CanvasWidth / 2; settings.AnchorY = settings.CanvasHeight - 6; }
        FileList.ItemsSource = rows;
        replanTimer.Tick += async (_, _) => { replanTimer.Stop(); await ReplanAsync(); };
        playTimer.Tick += (_, _) => AdvancePreview();
        Closed += (_, _) => { replanTimer.Stop(); playTimer.Stop(); planWork?.Cancel(); };
        ShowSettings();
        Loaded += async (_, _) =>
        {
            loading = false;
            if (Directory.Exists(settings.SourceFolder)) await LoadFolderAsync(settings.SourceFolder);
            else ChooseFolderClick(this, new RoutedEventArgs());
        };
        UpdateStepButtons();
    }

    // ---- Steps ----
    int Step => Step1.IsChecked == true ? 0 : Step2.IsChecked == true ? 1 : Step3.IsChecked == true ? 2 : 3;
    void StepChanged(object sender, RoutedEventArgs e)
    {
        if (SelectPanel == null) return;
        SelectPanel.Visibility = Step == 0 ? Visibility.Visible : Visibility.Collapsed;
        AlignPanel.Visibility = Step == 1 ? Visibility.Visible : Visibility.Collapsed;
        ProcessPanel.Visibility = Step == 2 ? Visibility.Visible : Visibility.Collapsed;
        ReviewPanel.Visibility = Step == 3 ? Visibility.Visible : Visibility.Collapsed;
        if (Step != 1) PlayToggle.IsChecked = false;
        UpdateStepButtons(); ShowPlan();
    }
    void UpdateStepButtons() { if (BackButton == null) return; BackButton.IsEnabled = Step > 0; NextButton.IsEnabled = Step < 3; }
    void BackClick(object sender, RoutedEventArgs e) => SetStep(Step - 1);
    void NextClick(object sender, RoutedEventArgs e) => SetStep(Step + 1);
    void SetStep(int step) { var buttons = new[] { Step1, Step2, Step3, Step4 }; buttons[Math.Clamp(step, 0, 3)].IsChecked = true; }
    /// <summary>Selects a step (also used by automation).</summary>
    public void ShowStep(int step) => SetStep(step);

    // ---- Select ----
    void ChooseFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder with animated GIFs", InitialDirectory = Directory.Exists(settings.SourceFolder) ? settings.SourceFolder : null };
        if (dialog.ShowDialog(this) == true) _ = LoadFolderAsync(dialog.FolderName);
    }
    /// <summary>Discovers the GIFs of a folder (also used by automation and tests).</summary>
    public async Task LoadFolderAsync(string folder)
    {
        StatusText.Text = "Reading GIFs…"; ImportButton.IsEnabled = false;
        try
        {
            var (found, errors, images) = await Task.Run(() => BatchImportService.Discover(folder));
            sources = found;
            var existing = project.Model.Animations.Select(a => a.Name).ToList();
            settings = BatchImportService.Reconcile(settings, folder, sources, existing);
            if (freshSettings)
            {
                // First import into this character: artwork already drawn on its canvas keeps its size, placement and palette.
                var meta = project.Model.Metadata;
                var (keepSource, keepPalette) = BatchImportService.SuggestSourceDefaults(sources, meta.Width, meta.Height, meta.Palette, meta.TransparentIndex);
                settings.KeepSourceScale = keepSource; if (keepPalette) settings.Palette = PaletteStrategy.KeepCurrent;
                if (keepSource) { settings.CanvasWidth = meta.Width; settings.CanvasHeight = meta.Height; }
            }
            FolderText.Text = $"{folder} · {sources.Count} GIFs" + (errors.Count > 0 ? $" · {errors.Count} unreadable" : ""); FolderText.ToolTip = string.Join("\n", errors);
            rows.Clear();
            foreach (var file in settings.Files)
            {
                var source = sources.First(s => s.FileName.Equals(file.File, StringComparison.OrdinalIgnoreCase));
                rows.Add(new BatchRow(file, source, Thumbnail(source.Gif.Frames[0].Image, 64), existing.Any(n => n.Equals(file.Name, StringComparison.OrdinalIgnoreCase)), RowChanged));
            }
            ImagesExpander.Visibility = images.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ImagesHeader.Text = $"{images.Count} PNG image(s) are not animations and are not imported";
            ImagesText.Text = string.Join(", ", images.Select(System.IO.Path.GetFileName));
            settings.States = BatchImportService.SuggestStates(settings, project);
            ShowSettings(); SchedulePlan();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { StatusText.Text = "Cannot read the folder: " + ex.Message; }
    }
    void RowChanged()
    {
        var existing = project.Model.Animations.Select(a => a.Name).ToList();
        foreach (var row in rows) row.NameExists = existing.Any(n => n.Equals(row.Name, StringComparison.OrdinalIgnoreCase));
        settings.States = BatchImportService.SuggestStates(settings, project); StateList.ItemsSource = settings.States;
        RefreshPickers(); SchedulePlan();
    }
    void SelectAllClick(object sender, RoutedEventArgs e) { foreach (var row in rows) row.Include = true; }
    void SelectNoneClick(object sender, RoutedEventArgs e) { foreach (var row in rows) row.Include = false; }

    // ---- Settings <-> controls ----
    void ShowSettings()
    {
        loading = true;
        try
        {
            KeepSourceOption.IsChecked = settings.KeepSourceScale; ShowGeometryMode();
            HeightInput.Text = settings.CharacterHeight.ToString(); CanvasWInput.Text = settings.CanvasWidth.ToString(); CanvasHInput.Text = settings.CanvasHeight.ToString();
            AnchorXInput.Text = settings.AnchorX.ToString(); AnchorYInput.Text = settings.AnchorY.ToString();
            (settings.Method == ScaleMethod.Smooth ? SmoothOption : NearestOption).IsChecked = true; OutlineOption.IsChecked = settings.PreserveOutline;
            var c = settings.Cleanup;
            CleanupOption.IsChecked = c.Enabled; ToleranceInput.Text = c.Tolerance.ToString(); BorderOption.IsChecked = c.BorderConnectedOnly;
            DefringeInput.Text = c.DefringePasses.ToString(); FringeInput.Text = c.FringeTolerance.ToString(); DarkenOption.IsChecked = c.DarkenEdges; SpeckInput.Text = c.SpeckMaxPixels.ToString();
            (settings.Palette == PaletteStrategy.Rebuild ? RebuildPaletteOption : KeepPaletteOption).IsChecked = true;
            DitherSlider.Value = Math.Round(settings.Dither * 100); DitherText.Text = $"{DitherSlider.Value:0}%";
            RemoveUnusedOption.IsChecked = settings.RemoveUnusedImages; ReplaceStatesOption.IsChecked = settings.ReplaceStates;
            StateList.ItemsSource = settings.States;
            RefreshPickers();
        }
        finally { loading = false; }
    }
    void RefreshPickers()
    {
        bool was = loading; loading = true;
        try
        {
            var names = settings.Files.Where(f => f.Include).Select(f => f.Name).ToList();
            string? master = settings.Files.FirstOrDefault(f => f.File.Equals(settings.MasterFile, StringComparison.OrdinalIgnoreCase))?.Name;
            MasterPicker.ItemsSource = names; MasterPicker.SelectedItem = master;
            string? align = AlignPicker.SelectedItem as string, process = ProcessPicker.SelectedItem as string;
            AlignPicker.ItemsSource = names; AlignPicker.SelectedItem = names.Contains(align ?? "") ? align : master ?? names.FirstOrDefault();
            ProcessPicker.ItemsSource = names; ProcessPicker.SelectedItem = names.Contains(process ?? "") ? process : master ?? names.FirstOrDefault();
            ShowAnimationSettings();
        }
        finally { loading = was; }
    }
    static int Int(TextBox box, int fallback, int min, int max) => int.TryParse(box.Text, out int v) ? Math.Clamp(v, min, max) : fallback;
    /// <summary>Canvas and character sizes follow the authoring limit; anchors and offsets may lie up to one canvas outside it.</summary>
    const int MaxSize = ProjectDocument.MaxAuthoringDimension;
    void ShowGeometryMode()
    {
        bool keep = KeepSourceOption.IsChecked == true;
        foreach (var control in new Control[] { MasterPicker, MasterFrameSlider, HeightInput, AnchorXInput, AnchorYInput, NearestOption, SmoothOption, OutlineOption, ReferencePicker, ScaleInput }) control.IsEnabled = !keep;
    }
    void ReadSettings()
    {
        settings.KeepSourceScale = KeepSourceOption.IsChecked == true; ShowGeometryMode();
        settings.CharacterHeight = Int(HeightInput, settings.CharacterHeight, 8, MaxSize);
        settings.CanvasWidth = Int(CanvasWInput, settings.CanvasWidth, 1, MaxSize); settings.CanvasHeight = Int(CanvasHInput, settings.CanvasHeight, 1, MaxSize);
        settings.AnchorX = Int(AnchorXInput, settings.AnchorX, -MaxSize, 2 * MaxSize); settings.AnchorY = Int(AnchorYInput, settings.AnchorY, -MaxSize, 2 * MaxSize);
        settings.Method = SmoothOption.IsChecked == true ? ScaleMethod.Smooth : ScaleMethod.Nearest; settings.PreserveOutline = OutlineOption.IsChecked == true;
        settings.Cleanup = new(CleanupOption.IsChecked == true, Int(ToleranceInput, settings.Cleanup.Tolerance, 0, 255), BorderOption.IsChecked == true,
            Int(DefringeInput, settings.Cleanup.DefringePasses, 0, 4), Int(FringeInput, settings.Cleanup.FringeTolerance, 0, 255), DarkenOption.IsChecked == true, Int(SpeckInput, settings.Cleanup.SpeckMaxPixels, 0, 10000));
        settings.Palette = KeepPaletteOption.IsChecked == true ? PaletteStrategy.KeepCurrent : PaletteStrategy.Rebuild;
        settings.Dither = DitherSlider.Value / 100.0;
        settings.RemoveUnusedImages = RemoveUnusedOption.IsChecked == true; settings.ReplaceStates = ReplaceStatesOption.IsChecked == true;
    }
    void GeometryChanged(object sender, RoutedEventArgs e) { if (ReferenceEquals(sender, KeepSourceOption)) ShowGeometryMode(); if (!loading) SchedulePlan(); }
    void CleanupChanged(object sender, RoutedEventArgs e) { if (!loading) SchedulePlan(); }
    void PaletteChanged(object sender, RoutedEventArgs e) { if (!loading) SchedulePlan(); }
    void DitherChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { if (DitherText != null) DitherText.Text = $"{DitherSlider.Value:0}%"; if (!loading) SchedulePlan(); }
    void MasterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || MasterPicker.SelectedItem is not string name) return;
        settings.MasterFile = settings.Files.First(f => f.Name == name).File; settings.MasterFrame = 0; SchedulePlan();
    }
    void MasterFrameChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { if (loading) return; settings.MasterFrame = (int)MasterFrameSlider.Value; SchedulePlan(); }

    // Per-animation geometry of the animation chosen in the alignment picker.
    BatchFileSettings? AlignFile => AlignPicker?.SelectedItem is string name ? settings.Files.FirstOrDefault(f => f.Include && f.Name == name) : null;
    void ShowAnimationSettings()
    {
        bool was = loading; loading = true;
        try
        {
            var file = AlignFile; PerAnimation.IsEnabled = file != null;
            SelectedAnimationHead.Text = file == null ? "Animation" : $"Animation · {file.Name}";
            ReferencePicker.SelectedIndex = file?.Reference switch { ScaleReference.VisibleHeight => 1, ScaleReference.VisibleWidth => 2, ScaleReference.SourceSize => 3, _ => 0 };
            ScaleInput.Text = Math.Round((file?.ScaleAdjust ?? 1) * 100).ToString(); OffsetXInput.Text = (file?.OffsetX ?? 0).ToString(); OffsetYInput.Text = (file?.OffsetY ?? 0).ToString();
            ReferenceFrameInput.Text = ((file?.ReferenceFrame ?? 0) + 1).ToString();
        }
        finally { loading = was; }
    }
    void AnimationGeometryChanged(object sender, RoutedEventArgs e)
    {
        if (loading || AlignFile is not { } file) return;
        file.Reference = ReferencePicker.SelectedIndex switch { 1 => ScaleReference.VisibleHeight, 2 => ScaleReference.VisibleWidth, 3 => ScaleReference.SourceSize, _ => null };
        file.ScaleAdjust = Int(ScaleInput, (int)Math.Round(file.ScaleAdjust * 100), 10, 400) / 100.0;
        file.OffsetX = Int(OffsetXInput, file.OffsetX, -MaxSize, MaxSize); file.OffsetY = Int(OffsetYInput, file.OffsetY, -MaxSize, MaxSize);
        file.ReferenceFrame = Int(ReferenceFrameInput, file.ReferenceFrame + 1, 1, 1024) - 1;
        SchedulePlan();
    }
    void AlignSelectionChanged(object sender, SelectionChangedEventArgs e) { if (loading) return; ShowAnimationSettings(); previewFrame = 0; ShowPlan(); }
    void ProcessSelectionChanged(object sender, SelectionChangedEventArgs e) { if (!loading) ShowProcessPreview(); }
    void ProcessFrameChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { if (!loading) ShowProcessPreview(); }
    void CompareChanged(object sender, RoutedEventArgs e)
    {
        bool compare = CompareToggle.IsChecked == true;
        CompareView.Visibility = compare ? Visibility.Visible : Visibility.Collapsed; AlignPreview.Visibility = compare ? Visibility.Collapsed : Visibility.Visible;
        PlayBar.Visibility = compare ? Visibility.Collapsed : Visibility.Visible; ShowPlan();
    }

    // ---- Planning ----
    void SchedulePlan() { replanTimer.Stop(); replanTimer.Start(); StatusText.Text = "Updating preview…"; }
    async Task ReplanAsync()
    {
        if (sources.Count == 0) return;
        ReadSettings();
        long version = ++planVersion; planWork?.Cancel(); var cts = planWork = new CancellationTokenSource();
        var snapshot = BatchImportSettings.FromJson(settings.ToJson())!;
        await planGate.WaitAsync();
        try
        {
            if (version != planVersion) return;
            var result = await Task.Run(() => BatchImportService.Plan(snapshot, sources, project, cts.Token), cts.Token);
            if (version != planVersion) return;
            plan = result;
            int warnings = plan.Items.Count(i => i.Warnings.Count > 0);
            StatusText.Text = $"{plan.Items.Count} animations · {plan.Items.Sum(i => i.Rendered.Count)} frames · {plan.Quality}" + (warnings > 0 ? $" · {warnings} with checks to review" : "");
            ImportButton.IsEnabled = true;
            foreach (var row in rows)
            {
                var item = plan.Items.FirstOrDefault(i => i.Settings == row.Settings || i.Settings.File == row.Settings.File);
                row.NotesText = item != null ? string.Join(" · ", item.Warnings) : string.Join(" · ", row.Source.SourceIssues);
            }
            ShowPlan();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException)
        { plan = null; ImportButton.IsEnabled = false; StatusText.Text = ex.Message; }
        finally { planGate.Release(); }
    }
    /// <summary>Waits until the current settings are planned (automation and tests).</summary>
    public async Task<BatchPlan?> PlanNowAsync() { replanTimer.Stop(); await ReplanAsync(); return plan; }

    // ---- Previews ----
    int previewFrame;
    BatchItemPlan? ItemNamed(object? name) => name is string n ? plan?.Items.FirstOrDefault(i => i.Settings.Name == n) : null;
    void ShowPlan()
    {
        if (plan == null) return;
        var master = plan.Items.FirstOrDefault(i => i.Settings.File.Equals(settings.MasterFile, StringComparison.OrdinalIgnoreCase)) ?? plan.Items[0];
        bool was = loading; loading = true;
        try { MasterFrameSlider.Maximum = master.Rendered.Count - 1; MasterFrameSlider.Value = Math.Clamp(settings.MasterFrame, 0, master.Rendered.Count - 1); }
        finally { loading = was; }
        MasterFrameText.Text = $"{(int)MasterFrameSlider.Value + 1}/{master.Rendered.Count}";
        if (Step == 1)
        {
            if (CompareToggle.IsChecked == true)
                CompareList.ItemsSource = plan.Items.Select(i => new BatchCompareTile(i.Settings.Name, ToBitmap(Ground(i.Rendered[Math.Clamp(i.Settings.ReferenceFrame, 0, i.Rendered.Count - 1)])))).ToList();
            else ShowAlignment(master);
        }
        if (Step == 2) ShowProcessPreview();
        if (Step == 3) ShowReview();
    }
    void ShowAlignment(BatchItemPlan master)
    {
        var item = ItemNamed(AlignPicker.SelectedItem) ?? master;
        int w = settings.CanvasWidth, h = settings.CanvasHeight;
        AlignStage.Width = w; AlignStage.Height = h; GhostImage.Width = AlignImage.Width = w; GhostImage.Height = AlignImage.Height = h;
        GhostImage.Source = ReferenceEquals(item, master) ? null : ToBitmap(master.Rendered[Math.Clamp(settings.MasterFrame, 0, master.Rendered.Count - 1)]);
        previewFrame = Math.Clamp(previewFrame, 0, item.Rendered.Count - 1);
        AlignImage.Source = ToBitmap(item.Rendered[previewFrame]);
        bool was = loading; loading = true; try { FrameSlider.Maximum = item.Rendered.Count - 1; FrameSlider.Value = previewFrame; } finally { loading = was; }
        FrameText.Text = $"Frame {previewFrame + 1} of {item.Rendered.Count}";
        Guides.Children.Clear(); Guides.Width = w; Guides.Height = h;
        void Line(double x1, double y1, double x2, double y2, Brush brush) => Guides.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = brush, StrokeThickness = 0.5, StrokeDashArray = [4, 3] });
        if (!settings.KeepSourceScale) { Line(0, settings.AnchorY + 0.5, w, settings.AnchorY + 0.5, Brushes.SteelBlue); Line(settings.AnchorX + 0.5, 0, settings.AnchorX + 0.5, h, Brushes.SteelBlue); } // no anchor when GIFs keep their placement
        var union = item.Transform.Map(item.Source.Metrics.Union);
        Guides.Children.Add(new Rectangle { Width = Math.Max(1, union.Width), Height = Math.Max(1, union.Height), Stroke = item.Clipped ? Brushes.Firebrick : Brushes.SeaGreen, StrokeThickness = 0.5 });
        Canvas.SetLeft(Guides.Children[^1], union.Left); Canvas.SetTop(Guides.Children[^1], union.Top);
        AnimationGeometryText.Text = $"Scale {item.Transform.Scale:0.000} ({item.Reference}) · visible area {union}" + (item.Clipped ? $" · clipped" : "") + (Math.Abs(item.ScaleVersusAuto - 1) > 0.001 ? $" · {item.ScaleVersusAuto:P0} of automatic" : "");
    }
    void PlayChanged(object sender, RoutedEventArgs e)
    {
        PlayToggle.Content = PlayToggle.IsChecked == true ? "❚❚" : "▶";
        if (PlayToggle.IsChecked == true) AdvancePreview(); else playTimer.Stop();
    }
    void AdvancePreview()
    {
        playTimer.Stop();
        var item = ItemNamed(AlignPicker.SelectedItem); if (item == null || PlayToggle.IsChecked != true) return;
        previewFrame = (previewFrame + 1) % item.Rendered.Count; ShowPlan();
        int ticks = GifTiming.ToTicks(item.Source.Gif.Frames[previewFrame].DelayCentiseconds, GifTiming.BrowserMinimumCentiseconds);
        playTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(10, ticks * 10)); playTimer.Start();
    }
    void FrameSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { if (loading) return; previewFrame = (int)FrameSlider.Value; ShowPlan(); }

    void ShowProcessPreview()
    {
        if (plan == null || ItemNamed(ProcessPicker.SelectedItem) is not { } item) return;
        bool was = loading; loading = true; try { ProcessFrameSlider.Maximum = item.Rendered.Count - 1; } finally { loading = was; }
        int frame = (int)Math.Clamp(ProcessFrameSlider.Value, 0, item.Rendered.Count - 1);
        ProcessFrameText.Text = $"Frame {frame + 1} of {item.Rendered.Count}";
        var before = Crop(item.Source.Gif.Frames[frame].Image, item.Source.Metrics.Union);
        BeforeChecker.Source = ToBitmap(before); BeforeWhite.Source = ToBitmap(before, 0xFFFFFF); BeforeBlack.Source = ToBitmap(before, 0x000000);
        var mapped = Mapped(item.Rendered[frame]); var union = item.Transform.Map(item.Source.Metrics.Union);
        var after = Crop(mapped, new(Math.Max(0, union.Left), Math.Max(0, union.Top), Math.Min(mapped.Width, union.Right), Math.Min(mapped.Height, union.Bottom)));
        AfterChecker.Source = ToBitmap(after); AfterWhite.Source = ToBitmap(after, 0xFFFFFF); AfterBlack.Source = ToBitmap(after, 0x000000);
        PaletteSwatches.ItemsSource = plan.Palette.Select(Swatch).ToArray();
        var (exact, approx, max, halo) = plan.Mapping[item];
        PaletteText.Text = $"{plan.Quality}\n{item.Settings.Name}: {exact * 100.0 / Math.Max(1, exact + approx):0.#}% of pixels exact, largest difference {max}; {halo} rim pixels; background {item.Source.Cleanup.Removed:N0} px, defringed {item.Source.Cleanup.Defringed:N0}, darkened {item.Source.Cleanup.Darkened:N0}, specks {item.Source.Cleanup.Specks:N0}.";
    }
    RgbaBitmap Mapped(RgbaBitmap rendered)
    {
        var mapper = new PaletteMapper(plan!.Palette, project.Model.Metadata.TransparentIndex);
        var m = settings.Dither > 0 ? mapper.MapDithered(rendered, settings.Dither) : mapper.Map(rendered);
        var rgba = new byte[rendered.Width * rendered.Height * 4]; byte key = project.Model.Metadata.TransparentIndex;
        for (int i = 0; i < m.Indices.Length; i++) { if (m.Indices[i] == key) continue; uint c = plan.Palette[m.Indices[i]]; rgba[i * 4] = (byte)(c >> 16); rgba[i * 4 + 1] = (byte)(c >> 8); rgba[i * 4 + 2] = (byte)c; rgba[i * 4 + 3] = 255; }
        return new RgbaBitmap(rendered.Width, rendered.Height, rgba);
    }

    void ShowReview()
    {
        if (plan == null) return;
        ReviewList.ItemsSource = plan.Items.Select(i =>
        {
            var (exact, approx, max, halo) = plan.Mapping[i];
            int ms = i.Rendered.Count == 0 ? 0 : i.Source.Gif.Frames.Sum(f => GifTiming.ToTicks(f.DelayCentiseconds, GifTiming.BrowserMinimumCentiseconds) * 10);
            string timing = i.Source.ZeroDelayFrames > 0 ? $"{ms} ms ({i.Source.ZeroDelayFrames} adjusted)" : $"{ms} ms (exact)";
            var checks = i.Warnings.ToList(); if (max > 48) checks.Add($"Palette difference up to {max}");
            return new BatchReviewRow(i.Settings.Name, i.Action, i.Rendered.Count, timing, $"{i.Transform.Scale:0.00}×" + (i.Clipped ? " ✂" : ""),
                $"{exact * 100.0 / Math.Max(1, exact + approx):0.#}% exact · max {max}", halo, checks.Count == 0 ? "OK" : string.Join(" · ", checks));
        }).ToList();
        var meta = project.Model.Metadata; var request = plan.Request;
        int replaced = plan.Items.Count(i => i.ReplaceIndex >= 0);
        int states = settings.States.Count(s => s.Apply);
        ProjectSummaryText.Text = $"{plan.Items.Count - replaced} new, {replaced} replaced animations · canvas {meta.Width}×{meta.Height} → {request.CanvasWidth}×{request.CanvasHeight} · "
            + (request.Palette != null ? "palette rebuilt (existing images remapped)" : "current palette kept") + $" · {states} state mapping(s). One Undo step. Settings are saved in the project, never in the compiled ACS.";
    }

    // ---- Import ----
    async void ImportClick(object sender, RoutedEventArgs e)
    {
        ImportButton.IsEnabled = false; StatusText.Text = "Planning…";
        var current = await PlanNowAsync();
        if (current == null) { ImportButton.IsEnabled = plan != null; return; }
        StatusText.Text = "Importing…";
        if (await model.ImportAnimationBatchAsync(current.Request)) { DialogResult = true; return; }
        StatusText.Text = model.StructureStatus; ImportButton.IsEnabled = true;
    }

    // ---- Bitmap helpers ----
    static RgbaBitmap Crop(RgbaBitmap image, BoundsRect r)
    {
        if (r.IsEmpty) return image;
        var src = image.ToArray(); var dst = new byte[r.Width * r.Height * 4];
        for (int y = 0; y < r.Height; y++) Array.Copy(src, ((r.Top + y) * image.Width + r.Left) * 4, dst, y * r.Width * 4, r.Width * 4);
        return new RgbaBitmap(r.Width, r.Height, dst);
    }
    RgbaBitmap Ground(RgbaBitmap image)
    {
        var p = image.ToArray(); int y = Math.Clamp(settings.AnchorY, 0, image.Height - 1);
        for (int x = 0; x < image.Width; x += 2) { int i = (y * image.Width + x) * 4; if (p[i + 3] == 0) { p[i] = 0x50; p[i + 1] = 0x80; p[i + 2] = 0xC0; p[i + 3] = 255; } }
        return new RgbaBitmap(image.Width, image.Height, p);
    }
    static BitmapSource ToBitmap(RgbaBitmap image, int? background = null)
    {
        var p = image.ToArray();
        for (int i = 0; i < p.Length; i += 4)
        {
            if (background is int bg && p[i + 3] < 128) { p[i] = (byte)(bg >> 16); p[i + 1] = (byte)(bg >> 8); p[i + 2] = (byte)bg; p[i + 3] = 255; }
            (p[i], p[i + 2]) = (p[i + 2], p[i]);
        }
        var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgra32, null, p, image.Width * 4); bitmap.Freeze(); return bitmap;
    }
    static BitmapSource? Thumbnail(RgbaBitmap image, int size)
    {
        double scale = Math.Min(1.0, (double)size / Math.Max(image.Width, image.Height));
        var small = BatchGeometry.Render(image, new(scale, 0, 0), Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale)), ScaleMethod.Smooth, false);
        return ToBitmap(small);
    }
    static Brush Swatch(uint color) { var brush = new SolidColorBrush(Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color)); brush.Freeze(); return brush; }
}

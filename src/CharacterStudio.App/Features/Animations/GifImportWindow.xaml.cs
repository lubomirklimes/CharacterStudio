using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.App;

// Compact GIF import review: choose a file, see the converted frames play at the imported timing, read what was lost,
// then import as one Undo step through CharacterEditorViewModel.ImportGifAsync.
public partial class GifImportWindow : Window
{
    public const int MaxFileBytes = 64 * 1024 * 1024;
    readonly CharacterEditorViewModel model;
    readonly DispatcherTimer timer = new();
    GifAnimation? gif;
    GifImportPlan? plan;
    BitmapSource[] frames = [];
    int current;
    bool ready;

    bool? presetBackground;
    /// <param name="path">GIF to load immediately (otherwise the file dialog opens).</param>
    /// <param name="replaceSelected">Start in "Replace frames of the selected animation" mode.</param>
    /// <param name="background">Preset for background removal (otherwise decided from the first frame's corner).</param>
    /// <param name="cropToContent">Preset for using only the visible area of the GIF.</param>
    public GifImportWindow(CharacterEditorViewModel model, string? path = null, bool replaceSelected = false, bool? background = null, bool cropToContent = false)
    {
        this.model = model;
        InitializeComponent();
        string? selected = model.Animations.SelectedAnimationName;
        ReplaceOption.Content = selected == null ? "Replace frames of the selected animation" : $"Replace frames of \"{selected}\"";
        ReplaceOption.IsEnabled = selected != null;
        timer.Tick += (_, _) => Advance();
        presetBackground = background; CropOption.IsChecked = cropToContent;
        if (replaceSelected && ReplaceOption.IsEnabled) { ReplaceOption.IsChecked = true; NameText.IsEnabled = false; }
        Loaded += async (_, _) => { ready = true; if (path != null) await LoadAsync(path); else ChooseClick(this, new RoutedEventArgs()); };
        Closed += (_, _) => timer.Stop();
    }

    async void ChooseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose an animated GIF", Filter = "GIF images (*.gif)|*.gif", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) { if (gif == null) ErrorText.Text = "Choose a GIF to import."; return; }
        await LoadAsync(dialog.FileName);
    }
    /// <summary>Loads and decodes a GIF (also used by tests and automation).</summary>
    public async Task LoadAsync(string path)
    {
        ErrorText.Text = ""; ImportButton.IsEnabled = false;
        try
        {
            var info = new FileInfo(path);
            if (info.Length > MaxFileBytes) throw new FormatException("GIF files larger than 64 MiB are not supported.");
            gif = await Task.Run(() => GifDecoder.Decode(File.ReadAllBytes(path)));
            FileText.Text = $"{Path.GetFileName(path)} · {gif.Width}×{gif.Height} · {gif.Frames.Count} frames" + (gif.LoopCount is int loop ? loop == 0 ? " · loops" : $" · loops {loop}×" : " · plays once");
            FileText.ToolTip = path;
            NameText.Text = UniqueName(PngExport.Sanitize(Path.GetFileNameWithoutExtension(path)));
            // GIFs without transparency are usually drawn on a solid background; offer to remove it by default.
            ready = false; BackgroundOption.IsChecked = presetBackground ?? gif.Frames[0].Image.ToArray()[3] == 255; ready = true;
            Replan();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
        { gif = null; plan = null; ErrorText.Text = "Cannot read GIF: " + ex.Message; ShowFrames([]); }
    }
    string UniqueName(string stem)
    {
        if (stem.Length == 0) stem = "Imported";
        string name = stem; int n = 2;
        while (model.AnimationNames.Any(a => a.Equals(name, StringComparison.OrdinalIgnoreCase))) name = $"{stem} {n++}";
        return name;
    }
    void OptionChanged(object sender, RoutedEventArgs e) { if (ready) Replan(); }
    void ModeChanged(object sender, RoutedEventArgs e) { if (ready) { NameText.IsEnabled = NewAnimationOption.IsChecked == true; Validate(); } }
    void NameChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) { if (ready) Validate(); }

    void Replan()
    {
        if (gif == null) return;
        try
        {
            plan = model.PlanGifImport(gif, new(ScaleOption.IsChecked == true, CenterOption.IsChecked == true, ZeroDelayOption.IsChecked == true, BackgroundOption.IsChecked == true, CropToContent: CropOption.IsChecked == true));
            ReportList.ItemsSource = plan.Report;
            ShowFrames(plan.Preview.Select(ToBitmap).ToArray());
            Validate();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        { plan = null; ErrorText.Text = ex.Message; ImportButton.IsEnabled = false; }
    }
    void Validate()
    {
        string? error = plan == null ? "Choose a GIF to import." : NewAnimationOption.IsChecked == true ? model.Animations.ValidateName(NameText.Text) : null;
        ErrorText.Text = error ?? ""; ImportButton.IsEnabled = error == null && model.CanAuthorAnimations;
    }

    async void ImportClick(object sender, RoutedEventArgs e)
    {
        if (plan == null) return;
        ImportButton.IsEnabled = false; OptionsPanel.IsEnabled = false;
        int index = await model.ImportGifAsync(plan, NewAnimationOption.IsChecked == true ? NameText.Text.Trim() : null);
        OptionsPanel.IsEnabled = true;
        if (index >= 0) { DialogResult = true; return; }
        ErrorText.Text = model.StructureStatus; ImportButton.IsEnabled = true;
    }

    // ---- Preview playback at the converted timing ----
    static BitmapSource ToBitmap(RgbaBitmap image)
    {
        byte[] p = image.ToArray(); for (int i = 0; i < p.Length; i += 4) (p[i], p[i + 2]) = (p[i + 2], p[i]);
        var bitmap = BitmapSource.Create(image.Width, image.Height, 96, 96, PixelFormats.Bgra32, null, p, image.Width * 4); bitmap.Freeze(); return bitmap;
    }
    void ShowFrames(BitmapSource[] images)
    {
        frames = images; current = 0;
        FrameSlider.Maximum = Math.Max(0, frames.Length - 1); FrameSlider.Value = 0; Show(0);
        if (PlayToggle.IsChecked == true && frames.Length > 1) Schedule(); else timer.Stop();
    }
    void Show(int index)
    {
        if (frames.Length == 0) { PreviewImage.Source = null; FrameText.Text = ""; return; }
        current = Math.Clamp(index, 0, frames.Length - 1); PreviewImage.Source = frames[current];
        int ms = plan?.Frames[current].DurationTicks * 10 ?? 0;
        FrameText.Text = $"Frame {current + 1} of {frames.Length} · {ms} ms";
        if ((int)FrameSlider.Value != current) FrameSlider.Value = current;
    }
    void Schedule()
    {
        int ms = Math.Max(10, plan?.Frames.ElementAtOrDefault(current)?.DurationTicks * 10 ?? 100);
        timer.Interval = TimeSpan.FromMilliseconds(ms); timer.Start();
    }
    void Advance() { timer.Stop(); if (frames.Length == 0) return; Show((current + 1) % frames.Length); if (PlayToggle.IsChecked == true) Schedule(); }
    void PlayChanged(object sender, RoutedEventArgs e)
    {
        PlayToggle.Content = PlayToggle.IsChecked == true ? "❚❚" : "▶";
        if (PlayToggle.IsChecked == true && frames.Length > 1) Schedule(); else timer.Stop();
    }
    void FrameSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { if ((int)e.NewValue != current) Show((int)e.NewValue); }
}

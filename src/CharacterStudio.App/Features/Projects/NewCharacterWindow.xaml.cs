using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App;

// New Character wizard: identity, project folder, optional first-animation GIF (which proposes the canvas and palette),
// palette source and transparent index. It only collects a CharacterCreation; CharacterEditorViewModel.CreateCharacterAsync creates it.
public partial class NewCharacterWindow : Window
{
    readonly NewProjectLocationViewModel location;
    GifAnimation? gif;
    GifCharacterSuggestion? suggestion;
    uint[]? acsPalette; byte acsKey; string? acsName;
    PaletteFileResult? filePalette; string? fileName;
    uint[] palette = PaletteBuilder.Standard();
    bool ready, folderEdited;

    public CharacterCreation? Creation { get; private set; }
    public string Destination => location.Destination;
    /// <summary>The GIF whose frames should become the first animation, if one was chosen.</summary>
    public string? GifPath { get; private set; }
    public GifAnimation? Gif => gif;
    public bool RemoveGifBackground => BackgroundOption.IsChecked == true;
    /// <summary>True when the first-animation GIF should be cropped to its visible content: only when the canvas is the cropped
    /// content suggestion. A canvas of the GIF's own size (or any other size) keeps the frames' exact placement.</summary>
    public bool CropGifToContent => suggestion != null && gif != null && Creation is { } c && FullCanvasOption.IsChecked != true
        && c.Width == suggestion.Width && c.Height == suggestion.Height && (c.Width != gif.Width || c.Height != gif.Height);
    /// <summary>The imported palette file, when that palette source is chosen.</summary>
    public PaletteFileResult? ImportedPalette => FilePaletteOption.IsChecked == true ? filePalette : null;

    public NewCharacterWindow(string parentDirectory)
    {
        InitializeComponent();
        location = new(parentDirectory, "Character");
        NameInput.Text = "Character"; FolderInput.Text = "Character"; ParentInput.Text = parentDirectory; AnimationInput.Text = "RestPose";
        WidthInput.Text = "128"; HeightInput.Text = "128"; KeyInput.Text = "0";
        StandardPaletteOption.IsChecked = true; GifPaletteOption.IsEnabled = false;
        FolderInput.TextChanged += (_, _) => { if (ready && FolderInput.IsKeyboardFocusWithin) folderEdited = true; };
        Loaded += (_, _) => { ready = true; Validate(); NameInput.Focus(); NameInput.SelectAll(); };
    }

    // ---- Inputs ----
    void InputChanged(object sender, TextChangedEventArgs e)
    {
        if (!ready) return;
        if (ReferenceEquals(sender, NameInput) && !folderEdited) FolderInput.Text = PngExport.Sanitize(NameInput.Text.Trim());
        Validate();
    }
    void BrowseParent(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose the folder that will contain the new project", InitialDirectory = ParentInput.Text };
        if (dialog.ShowDialog(this) == true) ParentInput.Text = dialog.FolderName;
    }
    async void ChooseGif(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose an animated GIF for the first animation", Filter = "GIF images (*.gif)|*.gif", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) await LoadGifAsync(dialog.FileName);
    }
    /// <summary>Reads a GIF and proposes the canvas size and palette from it (also used by automation).</summary>
    public async Task LoadGifAsync(string path)
    {
        try
        {
            if (new FileInfo(path).Length > GifImportWindow.MaxFileBytes) throw new FormatException("GIF files larger than 64 MiB are not supported.");
            var decoded = await Task.Run(() => GifDecoder.Decode(File.ReadAllBytes(path)));
            gif = decoded; GifPath = path; GifInput.Text = Path.GetFileName(path); GifInput.ToolTip = path;
            ready = false; BackgroundOption.IsChecked = decoded.Frames[0].Image.ToArray()[3] == 255; ready = true;
            // The GIF's colors become the palette only while no explicit palette (ACS or file) has been chosen.
            GifPaletteOption.IsEnabled = true; if (StandardPaletteOption.IsChecked == true) GifPaletteOption.IsChecked = true;
            await SuggestFromGifAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException)
        { ErrorText.Text = "Cannot read GIF: " + ex.Message; }
    }
    async Task SuggestFromGifAsync()
    {
        if (gif == null) return;
        bool removeBackground = BackgroundOption.IsChecked == true; var source = gif;
        suggestion = await Task.Run(() => CharacterEditorViewModel.SuggestCharacter(source, removeBackground));
        bool full = FullCanvasOption.IsChecked == true && gif.Width <= ProjectDocument.MaxAuthoringDimension && gif.Height <= ProjectDocument.MaxAuthoringDimension;
        WidthInput.Text = (full ? gif.Width : suggestion.Width).ToString(); HeightInput.Text = (full ? gif.Height : suggestion.Height).ToString();
        GifText.Text = $"{gif.Width}×{gif.Height}, {gif.Frames.Count} frames. Visible content {suggestion.ContentWidth}×{suggestion.ContentHeight} at {suggestion.ContentLeft},{suggestion.ContentTop}"
            + (full ? $"; canvas {gif.Width}×{gif.Height} (full GIF canvas, exact placement)."
                : suggestion.Scale < 1 ? $", scaled to {suggestion.Width}×{suggestion.Height} (larger than {ProjectDocument.MaxAuthoringDimension} px)."
                : $"; canvas {suggestion.Width}×{suggestion.Height} (cropped to the content).")
            + $" {suggestion.SourceColors} colors.";
        if (GifPaletteOption.IsChecked == true) { palette = suggestion.Palette; KeyInput.Text = "0"; }
        Validate();
    }
    async void GifOptionChanged(object sender, RoutedEventArgs e) { if (ready) await SuggestFromGifAsync(); }
    void ClearGif(object sender, RoutedEventArgs e)
    {
        gif = null; suggestion = null; GifPath = null; GifInput.Text = ""; GifText.Text = "";
        GifPaletteOption.IsEnabled = false; if (GifPaletteOption.IsChecked == true) StandardPaletteOption.IsChecked = true;
        Validate();
    }
    void ChooseAcs(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Copy the palette of an ACS character", Filter = "Microsoft Agent character|*.acs", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) LoadAcsPalette(dialog.FileName);
    }
    /// <summary>Copies another character's palette and transparent index (also used by automation).</summary>
    public void LoadAcsPalette(string path)
    {
        try
        {
            var character = AcsDocument.Open(path).Character;
            acsPalette = character.Palette.ToArray(); acsKey = character.TransparentIndex; acsName = Path.GetFileName(path);
            AcsPaletteOption.IsChecked = true; PaletteChanged(this, new RoutedEventArgs());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AcsFormatException or ArgumentException or NotSupportedException)
        { ErrorText.Text = "Cannot read ACS palette: " + ex.Message; }
    }
    void ChoosePaletteFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Import a character palette", Filter = "Palette files (*.json;*.gpl;*.pal)|*.json;*.gpl;*.pal|All files|*.*", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) LoadPaletteFile(dialog.FileName);
    }
    /// <summary>Reads an explicit palette file (order, duplicates and declared transparent index kept; also used by automation).
    /// Returns false and shows the reason when the file is not a valid palette; the previous palette choice is kept.</summary>
    public bool LoadPaletteFile(string path)
    {
        try
        {
            filePalette = PaletteFile.Read(path); fileName = Path.GetFileName(path);
            ErrorText.Text = "";
            FilePaletteOption.IsChecked = true; PaletteChanged(this, new RoutedEventArgs()); Validate();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException or System.Text.DecoderFallbackException)
        { ErrorText.Text = "Cannot read palette file: " + ex.Message; return false; }
    }
    void SwatchClicked(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SwatchItem item }) KeyInput.Text = item.Index.ToString();
    }
    void PaletteChanged(object sender, RoutedEventArgs e)
    {
        if (GifPaletteOption.IsChecked == true && suggestion != null) { palette = suggestion.Palette; KeyInput.Text = "0"; }
        else if (StandardPaletteOption.IsChecked == true) { palette = PaletteBuilder.Standard(); KeyInput.Text = "0"; }
        else if (AcsPaletteOption.IsChecked == true && acsPalette != null) { palette = acsPalette; KeyInput.Text = acsKey.ToString(); }
        else if (FilePaletteOption.IsChecked == true && filePalette != null) { palette = filePalette.Entries; KeyInput.Text = (filePalette.TransparentIndex ?? 0).ToString(); }
        if (ready) Validate();
    }

    // ---- Validation and result ----
    string? Error(out CharacterCreation? creation)
    {
        creation = null;
        location.ParentDirectory = ParentInput.Text.Trim(); location.ProjectName = FolderInput.Text;
        DestinationText.Text = location.Destination;
        string name = NameInput.Text, animation = AnimationInput.Text;
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim()) return "Enter a character name without surrounding spaces.";
        if (string.IsNullOrWhiteSpace(animation) || animation != animation.Trim()) return "Enter a first animation name without surrounding spaces.";
        if (!int.TryParse(WidthInput.Text, out int width) || !int.TryParse(HeightInput.Text, out int height) || width is < 1 or > ProjectDocument.MaxAuthoringDimension || height is < 1 or > ProjectDocument.MaxAuthoringDimension)
            return $"Canvas width and height must be whole numbers from 1 to {ProjectDocument.MaxAuthoringDimension}.";
        if (AcsPaletteOption.IsChecked == true && acsPalette == null) return "Choose the ACS character to copy the palette from.";
        if (FilePaletteOption.IsChecked == true && filePalette == null) return "Choose the palette file to import.";
        if (!byte.TryParse(KeyInput.Text, out byte key) || key >= palette.Length) return $"The transparent index must be 0–{palette.Length - 1}.";
        if (!location.CanCreate) return location.Error;
        creation = new(name, DescriptionInput.Text, width, height, palette.ToArray(), key, animation);
        return null;
    }
    void Validate()
    {
        string? error = Error(out _);
        ErrorText.Text = error ?? ""; CreateButton.IsEnabled = error == null;
        int keyIndex = byte.TryParse(KeyInput.Text, out byte key) && key < palette.Length ? key : -1;
        Swatches.ItemsSource = palette.Select((c, i) => new SwatchItem(i, Swatch(c), i == keyIndex ? KeyOutline : null, new Thickness(i == keyIndex ? 2 : 0),
            $"Index {i} · #{c & 0xFFFFFF:X6}" + (i == keyIndex ? " · transparent" : ""))).ToArray();
        KeySwatch.Background = keyIndex >= 0 ? Swatch(palette[keyIndex]) : null;
        bool file = FilePaletteOption.IsChecked == true && filePalette != null;
        string source = AcsPaletteOption.IsChecked == true ? acsName ?? "an ACS character" : file ? fileName ?? "a palette file" : GifPaletteOption.IsChecked == true ? "the GIF" : "the standard set";
        PaletteText.Text = $"{palette.Length} entries from {source}, in file order."
            + (file && filePalette!.DuplicateEntries > 0 ? $" {filePalette.DuplicateEntries} duplicate color(s) kept at their own index." : "")
            + (file ? filePalette!.TransparentIndex is int t ? $" The file declares transparent index {t}." : " The file declares no transparent index; 0 is proposed." : "")
            + (keyIndex >= 0 ? $" Transparent: index {keyIndex} (#{palette[keyIndex] & 0xFFFFFF:X6})." : "");
    }
    /// <summary>One palette preview swatch; its text (index, color, transparency) is also the screen-reader name.</summary>
    public sealed record SwatchItem(int Index, Brush Brush, Brush? Outline, Thickness Thickness, string Tip) { public override string ToString() => Tip; }
    static readonly Brush KeyOutline = Frozen(Brushes.OrangeRed);
    static Brush Frozen(Brush brush) { brush.Freeze(); return brush; }
    static Brush Swatch(uint color) { var brush = new SolidColorBrush(Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color)); brush.Freeze(); return brush; }
    void Create(object sender, RoutedEventArgs e)
    {
        if (Error(out var creation) is { } error) { ErrorText.Text = error; return; }
        Creation = creation; DialogResult = true;
    }
}

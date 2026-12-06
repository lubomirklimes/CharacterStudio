using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace CharacterStudio.App;

// Character, selected-animation, asset, source and diagnostic projections shown in the Properties tab.
// Editing sections in the view bind to Workspace (the shared editor session); no editing logic lives here.
public sealed class PropertiesViewModel : INotifyPropertyChanged, IDisposable
{
    readonly IDocumentInspectionSession session;
    bool disposed;

    public PropertiesViewModel(IDocumentInspectionSession session)
    {
        this.session = session;
        session.PropertyChanged += OnSessionChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>The shared editor session, for editing controls that reuse its existing commands and drafts.</summary>
    public object Workspace => session;
    CharacterRuntime.Acs.Character? C => session.LoadedCharacter;
    CharacterRuntime.Acs.Animation? SelectedAnimation => C?.Animations.ElementAtOrDefault(session.SelectedAnimationIndex);

    public bool HasCharacter => C != null;
    public bool IsProject => session.IsProject;
    public string CharacterName => C?.Names.FirstOrDefault()?.Name ?? "";
    public string ModeChip => C == null ? "" : session.IsProject ? "Editable project" : "Original ACS · read-only";
    public string Description => C?.Names.FirstOrDefault() is { } n && n.Description.Length > 0 ? n.Description : "—";
    public string VersionText => C == null ? "" : session is CharacterEditorViewModel { SourceFormatText.Length: > 0 } m ? $"{C.Major}.{C.Minor} · {m.SourceFormatText}" : $"{C.Major}.{C.Minor}";
    public string IdText => C == null ? "" : C.Id.ToString("B").ToUpperInvariant();
    public string LanguagesText => C == null ? "" : C.Names.Length switch { 0 => "None", 1 => "1 language", int n => $"{n} languages" };
    public string CanvasText => C == null ? "" : $"{C.Width} × {C.Height} px";
    public string PaletteText => C == null ? "" : $"{C.Palette.Length} colors · transparent index {C.TransparentIndex}";
    /// <summary>Palette swatches in index order (read-only; the indexed palette is fixed by the ACS image data).</summary>
    public Brush[] PaletteBrushes => C?.Palette.Select(Swatch).ToArray() ?? [];
    public Brush? TransparentBrush => C is { } c && c.TransparentIndex < c.Palette.Length ? Swatch(c.Palette[c.TransparentIndex]) : null;
    static Brush Swatch(uint color) { var brush = new SolidColorBrush(Color.FromRgb((byte)(color >> 16), (byte)(color >> 8), (byte)color)); brush.Freeze(); return brush; }

    public string AnimationName => SelectedAnimation?.Name ?? "No animation selected";
    public string AnimationFacts => SelectedAnimation is { } a ? $"{a.Frames.Length} frames · {a.Frames.Sum(f => Math.Max(1, f.DurationTicks * 10))} ms" : "";
    public string AnimationStates
    {
        get
        {
            if (SelectedAnimation is not { } a || C == null) return "";
            var states = C.States.Where(s => s.Value.Any(n => n.Equals(a.Name, StringComparison.OrdinalIgnoreCase))).Select(s => s.Key).ToArray();
            return states.Length == 0 ? "Not used by any state" : string.Join(", ", states);
        }
    }
    public string ImagesText => C == null ? "" : Count(C.Images.Length, "image");
    public string SoundsText => C == null ? "" : Count(C.Sounds.Length, "sound");
    static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";
    public string AnimationsText => C == null ? "" : $"{C.Animations.Length} animations · {C.States.Count} states";

    // Retained summaries (also used by tests and diagnostics).
    public string SourceModeText => session.SourceModeText;
    public string? DocumentPath => session.DocumentPath;
    public string AssetSummary => C is not { } c ? "" :
        $"Canvas  {c.Width} × {c.Height} px\nPalette  {c.Palette.Length} colors · transparent index {c.TransparentIndex}\nAssets  {c.Images.Length} images · {c.Sounds.Length} sounds\nAnimations  {c.Animations.Length} · States  {c.States.Count}";
    public string CapabilitySummary => C == null ? "" :
        "Sequential preview and PNG export. Supported request, state, sound and mouth tools are in Playback. Layer order and mouth overlays match Double Agent captures; region masks are not applied.";
    public string SelectedFrameDetails
    {
        get
        {
            var rows = session.FrameRows; int index = session.SelectedFrameIndex;
            return index >= 0 && index < rows.Length ? rows[index].Label + "\n" + rows[index].Controls : "";
        }
    }
    public string FormatWarnings => C is not { } c ? "" : c.Warnings.Length == 0 ? "No structural warnings." : string.Join("\n", c.Warnings);
    public string DiagnosticsHeader => session is CharacterEditorViewModel { IsProject: true, DiagnosticsSummary.Length: > 0 } m ? $"Checks · {m.DiagnosticsSummary}"
        : C is { } c && c.Warnings.Length > 0 ? $"Diagnostics ({c.Warnings.Length} {(c.Warnings.Length == 1 ? "warning" : "warnings")})" : "Diagnostics";
    public string PreviewFeatures => session.Features;

    void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(IDocumentInspectionSession.LoadedCharacter):
                RaiseAll(); break;
            case nameof(IDocumentInspectionSession.IsProject):
                Raise(nameof(IsProject)); Raise(nameof(ModeChip)); break;
            case nameof(IDocumentInspectionSession.SourceModeText): Raise(nameof(SourceModeText)); break;
            case nameof(CharacterEditorViewModel.DiagnosticsSummary): Raise(nameof(DiagnosticsHeader)); break;
            case nameof(IDocumentInspectionSession.DocumentPath): Raise(nameof(DocumentPath)); break;
            case nameof(IDocumentInspectionSession.Features): Raise(nameof(PreviewFeatures)); break;
            // Adding or removing a sound or image replaces the loaded character's asset tables without a new document.
            case nameof(CharacterEditorViewModel.AssetSoundIds) or nameof(CharacterEditorViewModel.ImageAssetIds):
                Raise(nameof(SoundsText)); Raise(nameof(ImagesText)); Raise(nameof(AssetSummary)); break;
            case nameof(IDocumentInspectionSession.SelectedAnimationIndex) or "StateNames":
                Raise(nameof(AnimationName)); Raise(nameof(AnimationFacts)); Raise(nameof(AnimationStates)); Raise(nameof(AnimationsText)); break;
            case nameof(IDocumentInspectionSession.FrameRows) or nameof(IDocumentInspectionSession.SelectedFrameIndex):
                Raise(nameof(SelectedFrameDetails)); Raise(nameof(AnimationFacts)); break;
        }
    }
    void RaiseAll()
    {
        foreach (string name in new[] { nameof(HasCharacter), nameof(IsProject), nameof(CharacterName), nameof(ModeChip), nameof(Description), nameof(VersionText), nameof(IdText),
            nameof(LanguagesText), nameof(CanvasText), nameof(PaletteText), nameof(PaletteBrushes), nameof(TransparentBrush), nameof(AnimationName), nameof(AnimationFacts),
            nameof(AnimationStates), nameof(ImagesText), nameof(SoundsText), nameof(AnimationsText), nameof(AssetSummary), nameof(CapabilitySummary), nameof(FormatWarnings), nameof(DiagnosticsHeader) })
            Raise(name);
    }

    void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));

    public void Dispose()
    {
        if (disposed) return;
        disposed = true; session.PropertyChanged -= OnSessionChanged;
    }
}

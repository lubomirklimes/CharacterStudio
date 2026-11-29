using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.App;

/// <summary>What the Compare view shows in the character preview.</summary>
public enum CompareView { Current, Reference, SideBySide, OnionSkin, Blink, PixelDifference, AlphaDifference, IndexDifference }

/// <summary>Which frame is the comparison reference. Relative choices follow the current frame until the reference is locked.</summary>
public enum ReferenceChoice { None, Previous, Next, First, Last, Frame, External }

/// <summary>Which pixels are compared.</summary>
public enum CompareScope { Frame, SelectedLayer, Selection }

/// <summary>Placement of an external reference PNG. Custom is any numeric or dragged placement.</summary>
public enum ExternalPlacement { ActualSize, FitCanvas, MatchFrame, Custom }

/// <summary>B3 mouth comparison: the ordinary base frame, the selected mouth overlay alone, or the frame composited with that overlay.</summary>
public enum CompareSubject { BaseFrame, MouthOverlay, FrameWithMouth }

public sealed record ChoiceOption<T>(T Value, string Label) { public override string ToString() => Label; }

/// <summary>Compact per-frame review state shown on the timeline (reference, analysis result, repair status).</summary>
public enum FrameReviewStatus { None, Matching, Different, Target, Repaired, Skipped, Unsupported }

public sealed class FrameReview : INotifyPropertyChanged
{
    bool isReference; FrameReviewStatus status; string? tip;
    public event PropertyChangedEventHandler? PropertyChanged;
    public bool IsReference { get => isReference; set { if (isReference == value) return; isReference = value; Raise(nameof(IsReference)); Raise(nameof(HasMarker)); } }
    public FrameReviewStatus Status { get => status; set { if (status == value) return; status = value; Raise(nameof(Status)); Raise(nameof(HasMarker)); } }
    /// <summary>Tooltip with the analysis numbers and review status, or null.</summary>
    public string? ToolTip { get => tip; set { if (tip == value) return; tip = value; Raise(nameof(ToolTip)); } }
    public bool HasMarker => isReference || status != FrameReviewStatus.None;
    // A5/A6 diagnostics marker: the most severe finding of the frame, the count and a tooltip (separate from the A4 review strip).
    string diagnosticLevel = ""; int diagnosticCount; string? diagnosticTip;
    /// <summary>"Error", "Warning", "Suggestion", "Info", "Stale" or "" (no findings).</summary>
    public string DiagnosticLevel { get => diagnosticLevel; set { if (diagnosticLevel == value) return; diagnosticLevel = value; Raise(nameof(DiagnosticLevel)); Raise(nameof(HasDiagnostics)); } }
    public int DiagnosticCount { get => diagnosticCount; set { if (diagnosticCount == value) return; diagnosticCount = value; Raise(nameof(DiagnosticCount)); } }
    public string? DiagnosticToolTip { get => diagnosticTip; set { if (diagnosticTip == value) return; diagnosticTip = value; Raise(nameof(DiagnosticToolTip)); } }
    public bool HasDiagnostics => diagnosticLevel.Length > 0;
    void Raise(string name) => PropertyChanged?.Invoke(this, new(name));
}

/// <summary>
/// A1 Frame Comparison inside the unified Edit workspace (B1). The reference is a frame of this character (any animation) or a read-only
/// external PNG; frames are composited in character-canvas coordinates by an <see cref="IFrameCanvasSource"/> — the project renderer, or
/// (B3) the read-only ACS renderer for a directly opened character — so cropped image sizes and layer offsets never cause false
/// differences. All numbers and pictures come from <see cref="FrameComparison"/> and <see cref="ComparisonRendering"/>, the same
/// primitives repair uses.
/// </summary>
public sealed partial class MainWindowViewModel
{
    // The Edit workspace (B1): true while Edit is selected instead of Preview. Comparison state lives as long as the document.
    bool editWorkspace, onionTint = true, compareSwap, differenceDimmed = true, referenceLocked, blinkShowsReference;
    CompareView compareView = CompareView.OnionSkin;
    ReferenceChoice referenceChoice = ReferenceChoice.Previous;
    CompareScope compareScope = CompareScope.Frame;
    CompareSubject compareSubject = CompareSubject.BaseFrame;
    MouthShape compareMouthShape = MouthShape.Closed;
    MouthShape? referenceMouthShape;
    int onionOpacity = 50, differenceTolerance, blinkInterval = 400;
    // A fixed reference frame of a project is identified by its frame object, so moving frames keeps it and deleting or replacing frames
    // is detected. A read-only ACS never changes, so its fixed reference is a plain (animation, frame) pair.
    (ProjectAnimation Animation, ProjectFrame Frame)? fixedReference;
    (int Animation, int Frame)? fixedAcsReference;
    string? externalReferencePath; CanvasRaster? externalReference; string externalReferenceInfo = "";
    BitmapSource? compareImage, referenceImage;
    string compareSummary = "", referenceText = "No reference";
    string? referenceNotice;
    BoundsRect compareBounds = BoundsRect.Empty;
    DispatcherTimer? blinkTimer;
    ProjectCanvasRenderer? canvasRenderer; AcsCanvasRenderer? acsRenderer; (PreviewSource? Document, long Revision) rendererKey;
    readonly Dictionary<(int, int, int), FrameCanvas> canvasCache = [];
    string compareKey = "";
    CanvasMask? selection;
    PreviewSource? comparisonDocument;

    public static IReadOnlyList<ChoiceOption<CompareView>> CompareViewOptions { get; } =
    [
        new(CompareView.Current, "Current"), new(CompareView.Reference, "Reference"), new(CompareView.SideBySide, "Side by side"),
        new(CompareView.OnionSkin, "Onion skin"), new(CompareView.Blink, "Blink"), new(CompareView.PixelDifference, "Pixel difference"),
        new(CompareView.AlphaDifference, "Alpha difference"), new(CompareView.IndexDifference, "Palette index difference"),
    ];
    public static IReadOnlyList<ChoiceOption<ReferenceChoice>> ReferenceChoiceOptions { get; } =
    [
        new(ReferenceChoice.None, "None"), new(ReferenceChoice.Previous, "Previous frame"), new(ReferenceChoice.Next, "Next frame"), new(ReferenceChoice.First, "First frame"),
        new(ReferenceChoice.Last, "Last frame"), new(ReferenceChoice.Frame, "Chosen frame"), new(ReferenceChoice.External, "External PNG"),
    ];
    public static IReadOnlyList<ChoiceOption<CompareScope>> CompareScopeOptions { get; } =
        [new(CompareScope.Frame, "Whole frame"), new(CompareScope.SelectedLayer, "Selected layer"), new(CompareScope.Selection, "Selection")];
    public static IReadOnlyList<ChoiceOption<CompareSubject>> CompareSubjectOptions { get; } =
        [new(CompareSubject.BaseFrame, "Base frame"), new(CompareSubject.MouthOverlay, "Mouth overlay"), new(CompareSubject.FrameWithMouth, "Frame + mouth")];
    public static IReadOnlyList<ChoiceOption<MouthShape>> CompareMouthShapeOptions { get; } = Enum.GetValues<MouthShape>().Select(s => new ChoiceOption<MouthShape>(s, s.ToString())).ToArray();
    public static IReadOnlyList<ChoiceOption<MouthShape?>> ReferenceMouthOptions { get; } =
        [new(null, "Same shape"), .. Enum.GetValues<MouthShape>().Select(s => new ChoiceOption<MouthShape?>(s, s.ToString()))];

    /// <summary>Comparison works on an editable project and (B3) on a directly opened, read-only ACS.</summary>
    public bool CanCompare => document != null && (document.Project != null || document.Acs != null) && !IsFileBusy;
    /// <summary>True when the Edit workspace shows a read-only ACS: comparison and inspection only.</summary>
    public bool IsInspectionOnly => document != null && document.Project == null;
    /// <summary>Compatibility alias: the Edit workspace with the Compare tab. Setting it opens that tab; clearing it returns to Preview.</summary>
    public bool CompareMode
    {
        get => editWorkspace && editTab == EditTab.Compare;
        set { if (value) { EditMode = true; if (editWorkspace) EditTab = EditTab.Compare; } else if (CompareMode) EditMode = false; }
    }
    public CompareView CompareView
    {
        get => compareView;
        set { if (!Set(ref compareView, value)) return; if (value != CompareView.Blink) StopBlink(); Changed(nameof(IsSideBySide)); Changed(nameof(ShowsOnionOptions)); Changed(nameof(ShowsDifferenceOptions)); Changed(nameof(ShowsBlinkOptions)); Changed(nameof(ShowsToleranceOption)); Changed(nameof(ShowsIndexModeInfo)); RefreshComparison(true); }
    }
    public ReferenceChoice ReferenceChoice
    {
        get => referenceChoice;
        set
        {
            if (value == ReferenceChoice.Frame && fixedReference == null && fixedAcsReference == null) { if (!TrySetFixedReference(selectedIndex, Math.Max(0, selectedFrame))) return; }
            if (!Set(ref referenceChoice, value)) return;
            if (value != ReferenceChoice.Frame) { fixedReference = null; fixedAcsReference = null; }
            if (value != ReferenceChoice.Frame && value != ReferenceChoice.External) ReferenceLocked = false;
            Changed(nameof(HasExternalReference)); RefreshComparison(true);
        }
    }
    /// <summary>Locks the reference: a relative choice (previous, next, first, last) is fixed to the frame it currently resolves to.</summary>
    public bool ReferenceLocked
    {
        get => referenceLocked;
        set
        {
            if (value && referenceChoice is ReferenceChoice.Previous or ReferenceChoice.Next or ReferenceChoice.First or ReferenceChoice.Last)
            {
                if (ResolveReference() is not { } r || !TrySetFixedReference(r.Animation, r.Frame)) { CompareStatus("Nothing to lock: the reference frame does not exist."); value = false; }
                else { referenceChoice = ReferenceChoice.Frame; Changed(nameof(ReferenceChoice)); }
            }
            if (Set(ref referenceLocked, value)) RefreshComparison(true);
        }
    }
    public int OnionOpacity { get => onionOpacity; set { if (Set(ref onionOpacity, Math.Clamp(value, 0, 100))) RefreshComparison(true); } }
    public bool OnionTint { get => onionTint; set { if (Set(ref onionTint, value)) RefreshComparison(true); } }
    public bool CompareSwap { get => compareSwap; set { if (Set(ref compareSwap, value)) RefreshComparison(true); } }
    public int DifferenceTolerance { get => differenceTolerance; set { if (Set(ref differenceTolerance, Math.Clamp(value, 0, 255))) RefreshComparison(true); } }
    public bool DifferenceDimmed { get => differenceDimmed; set { if (Set(ref differenceDimmed, value)) RefreshComparison(true); } }
    public int BlinkInterval { get => blinkInterval; set { if (Set(ref blinkInterval, Math.Clamp(value, 100, 5000)) && blinkTimer != null) blinkTimer.Interval = TimeSpan.FromMilliseconds(blinkInterval); } }
    public CompareScope CompareScope { get => compareScope; set { if (Set(ref compareScope, value)) RefreshComparison(true); } }
    /// <summary>B3: what is compared — the base frame (default), a mouth overlay alone, or the frame with a mouth overlay. Applies in the
    /// Compare tab; transform and repair always work on base frames.</summary>
    public CompareSubject CompareSubject { get => compareSubject; set { if (Set(ref compareSubject, value)) { Changed(nameof(UsesMouthSubject)); RefreshComparison(true); } } }
    public MouthShape CompareMouthShape { get => compareMouthShape; set { if (Set(ref compareMouthShape, value)) RefreshComparison(true); } }
    /// <summary>Mouth shape of the reference frame: null compares the same shape; another shape compares two shapes explicitly.</summary>
    public MouthShape? ReferenceMouthShape { get => referenceMouthShape; set { if (Set(ref referenceMouthShape, value)) RefreshComparison(true); } }
    public bool UsesMouthSubject => compareSubject != CompareSubject.BaseFrame;
    CompareSubject ActiveSubject => editTab == EditTab.Compare ? compareSubject : CompareSubject.BaseFrame;
    public bool IsSideBySide => IsCompareVisible && compareView == CompareView.SideBySide;
    public bool ShowsOnionOptions => compareView == CompareView.OnionSkin;
    public bool ShowsDifferenceOptions => compareView is CompareView.PixelDifference or CompareView.AlphaDifference or CompareView.IndexDifference;
    /// <summary>Color tolerance applies to the pixel difference only (alpha and palette-index differences are exact).</summary>
    public bool ShowsToleranceOption => compareView == CompareView.PixelDifference;
    public bool ShowsIndexModeInfo => compareView == CompareView.IndexDifference;
    public bool ShowsBlinkOptions => compareView == CompareView.Blink;
    /// <summary>The picture shown on the character surface while the comparison is visible.</summary>
    public BitmapSource? CompareImage { get => compareImage; private set => Set(ref compareImage, value); }
    /// <summary>The reference picture of the side-by-side view.</summary>
    public BitmapSource? ReferenceImage { get => referenceImage; private set => Set(ref referenceImage, value); }
    public string CompareSummary { get => compareSummary; private set => Set(ref compareSummary, value); }
    public string ReferenceText { get => referenceText; private set => Set(ref referenceText, value); }
    /// <summary>Bounding rectangle of the differences in canvas pixels (empty when identical or not a difference view).</summary>
    public BoundsRect CompareBounds { get => compareBounds; private set => Set(ref compareBounds, value); }
    public bool HasReference => ReferenceCanvas() != null;
    public bool BlinkShowsReference => blinkShowsReference;
    public string ExternalReferenceInfo { get => externalReferenceInfo; private set => Set(ref externalReferenceInfo, value); }
    /// <summary>Last comparison result for the current frame, or null.</summary>
    public ComparisonResult? LastComparison { get; private set; }

    public RelayCommand SetReferenceCommand { get; private set; } = null!;
    public RelayCommand ClearReferenceCommand { get; private set; } = null!;
    public RelayCommand PreviousReferenceCommand { get; private set; } = null!;
    public RelayCommand NextReferenceCommand { get; private set; } = null!;
    public RelayCommand PreviousCompareFrameCommand { get; private set; } = null!;
    public RelayCommand NextCompareFrameCommand { get; private set; } = null!;
    public RelayCommand ResetExternalPlacementCommand { get; private set; } = null!;

    void InitializeComparison()
    {
        SetReferenceCommand = new(() => SetReferenceFrame(selectedIndex, selectedFrame), () => CanCompare && selectedFrame >= 0);
        ClearReferenceCommand = new(ClearReference, () => referenceChoice != ReferenceChoice.None);
        PreviousReferenceCommand = new(() => StepReference(-1), () => fixedReference != null || fixedAcsReference != null);
        NextReferenceCommand = new(() => StepReference(1), () => fixedReference != null || fixedAcsReference != null);
        PreviousCompareFrameCommand = new(() => { if (selectedFrame > 0) SelectedFrameIndex = selectedFrame - 1; }, () => editWorkspace && selectedFrame > 0);
        NextCompareFrameCommand = new(() => { if (selectedFrame < FrameRows.Length - 1) SelectedFrameIndex = selectedFrame + 1; }, () => editWorkspace && selectedFrame >= 0 && selectedFrame < FrameRows.Length - 1);
        ResetExternalPlacementCommand = new(ResetExternalPlacement, () => externalSource != null);
        PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(LoadedCharacter) or nameof(IsProject):
                    Changed(nameof(CanCompare)); Changed(nameof(IsInspectionOnly)); Changed(nameof(EditModeLabel)); Changed(nameof(HasDocument)); Changed(nameof(EditModeHint)); RaiseCanvasFlags();
                    if (!CanCompare && editWorkspace) EditMode = false; else RefreshComparison(false);
                    break;
                case nameof(IsFileBusy): Changed(nameof(CanCompare)); break;
                case nameof(SelectedFrameIndex) or nameof(SelectedAnimationIndex) or nameof(FrameRows) or nameof(CurrentImage) or nameof(SelectedLayerIndex):
                    RefreshComparison(false); RefreshComparisonCommands(); break;
            }
        };
    }

    void RefreshComparisonCommands()
    {
        SetReferenceCommand.Refresh(); ClearReferenceCommand.Refresh(); PreviousReferenceCommand.Refresh(); NextReferenceCommand.Refresh();
        PreviousCompareFrameCommand.Refresh(); NextCompareFrameCommand.Refresh(); ResetExternalPlacementCommand?.Refresh();
    }

    /// <summary>The canvas source of the open document: the project renderer, or the read-only ACS renderer.</summary>
    IFrameCanvasSource? CanvasSource { get { _ = FrameCanvasOf(-1, -1); return (IFrameCanvasSource?)canvasRenderer ?? acsRenderer; } }

    /// <summary>Uses a frame of this character (any animation) as the fixed reference.</summary>
    public bool SetReferenceFrame(int animation, int frame)
    {
        if (!TrySetFixedReference(animation, frame)) { CompareStatus("Choose an existing frame as the reference."); return false; }
        referenceChoice = ReferenceChoice.Frame; Changed(nameof(ReferenceChoice)); referenceLocked = true; Changed(nameof(ReferenceLocked));
        RefreshComparison(true); CompareStatus($"Reference: {ReferenceText}."); return true;
    }

    bool TrySetFixedReference(int animation, int frame)
    {
        if (document?.Project?.Model is { } model)
        {
            if ((uint)animation >= (uint)model.Animations.Count || (uint)frame >= (uint)model.Animations[animation].Frames.Count) return false;
            fixedReference = (model.Animations[animation], model.Animations[animation].Frames[frame]); fixedAcsReference = null; RefreshComparisonCommands(); return true;
        }
        var character = document?.Acs?.Character;
        if (character == null || (uint)animation >= (uint)character.Animations.Length || (uint)frame >= (uint)character.Animations[animation].Frames.Length) return false;
        fixedAcsReference = (animation, frame); fixedReference = null; RefreshComparisonCommands(); return true;
    }

    void ClearReference()
    {
        fixedReference = null; fixedAcsReference = null; externalReference = null; externalSource = null; externalReferencePath = null; ExternalReferenceInfo = ""; Changed(nameof(HasExternalReference));
        referenceChoice = ReferenceChoice.None; Changed(nameof(ReferenceChoice)); referenceLocked = false; Changed(nameof(ReferenceLocked));
        RefreshComparison(true); RefreshComparisonCommands(); CompareStatus("Reference cleared.");
    }

    void StepReference(int delta)
    {
        if (ResolveReference() is not { } r || CanvasSource is not { } source) return;
        int next = Math.Clamp(r.Frame + delta, 0, source.FrameCount(r.Animation) - 1);
        if (next == r.Frame) return;
        if (document?.Project?.Model is { } model) fixedReference = (model.Animations[r.Animation], model.Animations[r.Animation].Frames[next]);
        else fixedAcsReference = (r.Animation, next);
        RefreshComparison(true);
    }

    /// <summary>Loads a PNG (such as Master.png) as a read-only reference. The character, its palette and assets are not changed.
    /// A PNG of the canvas size is used 1:1; a different size is placed by <see cref="ExternalPlacement"/>.</summary>
    public bool LoadExternalReference(string path, ExternalPlacement? placement = null)
    {
        if (CanvasSource is not { } canvas) return false;
        try
        {
            var source = PngImportDecoder.DecodeSource(File.ReadAllBytes(path));
            externalSource = source; externalReferencePath = Path.GetFullPath(path);
            externalPlacement = placement ?? (source.Rgba.Width == canvas.Width && source.Rgba.Height == canvas.Height ? ExternalPlacement.ActualSize : ExternalPlacement.MatchFrame);
            ComputePresetPlacement(); PlaceExternalReference();
            fixedReference = null; fixedAcsReference = null; referenceChoice = ReferenceChoice.External; Changed(nameof(ReferenceChoice)); referenceLocked = true; Changed(nameof(ReferenceLocked));
            Changed(nameof(ExternalPlacement)); Changed(nameof(HasExternalReference)); RefreshComparisonCommands();
            RefreshComparison(true); CompareStatus("External reference loaded (read-only): " + ExternalReferenceInfo + "."); return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidDataException or AcsFormatException)
        { CompareStatus("Cannot use the PNG as a reference: " + ex.Message); return false; }
    }

    PngImportSource? externalSource;
    ExternalPlacement externalPlacement = ExternalPlacement.ActualSize;
    double externalScale = 100; int externalX, externalY;
    public static IReadOnlyList<ChoiceOption<ExternalPlacement>> ExternalPlacementOptions { get; } =
        [new(ExternalPlacement.ActualSize, "Actual size at 0,0"), new(ExternalPlacement.FitCanvas, "Fit canvas"), new(ExternalPlacement.MatchFrame, "Match current frame"), new(ExternalPlacement.Custom, "Custom placement")];
    public bool HasExternalReference => externalSource != null && referenceChoice == ReferenceChoice.External;
    /// <summary>How an external PNG is placed: 1:1 at 0,0; scaled to fit the canvas (centered); scaled so its visible height, horizontal
    /// center and bottom match the current frame (the frame shown when the placement was chosen); or a custom numeric/dragged placement.
    /// Every preset fills in <see cref="ExternalOffsetX"/>, <see cref="ExternalOffsetY"/> and <see cref="ExternalScale"/>.</summary>
    public ExternalPlacement ExternalPlacement
    {
        get => externalPlacement;
        set { if (!Set(ref externalPlacement, value) || externalSource == null) return; ComputePresetPlacement(); PlaceExternalReference(); RefreshComparison(true); }
    }
    /// <summary>B3: canvas position of the PNG's top-left pixel (reference presentation only; the character is never changed).</summary>
    public int ExternalOffsetX { get => externalX; set => SetExternalPlacement(externalScale, value, externalY); }
    public int ExternalOffsetY { get => externalY; set => SetExternalPlacement(externalScale, externalX, value); }
    /// <summary>B3: uniform scale of the PNG in percent (aspect ratio preserved).</summary>
    public double ExternalScale { get => externalScale; set => SetExternalPlacement(value, externalX, externalY); }
    /// <summary>The placed PNG rectangle in canvas pixels (empty without an external reference).</summary>
    public BoundsRect ExternalBounds => externalSource is { } s ? new(externalX, externalY, externalX + (int)Math.Round(s.Rgba.Width * externalScale / 100), externalY + (int)Math.Round(s.Rgba.Height * externalScale / 100)) : BoundsRect.Empty;
    /// <summary>Visible (alpha ≥ 128) bounds of the placed reference, for its anchor and baseline guides.</summary>
    public BoundsRect ExternalVisibleBounds => HasExternalReference && externalReference != null ? externalReference.VisibleBounds() : BoundsRect.Empty;
    /// <summary>The PNG for the canvas ghost shown while the placement is dragged.</summary>
    public BitmapSource? ExternalSourceImage { get; private set; }

    /// <summary>Sets a custom placement; <paramref name="render"/> false only updates the numbers (while dragging), Commit renders it.</summary>
    public void SetExternalPlacement(double scale, int x, int y, bool render = true)
    {
        if (externalSource == null || !double.IsFinite(scale)) return;
        scale = Math.Clamp(Math.Round(scale, 2), 1, 2000); x = Math.Clamp(x, -8192, 8192); y = Math.Clamp(y, -8192, 8192);
        bool changed = scale != externalScale || x != externalX || y != externalY;
        externalScale = scale; externalX = x; externalY = y;
        if (externalPlacement != ExternalPlacement.Custom && changed) { externalPlacement = ExternalPlacement.Custom; Changed(nameof(ExternalPlacement)); }
        Changed(nameof(ExternalScale)); Changed(nameof(ExternalOffsetX)); Changed(nameof(ExternalOffsetY)); Changed(nameof(ExternalBounds));
        if (render && changed) { PlaceExternalReference(); RefreshComparison(true); }
    }

    void ResetExternalPlacement()
    {
        if (externalSource is not { } s || CanvasSource is not { } c) return;
        externalPlacement = s.Rgba.Width == c.Width && s.Rgba.Height == c.Height ? ExternalPlacement.ActualSize : ExternalPlacement.MatchFrame; Changed(nameof(ExternalPlacement));
        ComputePresetPlacement(); PlaceExternalReference(); RefreshComparison(true); CompareStatus("Reference placement reset: " + ExternalReferenceInfo + ".");
    }

    /// <summary>Fills the numeric placement from the chosen preset.</summary>
    void ComputePresetPlacement()
    {
        if (externalSource is not { } source || CanvasSource is not { } c || externalPlacement == ExternalPlacement.Custom) return;
        var image = source.Rgba; double scale = 1, x = 0, y = 0; var visible = BoundsOf(image);
        if (externalPlacement == ExternalPlacement.MatchFrame && !visible.IsEmpty && FrameCanvasOf(selectedIndex, Math.Max(0, selectedFrame))?.Raster.VisibleBounds() is { IsEmpty: false } target)
        {
            // Visible height, horizontal center and bottom of the PNG match the current frame.
            scale = (double)target.Height / visible.Height;
            x = (target.Left + target.Right) / 2.0 - (visible.Left + visible.Right) / 2.0 * scale; y = target.Bottom - visible.Bottom * scale;
        }
        else if (externalPlacement != ExternalPlacement.ActualSize && (image.Width != c.Width || image.Height != c.Height))
        {
            scale = Math.Min((double)c.Width / image.Width, (double)c.Height / image.Height);
            x = (c.Width - image.Width * scale) / 2; y = (c.Height - image.Height * scale) / 2;
        }
        externalScale = Math.Round(scale * 100, 2); externalX = (int)Math.Round(x, MidpointRounding.AwayFromZero); externalY = (int)Math.Round(y, MidpointRounding.AwayFromZero);
        Changed(nameof(ExternalScale)); Changed(nameof(ExternalOffsetX)); Changed(nameof(ExternalOffsetY)); Changed(nameof(ExternalBounds));
    }

    void PlaceExternalReference()
    {
        var source = externalSource!; var image = source.Rgba; var c = CanvasSource!; string how;
        if (externalScale == 100 && externalX == 0 && externalY == 0 && image.Width == c.Width && image.Height == c.Height)
        { externalReference = ExternalRaster(source, c) ?? CanvasRaster.FromRgba(image, c.Width, c.Height); how = "1:1 at 0,0"; }
        else if (externalScale == 100)
        { externalReference = CanvasRaster.FromRgba(image, c.Width, c.Height, externalX, externalY); how = $"1:1 at {externalX},{externalY}"; }
        else
        {
            var transform = new AnimationTransform(externalScale / 100, externalX, externalY);
            externalReference = CanvasRaster.FromRgba(BatchGeometry.Render(image, transform, c.Width, c.Height, ScaleMethod.Smooth, true), c.Width, c.Height);
            how = externalPlacement switch { ExternalPlacement.MatchFrame => "matched to the frame", ExternalPlacement.FitCanvas => "fit to canvas", _ => "custom" }
                + string.Create(CultureInfo.InvariantCulture, $" ({externalScale:0.##} % at {externalX},{externalY})");
        }
        ExternalReferenceInfo = $"{Path.GetFileName(externalReferencePath)} · {image.Width}×{image.Height} {how}" + (externalReference.IsIndexed ? " · palette indices" : " · RGBA, alpha ≥ 128");
        if (ExternalSourceImage == null || !ReferenceEquals(lastGhostSource, source)) { lastGhostSource = source; ExternalSourceImage = ToBitmapSource(image); Changed(nameof(ExternalSourceImage)); }
        mappedExternal = null; Changed(nameof(ExternalVisibleBounds)); Changed(nameof(ExternalBounds));
    }
    PngImportSource? lastGhostSource;

    static BoundsRect BoundsOf(RgbaBitmap image)
    {
        var px = image.ToArray(); int l = image.Width, t = image.Height, r = 0, b = 0;
        for (int y = 0; y < image.Height; y++) for (int x = 0; x < image.Width; x++)
            if (px[(y * image.Width + x) * 4 + 3] >= 128) { l = Math.Min(l, x); r = Math.Max(r, x + 1); t = Math.Min(t, y); b = Math.Max(b, y + 1); }
        return r > l ? new(l, t, r, b) : BoundsRect.Empty;
    }

    /// <summary>An indexed PNG saved with the character palette (same colors at the same indices) keeps its exact indices, so palette
    /// index comparison stays meaningful. Any other PNG is compared by color.</summary>
    static CanvasRaster? ExternalRaster(PngImportSource source, IFrameCanvasSource m)
    {
        if (source.Indices == null || source.Palette == null || source.Rgba.Width != m.Width || source.Rgba.Height != m.Height) return null;
        var rgba = source.Rgba.ToArray(); var indices = new byte[source.Indices.Length];
        for (int i = 0; i < indices.Length; i++)
        {
            byte index = source.Indices[i];
            if (rgba[i * 4 + 3] < 128) { indices[i] = m.TransparentIndex; continue; }
            if (index >= m.Palette.Count || index == m.TransparentIndex || (m.Palette[index] & 0xFFFFFF) != (source.Palette[index] & 0xFFFFFF)) return null;
            indices[i] = index;
        }
        return CanvasRaster.FromIndices(m.Width, m.Height, indices, m.Palette, m.TransparentIndex);
    }

    void ResetComparisonSession()
    {
        // A newly opened character or project starts in Preview mode, without the previous session's reference, selection, presets or proposals.
        StopBlink(); if (editWorkspace) EditMode = false;
        fixedReference = null; fixedAcsReference = null; externalReference = null; externalSource = null; externalReferencePath = null; ExternalReferenceInfo = ""; Changed(nameof(HasExternalReference));
        ExternalSourceImage = null; lastGhostSource = null; Changed(nameof(ExternalSourceImage));
        canvasRenderer = null; acsRenderer = null; rendererKey = default; canvasCache.Clear(); compareKey = ""; selection = null; SelectionChanged(); ClearAnalysis();
        repairPreview = null; Changed(nameof(IsRepairPreviewActive)); transformActive = false; transformSuspended = false; Changed(nameof(IsTransformActive)); ClearPaintPreview();
        activeRegionPreset = null; RefreshRegionPresets(); ResetAnimationScope(); ResetRepairPropagation();
        if (referenceChoice is ReferenceChoice.Frame or ReferenceChoice.External) { referenceChoice = ReferenceChoice.Previous; Changed(nameof(ReferenceChoice)); }
        referenceLocked = false; Changed(nameof(ReferenceLocked));
    }

    /// <summary>Resolves the reference to an (animation, frame) of the character, or null (none, external, or out of range).</summary>
    public (int Animation, int Frame)? ResolveReference()
    {
        if (document == null) return null;
        var model = document.Project?.Model; var character = document.Acs?.Character;
        if (model == null && character == null) return null;
        int frames = model != null ? model.Animations.ElementAtOrDefault(selectedIndex)?.Frames.Count ?? 0 : (uint)selectedIndex < (uint)character!.Animations.Length ? character.Animations[selectedIndex].Frames.Length : 0;
        switch (referenceChoice)
        {
            case ReferenceChoice.Previous: return selectedFrame > 0 ? (selectedIndex, selectedFrame - 1) : null;
            case ReferenceChoice.Next: return selectedFrame >= 0 && selectedFrame < frames - 1 ? (selectedIndex, selectedFrame + 1) : null;
            case ReferenceChoice.First: return frames > 0 ? (selectedIndex, 0) : null;
            case ReferenceChoice.Last: return frames > 0 ? (selectedIndex, frames - 1) : null;
            case ReferenceChoice.Frame when model != null && fixedReference is { } f:
                int a = model.Animations.IndexOf(f.Animation); if (a < 0) return null;
                int i = f.Animation.Frames.IndexOf(f.Frame); return i < 0 ? null : (a, i);
            case ReferenceChoice.Frame when character != null && fixedAcsReference is { } r:
                return (uint)r.Animation < (uint)character.Animations.Length && (uint)r.Frame < (uint)character.Animations[r.Animation].Frames.Length ? r : null;
            default: return null;
        }
    }

    /// <summary>The frame canvas of (animation, frame), cached until the project changes through history.</summary>
    public FrameCanvas? FrameCanvasOf(int animation, int frame) => SubjectCanvasOf(animation, frame, CompareSubject.BaseFrame, MouthShape.Closed, out _);

    /// <summary>The frame canvas for a comparison subject (B3 mouth overlays). <paramref name="problem"/> explains a missing overlay.</summary>
    FrameCanvas? SubjectCanvasOf(int animation, int frame, CompareSubject subject, MouthShape shape, out string? problem)
    {
        problem = null;
        if (document == null) return null;
        var key = (document, history?.Revision ?? -1);
        if ((canvasRenderer == null && acsRenderer == null) || rendererKey != key)
        {
            canvasRenderer = document.Project != null ? new(document.Project) : null; acsRenderer = document.Project == null && document.Acs != null ? new(document.Acs) : null;
            rendererKey = key; canvasCache.Clear();
        }
        IFrameCanvasSource? source = (IFrameCanvasSource?)canvasRenderer ?? acsRenderer; if (source == null) return null;
        if ((uint)animation >= (uint)source.AnimationCount || (uint)frame >= (uint)source.FrameCount(animation)) return null;
        var cacheKey = (animation, frame, subject == CompareSubject.BaseFrame ? -1 : (int)subject * 16 + (int)shape);
        if (canvasCache.TryGetValue(cacheKey, out var hit)) return hit;
        if (canvasCache.Count >= 16) canvasCache.Clear();
        try
        {
            var canvas = subject == CompareSubject.BaseFrame ? source.Render(animation, frame) : source.RenderMouth(animation, frame, shape, subject == CompareSubject.MouthOverlay);
            canvasCache[cacheKey] = canvas; return canvas;
        }
        catch (NotSupportedException ex) when (subject != CompareSubject.BaseFrame) { problem = ex.Message; return null; }
        catch (Exception ex) when (ex is NotSupportedException or AcsFormatException or KeyNotFoundException) { CompareStatus("Cannot composite the frame: " + ex.Message); return null; }
    }

    /// <summary>The project renderer (editable projects only; null for a read-only ACS).</summary>
    public ProjectCanvasRenderer? CanvasRenderer { get { _ = FrameCanvasOf(-1, -1); return canvasRenderer; } }

    /// <summary>The reference canvas: a frame of the character, or the external PNG.</summary>
    internal CanvasRaster? ReferenceCanvas() => referenceChoice == ReferenceChoice.External ? externalReference
        : ResolveReference() is { } r ? FrameCanvasOf(r.Animation, r.Frame)?.Raster : null;

    string DescribeReference()
    {
        if (referenceChoice == ReferenceChoice.None) return referenceNotice ?? "No reference";
        referenceNotice = null;
        if (referenceChoice == ReferenceChoice.External) return externalReference == null ? "No external PNG loaded" : ExternalReferenceInfo;
        if (referenceChoice == ReferenceChoice.Frame && (fixedReference != null || fixedAcsReference != null) && ResolveReference() == null) return "Reference frame no longer exists";
        if (ResolveReference() is not { } r) return referenceChoice switch { ReferenceChoice.Previous => "No previous frame", ReferenceChoice.Next => "No next frame", _ => "No reference frame" };
        string animation = r.Animation == selectedIndex ? "" : " · " + CanvasSource!.AnimationName(r.Animation);
        return $"Frame {r.Frame + 1}{animation}" + (referenceLocked ? " (locked)" : "");
    }

    /// <summary>Recomputes the comparison when its inputs changed. <paramref name="force"/> recomputes even when they look unchanged.</summary>
    void RefreshComparison(bool force)
    {
        // References, the selection, presets and analysis belong to one document session.
        if (!ReferenceEquals(document, comparisonDocument)) { comparisonDocument = document; ResetComparisonSession(); }
        if ((fixedReference != null || fixedAcsReference != null) && document != null && referenceChoice == ReferenceChoice.Frame && ResolveReference() == null)
        {
            // The fixed reference frame was deleted or replaced; say so once and fall back to no reference.
            fixedReference = null; fixedAcsReference = null; referenceChoice = ReferenceChoice.None; Changed(nameof(ReferenceChoice)); referenceLocked = false; Changed(nameof(ReferenceLocked));
            referenceNotice = "Reference frame was deleted or replaced";
            CompareStatus("The reference frame was deleted or replaced; the reference was cleared."); RefreshComparisonCommands();
        }
        ReferenceText = DescribeReference(); Changed(nameof(HasReference)); UpdateReferenceMarkers();
        if (!IsCompareVisible) { if (CompareImage != null) { CompareImage = null; ReferenceImage = null; } return; }
        string key = string.Join("|", document?.GetHashCode(), history?.Revision, selectedIndex, selectedFrame, selectedLayer, compareView, referenceChoice, transformActive, transformCompareOriginal, CurrentTransform(),
            repairPreview?.GetHashCode(), repairShowsChanges, ActiveSubject, compareMouthShape, referenceMouthShape, editTab, showComparisonInTools,
            ResolveReference(), externalReferencePath, externalReference?.GetHashCode(), onionOpacity, onionTint, compareSwap, differenceTolerance, differenceDimmed, compareScope, selection?.Version,
            blinkShowsReference, referenceLocked);
        if (!force && key == compareKey) return;
        compareKey = key; RenderComparison();
    }

    /// <summary>The effective view: the Tools tab of a project shows the plain current frame unless the comparison overlay is switched on
    /// there. A read-only ACS (Inspect) always shows the comparison, consistent with <see cref="IsCompareVisible"/>.</summary>
    CompareView EffectiveView => (editTab == EditTab.Tools && !showComparisonInTools && !IsInspectionOnly) || editTab == EditTab.Diagnostics && !diagnosticsShowComparison ? CompareView.Current : compareView;

    void RenderComparison()
    {
        var subject = ActiveSubject; string? problem = null, referenceProblem = null;
        var current = subject == CompareSubject.BaseFrame ? FrameCanvasOf(selectedIndex, selectedFrame) : SubjectCanvasOf(selectedIndex, selectedFrame, subject, compareMouthShape, out problem);
        if (current == null && problem != null && FrameCanvasOf(selectedIndex, selectedFrame) is { } baseFrame)
        {
            // A missing overlay record is reported explicitly; another shape is never substituted.
            LastComparison = null; CompareBounds = BoundsRect.Empty; StopBlink(); CompareImage = ToBitmapSource(baseFrame.Raster.ToBitmap()); ReferenceImage = null;
            CompareSummary = "Not compared: " + problem; return;
        }
        if (current == null) { CompareImage = null; ReferenceImage = null; CompareSummary = "No frame selected"; CompareBounds = BoundsRect.Empty; LastComparison = null; return; }
        CanvasRaster? reference;
        if (subject != CompareSubject.BaseFrame && referenceChoice != ReferenceChoice.External)
            reference = ResolveReference() is { } r ? SubjectCanvasOf(r.Animation, r.Frame, subject, referenceMouthShape ?? compareMouthShape, out referenceProblem)?.Raster : null;
        else reference = ReferenceCanvas();
        var (target, source, region) = ScopedRasters(current, reference);
        // A2: while a transform is previewed, the current frame is shown transformed, against the original or the reference.
        if (transformActive && TransformPreview(current) is { } transformed) { if (transformCompareOriginal) source = target; target = transformed; }
        else if (transformActive && transformCompareOriginal) source = target;
        // A3: a repair preview shows the proposed frame, against the current frame (what changes) or the reference (what remains).
        if (repairPreview is { } proposal && proposal.Animation == selectedIndex && proposal.Frame == selectedFrame && compareScope != CompareScope.SelectedLayer && subject == CompareSubject.BaseFrame)
        { if (repairShowsChanges) source = proposal.Original; target = proposal.Result; }
        var view = EffectiveView;
        if (source == null || view == CompareView.Current && !ShowsDifferenceOptionsFor(view))
        {
            LastComparison = source == null ? null : FrameComparison.Compare(target, source, new(DifferenceKind.Pixel, differenceTolerance), region);
            CompareBounds = BoundsRect.Empty; StopBlink();
            CompareImage = ToBitmapSource(target.ToBitmap()); ReferenceImage = null;
            CompareSummary = referenceProblem != null ? "Not compared: reference " + referenceProblem[0].ToString().ToLowerInvariant() + referenceProblem[1..]
                : source == null ? (referenceChoice == ReferenceChoice.None ? "Choose a reference to compare." : ReferenceText + ".") : LastComparison!.Summary;
            return;
        }
        var kind = view switch { CompareView.AlphaDifference => DifferenceKind.Alpha, CompareView.IndexDifference => DifferenceKind.PaletteIndex, _ => DifferenceKind.Pixel };
        var result = FrameComparison.Compare(target, source, new(kind, kind == DifferenceKind.Pixel ? differenceTolerance : 0), region);
        LastComparison = result;
        CompareBounds = ShowsDifferenceOptionsFor(view) ? result.Bounds : BoundsRect.Empty;
        RgbaBitmap picture = view switch
        {
            CompareView.Reference => source.ToBitmap(),
            CompareView.OnionSkin => ComparisonRendering.Onion(target, source, onionOpacity / 100.0, onionTint, compareSwap),
            CompareView.Blink => (blinkShowsReference ? source : target).ToBitmap(),
            CompareView.PixelDifference or CompareView.AlphaDifference or CompareView.IndexDifference =>
                ComparisonRendering.Differences(result, target, differenceDimmed ? DifferenceBackdrop.DimmedCurrent : DifferenceBackdrop.None, region),
            _ => target.ToBitmap(),
        };
        CompareImage = ToBitmapSource(picture);
        ReferenceImage = view == CompareView.SideBySide ? ToBitmapSource(source.ToBitmap()) : null;
        string scope = compareScope switch { CompareScope.SelectedLayer => " · layer " + (selectedLayer + 1), CompareScope.Selection => region == null ? "" : $" · selection {region.Count:N0} px", _ => "" };
        string what = subject switch { CompareSubject.MouthOverlay => $" · {compareMouthShape} overlay", CompareSubject.FrameWithMouth => $" · frame + {compareMouthShape}", _ => "" }
            + (subject != CompareSubject.BaseFrame && referenceMouthShape is { } other && other != compareMouthShape ? $" vs {other}" : "");
        CompareSummary = (result.Limitation != null ? result.Limitation + " " : "") + result.Summary + scope + what
            + (current.HasOwnLayers || subject != CompareSubject.BaseFrame ? "" : $" · frame {current.Frame + 1} holds the pose of frame {current.SourceFrame + 1}")
            + (current.Limitation != null ? " · " + current.Limitation : "");
        if (view == CompareView.Blink) StartBlink(); else StopBlink();
    }

    static bool ShowsDifferenceOptionsFor(CompareView view) => view is CompareView.PixelDifference or CompareView.AlphaDifference or CompareView.IndexDifference;

    /// <summary>The rasters and region for the chosen scope: the whole composite, the selected layer alone (placed on the canvas;
    /// the reference frame's layer of the same number), or the selection mask.</summary>
    (CanvasRaster Target, CanvasRaster? Source, CanvasMask? Region) ScopedRasters(FrameCanvas current, CanvasRaster? reference)
    {
        if (compareScope == CompareScope.Selection) return (current.Raster, reference, selection is { IsEmpty: false } ? selection : null);
        // The selected-layer scope needs project layers and the base frame; otherwise the whole composite is compared.
        if (compareScope != CompareScope.SelectedLayer || document?.Project is not { } project || !current.HasOwnLayers || ActiveSubject != CompareSubject.BaseFrame) return (current.Raster, reference, null);
        var layers = project.Model.Animations[selectedIndex].Frames[current.SourceFrame].Layers;
        if ((uint)selectedLayer >= (uint)layers.Count) return (current.Raster, reference, null);
        CanvasRaster? Layer(int animation, int frame, int index)
        {
            var frameLayers = project.Model.Animations[animation].Frames[frame].Layers;
            if ((uint)index >= (uint)frameLayers.Count) return null;
            var m = project.Model.Metadata;
            return CanvasRaster.FromIndices(m.Width, m.Height, ProjectBitmapEditing.LayerCanvas(CanvasRenderer!, animation, frame, index), m.Palette, m.TransparentIndex);
        }
        var target = Layer(selectedIndex, current.SourceFrame, selectedLayer)!;
        CanvasRaster? source = reference;
        if (referenceChoice != ReferenceChoice.External && ResolveReference() is { } r && FrameCanvasOf(r.Animation, r.Frame) is { HasOwnLayers: true } rc)
            source = Layer(r.Animation, rc.SourceFrame, selectedLayer);
        return (target, source, null);
    }

    void StartBlink()
    {
        if (blinkTimer != null) return;
        blinkTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(blinkInterval) };
        blinkTimer.Tick += (_, _) =>
        {
            if (!IsCompareVisible || EffectiveView != CompareView.Blink || disposed || document == null) { StopBlink(); return; }
            blinkShowsReference = !blinkShowsReference; Changed(nameof(BlinkShowsReference)); RefreshComparison(false);
        };
        blinkTimer.Start();
    }

    void StopBlink()
    {
        if (blinkTimer == null) return;
        blinkTimer.Stop(); blinkTimer = null; if (blinkShowsReference) { blinkShowsReference = false; Changed(nameof(BlinkShowsReference)); }
    }

    /// <summary>True while the blink timer runs (for tests and the view).</summary>
    public bool IsBlinking => blinkTimer != null;

    void UpdateReferenceMarkers()
    {
        var r = referenceChoice == ReferenceChoice.External ? null : ResolveReference();
        foreach (var row in FrameRows) row.Review.IsReference = r is { } x && x.Animation == selectedIndex && x.Frame == row.Index;
    }

    void CompareStatus(string text) => StructureStatus = text;

    internal static BitmapSource ToBitmapSource(RgbaBitmap bitmap)
    {
        var buffer = new byte[bitmap.ByteLength]; bitmap.CopyToBgra(buffer);
        var source = BitmapSource.Create(bitmap.Width, bitmap.Height, 96, 96, PixelFormats.Bgra32, null, buffer, bitmap.Width * 4); source.Freeze(); return source;
    }
}

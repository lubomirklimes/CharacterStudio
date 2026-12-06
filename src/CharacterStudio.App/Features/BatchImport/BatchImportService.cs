using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>Per-GIF choices of a batch import (all editable and stored in the project).</summary>
public sealed class BatchFileSettings
{
    public string File { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Include { get; set; } = true;
    /// <summary>When an animation with the same name exists, replace its frames (otherwise the file is skipped as a conflict).</summary>
    public bool Replace { get; set; } = true;
    /// <summary>Scale reference; null chooses automatically.</summary>
    public ScaleReference? Reference { get; set; }
    public double ScaleAdjust { get; set; } = 1.0;
    public int OffsetX { get; set; }
    public int OffsetY { get; set; }
    public int ReferenceFrame { get; set; }
}

/// <summary>A reviewed state suggestion.</summary>
public sealed class BatchStateChoice
{
    public string State { get; set; } = "";
    public string Animation { get; set; } = "";
    public string Reason { get; set; } = "";
    public bool Apply { get; set; } = true;
}

/// <summary>Everything needed to repeat or adjust a batch import. Source files are only read.</summary>
public sealed class BatchImportSettings
{
    public int Version { get; set; } = 1;
    public string SourceFolder { get; set; } = "";
    public List<BatchFileSettings> Files { get; set; } = [];
    public string? MasterFile { get; set; }
    public int MasterFrame { get; set; }
    public int CanvasWidth { get; set; } = 256;
    public int CanvasHeight { get; set; } = 256;
    /// <summary>Keep every GIF at its own size (scale 1) and position: the GIF canvas is centered horizontally and bottom-aligned
    /// on the character canvas (identical sizes map 1:1), then moved by the per-file offset. Height, anchor and scale matching
    /// are not used. For artwork already drawn on the character's canvas, such as production exports.</summary>
    public bool KeepSourceScale { get; set; }
    public int CharacterHeight { get; set; } = 200;
    public int AnchorX { get; set; } = 128;
    public int AnchorY { get; set; } = 250;
    public ScaleMethod Method { get; set; } = ScaleMethod.Nearest;
    public bool PreserveOutline { get; set; } = true;
    public BackgroundCleanupOptions Cleanup { get; set; } = new(DefringePasses: 1, FringeTolerance: 96, DarkenEdges: true);
    public PaletteStrategy Palette { get; set; } = PaletteStrategy.Rebuild;
    public double Dither { get; set; }
    public bool RemoveUnusedImages { get; set; } = true;
    public bool ReplaceStates { get; set; }
    public List<BatchStateChoice> States { get; set; } = [];

    public static readonly JsonSerializerOptions Json = new() { WriteIndented = false, Converters = { new JsonStringEnumConverter() } };
    public string ToJson() => JsonSerializer.Serialize(this, Json);
    public static BatchImportSettings? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try { return JsonSerializer.Deserialize<BatchImportSettings>(json, Json); } catch (JsonException) { return null; }
    }
}

/// <summary>One decoded source GIF with its cleaned frames and measurements (for the current cleanup options).</summary>
public sealed class BatchSource
{
    public required string Path { get; init; }
    public required GifAnimation Gif { get; init; }
    public string FileName => System.IO.Path.GetFileName(Path);
    public int TotalMs => Gif.Frames.Sum(f => GifTiming.ToTicks(f.DelayCentiseconds, GifTiming.BrowserMinimumCentiseconds) * 10);
    public int ZeroDelayFrames => Gif.Frames.Count(f => f.DelayCentiseconds <= 1);
    public IReadOnlyList<RgbaBitmap> Cleaned { get; internal set; } = [];
    public CleanupStatistics Cleanup { get; internal set; } = CleanupStatistics.None;
    public AnimationMetrics Metrics { get; internal set; } = null!;
    internal BackgroundCleanupOptions? CleanedWith;
    /// <summary>Source problems independent of settings (border contact, varying background, zero delays, single frame).</summary>
    public List<string> SourceIssues { get; } = [];
    /// <summary>The GIF already has a transparent background (nothing to remove).</summary>
    public bool AlreadyTransparent { get; internal set; }
}

/// <summary>The planned result for one included animation.</summary>
public sealed record BatchItemPlan(BatchFileSettings Settings, BatchSource Source, ScaleReference Reference, AnimationTransform Transform, int ReplaceIndex,
    (int Left, int Top, int Right, int Bottom) Clipping, double ScaleVersusAuto, IReadOnlyList<RgbaBitmap> Rendered, IReadOnlyList<string> Warnings)
{
    public bool Clipped => Clipping.Left + Clipping.Top + Clipping.Right + Clipping.Bottom > 0;
    public string Action => ReplaceIndex >= 0 ? "Replace" : "New";
}

/// <summary>A complete batch plan: placed frames, the shared palette and its quality, and the project request.</summary>
public sealed record BatchPlan(IReadOnlyList<BatchItemPlan> Items, uint[] Palette, PaletteQuality Quality, AnimationBatchRequest Request,
    IReadOnlyDictionary<BatchItemPlan, (int ExactPixels, int ApproximatePixels, int MaxError, int HaloPixels)> Mapping);

/// <summary>Batch GIF analysis, cleanup, geometry, shared palette and project request building. No WPF types.</summary>
public static class BatchImportService
{
    public const int MaxSourceBytes = 64 * 1024 * 1024;

    /// <summary>Animation name from a file name: letters and digits only, starting with a letter (spaces and punctuation dropped).</summary>
    public static string NameFromFile(string file)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(file);
        var chars = stem.Where(c => char.IsLetterOrDigit(c) && c < 128).ToArray();
        string name = new(chars);
        if (name.Length == 0 || !char.IsLetter(name[0])) name = "Animation" + name;
        return name.Length > 128 ? name[..128] : name;
    }

    /// <summary>Decodes every GIF in <paramref name="folder"/> (sorted by name). Unreadable files are reported, not thrown.</summary>
    public static (List<BatchSource> Sources, List<string> Errors, List<string> Images) Discover(string folder, CancellationToken token = default)
    {
        var sources = new List<BatchSource>(); var errors = new List<string>();
        var files = Directory.GetFiles(folder, "*.gif").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToArray();
        var images = Directory.GetFiles(folder, "*.png").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        var decoded = new BatchSource?[files.Length]; var failures = new string?[files.Length];
        Parallel.For(0, files.Length, new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) }, i =>
        {
            try
            {
                if (new FileInfo(files[i]).Length > MaxSourceBytes) throw new FormatException("larger than 64 MiB");
                var gif = GifDecoder.Decode(File.ReadAllBytes(files[i]));
                var source = new BatchSource { Path = files[i], Gif = gif };
                var corners = gif.Frames.Select(f => ImageCleanup.DetectBackground(f.Image)).Distinct().Count();
                if (corners > 1) source.SourceIssues.Add("Background color varies between frames");
                if (source.ZeroDelayFrames > 0) source.SourceIssues.Add($"{source.ZeroDelayFrames} zero-delay frame(s) shown for 100 ms");
                if (gif.Frames.Count == 1) source.SourceIssues.Add("Single frame");
                source.AlreadyTransparent = gif.Frames[0].Image.ToArray()[3] < 128;
                decoded[i] = source;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or ArgumentException) { failures[i] = $"{System.IO.Path.GetFileName(files[i])}: {ex.Message}"; }
        });
        sources.AddRange(decoded.Where(s => s != null)!); errors.AddRange(failures.Where(e => e != null)!);
        return (sources, errors, images);
    }

    /// <summary>Cleans and measures a source's frames for <paramref name="options"/> (cached until the options change).</summary>
    public static void Prepare(BatchSource source, BackgroundCleanupOptions options)
    {
        if (source.CleanedWith == options && source.Cleaned.Count > 0) return;
        var stats = CleanupStatistics.None; var cleaned = new RgbaBitmap[source.Gif.Frames.Count];
        for (int i = 0; i < cleaned.Length; i++) { var (image, s) = ImageCleanup.Clean(source.Gif.Frames[i].Image, options); cleaned[i] = image; stats = stats.Add(s); }
        source.Cleaned = cleaned; source.Cleanup = stats; source.Metrics = AnimationMetrics.Measure(cleaned); source.CleanedWith = options;
    }

    /// <summary>Settings for a folder: previous choices are kept for files that are still there; new files get defaults.</summary>
    public static BatchImportSettings Reconcile(BatchImportSettings? previous, string folder, IReadOnlyList<BatchSource> sources, IReadOnlyList<string> existingAnimations)
    {
        // Character-level choices (canvas, geometry mode, palette, cleanup) carry over to another folder, so a character can be
        // imported in several groups; per-file choices are matched by file name below. Without previous settings, defaults apply.
        var settings = previous ?? new BatchImportSettings { SourceFolder = folder };
        settings.SourceFolder = folder;
        var byFile = settings.Files.ToDictionary(f => f.File, StringComparer.OrdinalIgnoreCase);
        settings.Files = sources.Select(s => byFile.TryGetValue(s.FileName, out var f) ? f : new BatchFileSettings { File = s.FileName, Name = NameFromFile(s.FileName) }).ToList();
        if (settings.MasterFile == null || !settings.Files.Any(f => f.File.Equals(settings.MasterFile, StringComparison.OrdinalIgnoreCase)))
            settings.MasterFile = settings.Files.FirstOrDefault(f => existingAnimations.Any(a => a.Equals(f.Name, StringComparison.OrdinalIgnoreCase)))?.File ?? settings.Files.FirstOrDefault()?.File;
        return settings;
    }

    /// <summary>Places, renders and maps every included animation, and builds the project request (nothing is changed).</summary>
    public static BatchPlan Plan(BatchImportSettings settings, IReadOnlyList<BatchSource> sources, ProjectDocument project, CancellationToken token = default)
    {
        var meta = project.Model.Metadata; byte key = meta.TransparentIndex;
        var geometry = new CharacterGeometry(settings.CanvasWidth, settings.CanvasHeight, settings.CharacterHeight, settings.AnchorX, settings.AnchorY, settings.Method, settings.PreserveOutline);
        var bySource = sources.ToDictionary(s => s.FileName, StringComparer.OrdinalIgnoreCase);
        var included = settings.Files.Where(f => f.Include && bySource.ContainsKey(f.File)).ToList();
        if (included.Count == 0) throw new InvalidOperationException("Include at least one animation.");
        foreach (var f in included) Prepare(bySource[f.File], settings.Cleanup);
        var masterSettings = included.FirstOrDefault(f => f.File.Equals(settings.MasterFile, StringComparison.OrdinalIgnoreCase)) ?? included[0];
        var master = bySource[masterSettings.File]; Prepare(master, settings.Cleanup);
        int masterFrame = Math.Clamp(settings.MasterFrame, 0, master.Cleaned.Count - 1);

        var existing = project.Model.Animations.Select(a => a.Name).ToList();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<BatchItemPlan>();
        foreach (var file in included)
        {
            token.ThrowIfCancellationRequested();
            var source = bySource[file.File]; var warnings = new List<string>(source.SourceIssues);
            int frame = Math.Clamp(file.ReferenceFrame, 0, source.Cleaned.Count - 1);
            ScaleReference reference; AnimationTransform transform; double versusAuto = 1;
            if (settings.KeepSourceScale)
            {
                reference = ScaleReference.SourceSize;
                transform = new(1, (geometry.CanvasWidth - source.Gif.Width) / 2 + file.OffsetX, geometry.CanvasHeight - source.Gif.Height + file.OffsetY);
            }
            else
            {
                var auto = BatchGeometry.SuggestReference(master.Metrics, masterFrame, source.Metrics, frame);
                reference = file.Reference ?? auto;
                transform = BatchGeometry.Place(geometry, master.Metrics, masterFrame, source.Metrics, frame, reference, file.ScaleAdjust, file.OffsetX, file.OffsetY);
                var autoTransform = BatchGeometry.Place(geometry, master.Metrics, masterFrame, source.Metrics, frame, auto);
                versusAuto = transform.Scale / autoTransform.Scale;
            }
            var clip = BatchGeometry.Clipping(geometry, source.Metrics, transform);
            int replace = existing.FindIndex(n => n.Equals(file.Name, StringComparison.OrdinalIgnoreCase));
            if (!names.Add(file.Name)) warnings.Add("Duplicate name in this batch");
            if (replace >= 0 && !file.Replace) warnings.Add("Name already exists; enable Replace or rename");
            if (clip.Left + clip.Top + clip.Right + clip.Bottom > 0) warnings.Add($"Clipped by the canvas (L{clip.Left} T{clip.Top} R{clip.Right} B{clip.Bottom} px)");
            if (source.Metrics.TouchesSourceBorder) warnings.Add("Touches the GIF border (may be cut off in the source)");
            if (Math.Abs(versusAuto - 1) > 0.25) warnings.Add($"Scale differs {versusAuto:P0} from the automatic match");
            double removedShare = (double)source.Cleanup.Removed / Math.Max(1, source.Gif.Width * source.Gif.Height * source.Gif.Frames.Count);
            if (settings.Cleanup.Enabled && !source.AlreadyTransparent && removedShare < 0.05) warnings.Add("Little background removed — check transparency");
            var rendered = source.Cleaned.Select(c => BatchGeometry.Render(c, transform, geometry.CanvasWidth, geometry.CanvasHeight, geometry.Method, geometry.PreserveOutline)).ToArray();
            items.Add(new(file, source, reference, transform, replace >= 0 && file.Replace ? replace : -1, clip, versusAuto, rendered, warnings));
        }
        if (items.Any(i => i.Warnings.Contains("Duplicate name in this batch"))) throw new InvalidOperationException("Two included animations have the same name. Rename one of them.");
        if (items.Any(i => i.ReplaceIndex < 0 && existing.Any(n => n.Equals(i.Settings.Name, StringComparison.OrdinalIgnoreCase))))
            throw new InvalidOperationException("An included animation's name already exists. Enable Replace or rename it.");

        // Shared palette: batch colors plus the colors of existing images that stay in the character.
        var histogram = BatchPalette.Histogram(items.SelectMany(i => i.Rendered));
        bool replacesAll = project.Model.Animations.Count > 0 && Enumerable.Range(0, project.Model.Animations.Count).All(a => items.Any(i => i.ReplaceIndex == a));
        if (!(settings.RemoveUnusedImages && replacesAll))
            foreach (var (color, count) in ExistingColors(project)) histogram[color] = histogram.GetValueOrDefault(color) + count;
        uint[] palette; byte[]? remap = null;
        if (settings.Palette == PaletteStrategy.Rebuild)
        {
            palette = BatchPalette.Build(histogram, key);
            remap = BatchPalette.Remap(meta.Palette, key, palette, key);
        }
        else palette = meta.Palette;
        var quality = BatchPalette.Measure(histogram, palette, key);

        var mapper = new PaletteMapper(palette, key); var mapping = new Dictionary<BatchItemPlan, (int, int, int, int)>();
        var requestItems = new List<AnimationBatchItem>();
        foreach (var item in items)
        {
            var frames = new List<IndexedFrameImport>(); int exact = 0, approx = 0, max = 0, light = 0;
            for (int i = 0; i < item.Rendered.Count; i++)
            {
                var m = settings.Dither > 0 ? mapper.MapDithered(item.Rendered[i], settings.Dither) : mapper.Map(item.Rendered[i]);
                exact += m.ExactPixels; approx += m.ApproximatePixels; max = Math.Max(max, m.MaxColorError);
                light += ImageCleanup.HaloPixels(item.Rendered[i]);
                frames.Add(Crop(m.Indices, geometry.CanvasWidth, geometry.CanvasHeight, key, GifTiming.ToTicks(item.Source.Gif.Frames[i].DelayCentiseconds, GifTiming.BrowserMinimumCentiseconds)));
            }
            mapping[item] = (exact, approx, max, light);
            requestItems.Add(new(item.Settings.Name, frames, item.ReplaceIndex));
        }

        // States: keep existing mappings; add (or with ReplaceStates, replace) the reviewed suggestions.
        var states = project.Model.States.Select(s => new ProjectState { Name = s.Name, Animations = s.Animations.ToList() }).ToList();
        var finalNames = project.Model.Animations.Select(a => a.Name).Concat(items.Where(i => i.ReplaceIndex < 0).Select(i => i.Settings.Name)).ToList();
        foreach (var group in settings.States.Where(c => c.Apply && finalNames.Any(n => n.Equals(c.Animation, StringComparison.OrdinalIgnoreCase))).GroupBy(c => c.State, StringComparer.OrdinalIgnoreCase))
        {
            var state = states.FirstOrDefault(s => s.Name.Equals(group.Key, StringComparison.OrdinalIgnoreCase));
            if (state == null) states.Add(state = new ProjectState { Name = group.Key });
            else if (settings.ReplaceStates) state.Animations.Clear();
            foreach (var choice in group) if (!state.Animations.Any(a => a.Equals(choice.Animation, StringComparison.OrdinalIgnoreCase))) state.Animations.Add(finalNames.First(n => n.Equals(choice.Animation, StringComparison.OrdinalIgnoreCase)));
        }

        // Existing animations that are not replaced keep their ground line on a resized canvas.
        int shiftX = (geometry.CanvasWidth - meta.Width) / 2, shiftY = geometry.CanvasHeight - meta.Height;
        var request = new AnimationBatchRequest(requestItems, settings.Palette == PaletteStrategy.Rebuild ? palette : null, remap,
            geometry.CanvasWidth, geometry.CanvasHeight, shiftX, shiftY, states, settings.RemoveUnusedImages, settings.ToJson());
        return new(items, palette, quality, request, mapping);
    }

    /// <summary>Defaults for a first import into a character: when every GIF already has a transparent background and exactly the
    /// character's canvas size, the artwork is taken as drawn for this canvas (keep size and placement); when, in addition, every
    /// opaque color of each GIF's first frame is an entry of the character palette, that palette is kept instead of rebuilt.</summary>
    public static (bool KeepSourceScale, bool KeepPalette) SuggestSourceDefaults(IReadOnlyList<BatchSource> sources, int canvasWidth, int canvasHeight, IReadOnlyList<uint> palette, byte key)
    {
        if (sources.Count == 0 || sources.Any(s => !s.AlreadyTransparent || s.Gif.Width != canvasWidth || s.Gif.Height != canvasHeight)) return (false, false);
        var colors = new HashSet<uint>(palette.Where((_, i) => i != key).Select(c => c & 0xFFFFFF));
        bool keep = sources.All(s =>
        {
            var p = s.Gif.Frames[0].Image.ToArray();
            for (int i = 0; i < p.Length; i += 4) if (p[i + 3] >= 128 && !colors.Contains((uint)(p[i] << 16 | p[i + 1] << 8 | p[i + 2]))) return false;
            return true;
        });
        return (true, keep);
    }

    /// <summary>Stores only the visible bounding box of a canvas-sized frame; the layer offset places it.</summary>
    static IndexedFrameImport Crop(byte[] indices, int width, int height, byte key, ushort ticks)
    {
        int left = width, top = height, right = -1, bottom = -1;
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
            if (indices[y * width + x] != key) { if (x < left) left = x; if (x > right) right = x; if (y < top) top = y; if (y > bottom) bottom = y; }
        if (right < 0) return new(1, 1, [key], ticks, 0, 0);
        int w = right - left + 1, h = bottom - top + 1; var visible = new byte[w * h];
        for (int y = 0; y < h; y++) indices.AsSpan((top + y) * width + left, w).CopyTo(visible.AsSpan(y * w));
        return new(w, h, visible, ticks, (short)left, (short)top);
    }

    /// <summary>Color histogram of the existing images' visible pixels through the current palette.</summary>
    static Dictionary<uint, long> ExistingColors(ProjectDocument project)
    {
        var result = new Dictionary<uint, long>(); var meta = project.Model.Metadata;
        foreach (var image in project.Model.Images)
        {
            var data = project.ReadBlob(image.Indices); int stride = (image.Width + 3) & ~3;
            for (int y = 0; y < image.Height; y++) for (int x = 0; x < image.Width; x++)
            {
                byte index = data[y * stride + x]; if (index == meta.TransparentIndex || index >= meta.Palette.Length) continue;
                uint c = meta.Palette[index] & 0xFFFFFF; result[c] = result.GetValueOrDefault(c) + 1;
            }
        }
        return result;
    }

    /// <summary>Reviewed state suggestions for the included animation names (existing mappings are not suggested again).</summary>
    public static List<BatchStateChoice> SuggestStates(BatchImportSettings settings, ProjectDocument project)
    {
        var existing = project.Model.States.ToDictionary(s => s.Name, s => (IReadOnlyList<string>)s.Animations, StringComparer.OrdinalIgnoreCase);
        var previous = settings.States.ToDictionary(c => (c.State.ToUpperInvariant(), c.Animation.ToUpperInvariant()));
        return StateSuggestions.Suggest(settings.Files.Where(f => f.Include).Select(f => f.Name), existing)
            .Select(s => previous.TryGetValue((s.State.ToUpperInvariant(), s.Animation.ToUpperInvariant()), out var p) ? p
                // a suggestion for a state the character already has names that state as the character spells it (IdlingLevel1)
                : new BatchStateChoice { State = project.Model.States.FirstOrDefault(x => x.Name.Equals(s.State, StringComparison.OrdinalIgnoreCase))?.Name ?? s.State, Animation = s.Animation, Reason = s.Reason })
            .ToList();
    }
}

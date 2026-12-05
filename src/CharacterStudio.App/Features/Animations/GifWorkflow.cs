using System.IO;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>Options for converting a decoded GIF into project frames.</summary>
public sealed record GifImportOptions(bool ScaleToFit = true, bool Center = true, bool ZeroDelayAsBrowser = true, bool TransparentBackground = false, int BackgroundTolerance = 24, bool CropToContent = false);

/// <summary>Canvas and palette proposed for a new character built from a GIF: the visible content (after optional background
/// removal) with a small margin, scaled down only when it exceeds the authoring limit (ProjectDocument.MaxAuthoringDimension, 2048 px),
/// keeping its aspect ratio. GifWidth/GifHeight are the GIF's own canvas, for keeping the full canvas and placement instead.</summary>
public sealed record GifCharacterSuggestion(int Width, int Height, uint[] Palette, int ContentLeft, int ContentTop, int ContentWidth, int ContentHeight, double Scale, int SourceColors,
    int GifWidth = 0, int GifHeight = 0);

/// <summary>A reviewed GIF conversion: project-ready indexed frames, their palette-mapped preview, and what was lost.</summary>
public sealed record GifImportPlan(IReadOnlyList<IndexedFrameImport> Frames, IReadOnlyList<RgbaBitmap> Preview, IReadOnlyList<string> Report,
    int ExactPixels, int ApproximatePixels, int MaxColorError, int AdjustedDelays, int DistinctImages, int TotalMs);

// Animated GIF import/export. Decoding, palette mapping and encoding live in CharacterStudio.Core; the project change is one
// ProjectDocument.ImportIndexedAnimation history entry, and export uses the same composited frames as the preview.
public sealed partial class CharacterEditorViewModel
{
    public event Action? ExportGifRequested;
    /// <summary>Asks the window for a .gif destination, then calls <see cref="ExportGifAsync"/>; enabled like Export Sheet.</summary>
    public RelayCommand ExportGifCommand { get; private set; } = null!;
    void InitializeGif() => ExportGifCommand = new(() => ExportGifRequested?.Invoke(), () => CanExport && document != null);

    /// <summary>Converts a decoded GIF to the project's canvas and palette without changing the project.</summary>
    public GifImportPlan PlanGifImport(GifAnimation gif, GifImportOptions options)
    {
        var project = document?.Project ?? throw new InvalidOperationException("Open an editable project to import a GIF.");
        var meta = project.Model.Metadata; int width = meta.Width, height = meta.Height; byte key = meta.TransparentIndex;
        // The canvas is already bounded by the project policy (1..MaxAuthoringDimension); only the decoded GIF is checked here.
        if (width > ProjectDocument.MaxAuthoringDimension || height > ProjectDocument.MaxAuthoringDimension)
            throw new NotSupportedException($"GIF import supports character canvases up to {ProjectDocument.MaxAuthoringDimension} × {ProjectDocument.MaxAuthoringDimension}.");
        var mapper = new PaletteMapper(meta.Palette, key);
        // Optional: GIFs drawn on a solid background get that color (sampled at the top-left corner of the first frame) made transparent.
        var (sources, background, cleared) = PrepareSources(gif, options.TransparentBackground, options.BackgroundTolerance);
        // Optional: use only the area that is visible in some frame (plus a margin), so empty GIF borders do not shrink the character.
        var (cropX, cropY, cropW, cropH) = options.CropToContent ? ContentBounds(sources, gif.Width, gif.Height, 2) : (0, 0, gif.Width, gif.Height);
        double scale = options.ScaleToFit ? Math.Min(1.0, Math.Min((double)width / cropW, (double)height / cropH)) : 1.0;
        int sw = Math.Max(1, (int)Math.Round(cropW * scale)), sh = Math.Max(1, (int)Math.Round(cropH * scale));
        int ox = options.Center ? (width - sw) / 2 : 0, oy = options.Center ? (height - sh) / 2 : 0;
        var frames = new List<IndexedFrameImport>(); var preview = new List<RgbaBitmap>();
        int exact = 0, approx = 0, maxError = 0, partial = 0, adjusted = 0, totalMs = 0; var distinct = new HashSet<string>(StringComparer.Ordinal);
        for (int frameIndex = 0; frameIndex < gif.Frames.Count; frameIndex++)
        {
            var source = gif.Frames[frameIndex]; var src = sources[frameIndex]; var canvas = new byte[width * height * 4];
            for (int y = 0; y < sh; y++)
            {
                int cy = oy + y; if (cy < 0 || cy >= height) continue;
                int sy = Math.Min(cropY + cropH - 1, cropY + (int)(y / scale));
                for (int x = 0; x < sw; x++)
                {
                    int cx = ox + x; if (cx < 0 || cx >= width) continue;
                    int sx = Math.Min(cropX + cropW - 1, cropX + (int)(x / scale));
                    src.AsSpan((sy * gif.Width + sx) * 4, 4).CopyTo(canvas.AsSpan((cy * width + cx) * 4, 4));
                }
            }
            var mapping = mapper.Map(new RgbaBitmap(width, height, canvas));
            exact += mapping.ExactPixels; approx += mapping.ApproximatePixels; maxError = Math.Max(maxError, mapping.MaxColorError); partial += mapping.PartialAlphaPixels;
            // Store only the visible bounding box; the layer offset places it on the canvas.
            int left = width, top = height, right = -1, bottom = -1;
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                if (mapping.Indices[y * width + x] != key) { left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y); }
            if (right < 0) { left = top = 0; right = bottom = 0; }
            int bw = right - left + 1, bh = bottom - top + 1; var visible = new byte[bw * bh];
            for (int y = 0; y < bh; y++) mapping.Indices.AsSpan((top + y) * width + left, bw).CopyTo(visible.AsSpan(y * bw));
            if (right < 0 || mapping.Indices.All(i => i == key)) visible[0] = key;
            ushort ticks = GifTiming.ToTicks(source.DelayCentiseconds, options.ZeroDelayAsBrowser ? GifTiming.BrowserMinimumCentiseconds : 1);
            if (source.DelayCentiseconds <= 1) adjusted++;
            totalMs += ticks * 10;
            frames.Add(new(bw, bh, visible, ticks, (short)left, (short)top));
            distinct.Add($"{bw}x{bh}:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(visible))}");
            var rgba = new byte[width * height * 4];
            for (int i = 0; i < mapping.Indices.Length; i++)
            {
                byte index = mapping.Indices[i]; if (index == key) continue; uint c = meta.Palette[index];
                rgba[i * 4] = (byte)(c >> 16); rgba[i * 4 + 1] = (byte)(c >> 8); rgba[i * 4 + 2] = (byte)c; rgba[i * 4 + 3] = 255;
            }
            preview.Add(new RgbaBitmap(width, height, rgba));
        }
        long visiblePixels = exact + approx;
        var report = new List<string>
        {
            $"{frames.Count} frames · {totalMs} ms · {distinct.Count} distinct images" + (distinct.Count < frames.Count ? " (repeated frames share images)" : ""),
            adjusted == 0 ? "Timing: exact (GIF and ACS both use 10 ms units)."
                : $"Timing: exact except {adjusted} zero-delay frame(s), set to {(options.ZeroDelayAsBrowser ? "100 ms like browsers" : "10 ms")}.",
            approx == 0 ? "Colors: every visible pixel matches the character palette."
                : $"Colors: {approx * 100.0 / Math.Max(1, visiblePixels):0.#}% of visible pixels use the nearest palette color (largest channel difference {maxError}).",
        };
        if (background != null) report.Add($"Background: {cleared} pixels near RGB({background[0]}, {background[1]}, {background[2]}) connected to the image border became transparent.");
        else if (options.TransparentBackground) report.Add("Background: the first frame's corner is already transparent; nothing was removed.");
        if (partial > 0) report.Add($"Transparency: {partial} semi-transparent pixel(s) became fully transparent or opaque (ACS transparency is on/off).");
        if (options.CropToContent && (cropW != gif.Width || cropH != gif.Height)) report.Add($"Content: used the visible {cropW}×{cropH} area of the {gif.Width}×{gif.Height} GIF; only empty border was left out.");
        if (scale < 1) report.Add($"Size: scaled from {cropW}×{cropH} to {sw}×{sh} to fit the {width}×{height} canvas (aspect ratio kept).");
        else if (cropW > width || cropH > height) report.Add($"Size: {cropW}×{cropH} is larger than the {width}×{height} canvas; edges are cropped.");
        if (scale >= 1) report.Add($"Placement: the {cropW}×{cropH} GIF area{(cropX != 0 || cropY != 0 ? $" from {cropX},{cropY}" : "")} is drawn 1:1 at {ox},{oy} on the {width}×{height} canvas.");
        report.AddRange(gif.Warnings);
        return new(frames.AsReadOnly(), preview.AsReadOnly(), report.AsReadOnly(), exact, approx, maxError, adjusted, distinct.Count, totalMs);
    }

    /// <summary>Composited RGBA frames, with the border-connected background made transparent when requested.</summary>
    static (byte[][] Sources, byte[]? Background, int Cleared) PrepareSources(GifAnimation gif, bool transparentBackground, int tolerance)
    {
        byte[]? background = null; int cleared = 0;
        if (transparentBackground) { var corner = gif.Frames[0].Image.ToArray(); if (corner[3] == 255) background = corner[..3]; }
        var sources = gif.Frames.Select(f => f.Image.ToArray()).ToArray();
        if (background != null) foreach (var src in sources) cleared += ClearBackground(src, gif.Width, gif.Height, background, tolerance);
        return (sources, background, cleared);
    }
    /// <summary>Union of the visible (alpha at least 128) pixels of all frames, grown by a margin and clamped to the image.</summary>
    static (int X, int Y, int Width, int Height) ContentBounds(byte[][] sources, int width, int height, int margin)
    {
        int left = width, top = height, right = -1, bottom = -1;
        foreach (var src in sources)
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                if (src[(y * width + x) * 4 + 3] >= 128) { left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y); }
        if (right < 0) return (0, 0, width, height);
        left = Math.Max(0, left - margin); top = Math.Max(0, top - margin); right = Math.Min(width - 1, right + margin); bottom = Math.Min(height - 1, bottom + margin);
        return (left, top, right - left + 1, bottom - top + 1);
    }
    /// <summary>Proposes the canvas and palette of a new character made from a GIF (see GifCharacterSuggestion).</summary>
    public static GifCharacterSuggestion SuggestCharacter(GifAnimation gif, bool transparentBackground, int tolerance = 24, int maxSize = ProjectDocument.MaxAuthoringDimension)
    {
        var (sources, _, _) = PrepareSources(gif, transparentBackground, tolerance);
        var (x, y, w, h) = ContentBounds(sources, gif.Width, gif.Height, 2);
        double scale = Math.Min(1.0, (double)maxSize / Math.Max(w, h));
        int cw = Math.Clamp((int)Math.Round(w * scale), 1, maxSize), ch = Math.Clamp((int)Math.Round(h * scale), 1, maxSize);
        var images = sources.Select(s => new RgbaBitmap(gif.Width, gif.Height, s)).ToArray();
        var colors = new HashSet<uint>();
        foreach (var s in sources) for (int i = 0; i < s.Length; i += 4) if (s[i + 3] >= 128) colors.Add(((uint)s[i] << 16) | ((uint)s[i + 1] << 8) | s[i + 2]);
        return new(cw, ch, PaletteBuilder.FromImages(images), x, y, w, h, scale, colors.Count, gif.Width, gif.Height);
    }

    /// <summary>Makes the background transparent by flood-filling from the image border through pixels close to
    /// <paramref name="color"/>. Areas of the same color enclosed by the drawing (for example white fur inside an outline) stay opaque.</summary>
    public static int ClearBackground(byte[] rgba, int width, int height, byte[] color, int tolerance)
    {
        bool Matches(int p) => rgba[p * 4 + 3] == 255 && Math.Abs(rgba[p * 4] - color[0]) <= tolerance && Math.Abs(rgba[p * 4 + 1] - color[1]) <= tolerance && Math.Abs(rgba[p * 4 + 2] - color[2]) <= tolerance;
        var pending = new Stack<int>(); int cleared = 0;
        void Seed(int p) { if (Matches(p)) { rgba[p * 4 + 3] = 0; cleared++; pending.Push(p); } }
        for (int x = 0; x < width; x++) { Seed(x); Seed((height - 1) * width + x); }
        for (int y = 0; y < height; y++) { Seed(y * width); Seed(y * width + width - 1); }
        while (pending.Count > 0)
        {
            int p = pending.Pop(), x = p % width, y = p / width;
            if (x > 0) Seed(p - 1); if (x < width - 1) Seed(p + 1); if (y > 0) Seed(p - width); if (y < height - 1) Seed(p + width);
        }
        return cleared;
    }

    /// <summary>Applies a GIF plan as a new animation or as the frames of the selected animation, as one Undo step.</summary>
    public Task<int> ImportGifAsync(GifImportPlan plan, string? newAnimationName)
    {
        Task<int> task = ImportGifCoreAsync(plan, newAnimationName); EditorTask = task; return task;
    }
    async Task<int> ImportGifCoreAsync(GifImportPlan plan, string? newAnimationName)
    {
        int result = -1;
        try
        {
            await ApplyStructureAsync((p, h, old) =>
            {
                result = newAnimationName != null ? p.ImportIndexedAnimation(h, plan.Frames, newAnimationName, -1, old)
                    : p.ImportIndexedAnimation(h, plan.Frames, null, RequireSelectedAuthoringAnimation(), old);
                return true;
            }, (p, old) => new(result, 0), false, newAnimationName != null ? "GIF import" : "GIF frame replacement");
        }
        catch (Exception error) when (IsExpected(error) || error is InvalidOperationException) { StructureStatus = error.Message; return -1; }
        return result;
    }

    /// <summary>Exports the selected animation's composited frames (all layers, offsets and held empty frames) as a looping GIF.</summary>
    public async Task<GifAnimationExport.Result?> ExportGifAsync(string destination, bool loopForever = true)
    {
        if (!CanExport || document == null) { ExportStatus = "Select a nonempty animation before exporting."; return null; }
        var animation = decoded!; var palette = document.Character.Palette; byte key = document.Character.TransparentIndex;
        int width = document.Character.Width, height = document.Character.Height; string? original = SourcePath;
        exporting = true; ExportStatus = "Exporting GIF " + animation.Name + "…"; RefreshCommands();
        try
        {
            var result = await Task.Run(() =>
            {
                string output = PngExport.ValidateDestination(destination, original, null, ".gif");
                var built = GifAnimationExport.Build(animation.Frames, animation.DurationsMs, palette, key);
                AtomicFile.Write(output, stream => GifEncoder.Write(stream, width, height, palette, key, built.Frames, loopForever ? 0 : null), lifetime.Token);
                return built;
            }, lifetime.Token);
            var notes = new List<string>();
            if (result.SkippedZeroDuration > 0) notes.Add($"{result.SkippedZeroDuration} zero-duration frame(s) omitted");
            if (result.MergedRepeats > 0) notes.Add($"{result.MergedRepeats} repeated frame(s) merged");
            if (result.RaisedOneTickFrames > 0) notes.Add($"{result.RaisedOneTickFrames} 10 ms frame(s) shown for 20 ms (GIF minimum)");
            if (result.ApproximatePixels > 0) notes.Add($"{result.ApproximatePixels} pixels approximated");
            if (!disposed && ReferenceEquals(decoded, animation))
                ExportStatus = $"Exported GIF {animation.Name}: {result.Frames.Count} frames → {destination}" + (notes.Count > 0 ? " · " + string.Join(" · ", notes) : "");
            return result;
        }
        catch (OperationCanceledException) { return null; }
        catch (Exception ex) when (IsExpected(ex) || ex is InvalidOperationException) { if (!disposed) ExportStatus = "Cannot export GIF: " + ex.Message; return null; }
        finally { exporting = false; RefreshCommands(); }
    }
    public string SuggestedGifName => Path.ChangeExtension(SuggestedExportName, ".gif");
}

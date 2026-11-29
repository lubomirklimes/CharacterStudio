using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Imaging.Repair;

namespace CharacterStudio.Core;

/// <summary>Which pixels a color rule is evaluated on: the visible composited frame, or one layer's own pixels (including pixels hidden by
/// layers in front of it).</summary>
public enum ColorSource { VisibleFrame, SelectedLayer }

/// <summary>What matching pixels are replaced with.</summary>
public enum ColorTarget
{
    /// <summary>An explicit palette index (the active index of the palette selector or the Eyedropper).</summary>
    Index,
    /// <summary>The character's actual transparent index (removes the pixels; layers behind may show through).</summary>
    Transparent,
    /// <summary>The corresponding pixel of the reference (indexed; an RGBA reference is mapped to the palette first).</summary>
    Reference,
}

/// <summary>A B5 Replace Color operation: a color rule evaluated independently in every target frame, restricted to an outer region (a
/// reusable canvas mask such as a "Mouth" preset) so intended matching colors outside it stay untouched.</summary>
/// <param name="Layer">SelectedLayer source: the layer evaluated and edited. VisibleFrame: ignored (each pixel is edited in the layer that
/// shows it — the explicit owner-layer policy).</param>
public sealed record ColorReplacement(ColorRule Rule, ColorSource Source, CanvasMask? Limit, ColorTarget Target, int Index = -1, CanvasRaster? Reference = null,
    int Layer = -1, string LimitName = "")
{
    public string Describe() => $"{Rule.Describe()}" + (Limit != null ? $" inside {(LimitName.Length > 0 ? "'" + LimitName + "'" : "the region")} ({Limit.Bounds.Width}×{Limit.Bounds.Height})" : " on the whole canvas")
        + $" → {Target switch { ColorTarget.Index => $"index {Index}", ColorTarget.Transparent => "transparent", _ => "reference pixels" }}"
        + (Source == ColorSource.SelectedLayer ? $" · layer {Layer + 1} only" : " · each pixel's own layer");
}

/// <summary>Result of evaluating a replacement on one frame: matching pixels, those left alone because of the layer restriction, the merged
/// proposal (null when nothing changes) and a readable detail.</summary>
public sealed record ColorReplaceResult(int Animation, int Frame, CanvasMask Matches, int SkippedOtherLayers, IReadOnlyList<int> Layers, RepairProposal? Proposal, string Detail);

/// <summary>
/// B5 indexed-aware color selection and replacement. Rules match exact indices, exact RGB or similar colors (Euclidean RGB), or
/// transparency; the palette is never changed. Replacements go through the A3 repair path per layer and are merged into one frame
/// proposal, so commits keep layer structure, copy-on-write for shared images and one Undo step.
/// </summary>
public static class ProjectColorEditing
{
    /// <summary>The raster a rule is evaluated on: the frame composite, or one layer placed on the canvas.</summary>
    public static CanvasRaster SourceRaster(ProjectCanvasRenderer renderer, int animation, int frame, ColorSource source, int layer)
    {
        var meta = renderer.Document.Model.Metadata;
        return source == ColorSource.VisibleFrame ? renderer.Render(animation, frame).Raster
            : CanvasRaster.FromIndices(meta.Width, meta.Height, ProjectBitmapEditing.LayerCanvas(renderer, animation, frame, layer), meta.Palette, meta.TransparentIndex);
    }

    /// <summary>Pixels of one frame matching the rule inside the limit (evaluated on that frame's own pixels).</summary>
    public static CanvasMask Matches(ProjectCanvasRenderer renderer, int animation, int frame, ColorReplacement replacement) =>
        ColorMatching.Select(SourceRaster(renderer, animation, frame, replacement.Source, replacement.Layer), replacement.Rule, replacement.Limit);

    /// <param name="restrictLayer">Visible-frame rules: when ≥ 0, only pixels shown by this layer change (others are reported as skipped).</param>
    public static ColorReplaceResult ProposeReplace(ProjectCanvasRenderer renderer, int animation, int frame, ColorReplacement replacement, int restrictLayer = -1)
    {
        ArgumentNullException.ThrowIfNull(renderer); ArgumentNullException.ThrowIfNull(replacement);
        var meta = renderer.Document.Model.Metadata; int w = meta.Width, h = meta.Height; byte key = meta.TransparentIndex;
        var empty = new CanvasMask(w, h);
        ColorReplaceResult Nothing(string why, CanvasMask? matches = null, int skipped = 0) => new(animation, frame, matches ?? empty, skipped, [], null, why);
        var canvas = renderer.Render(animation, frame);
        if (!canvas.HasOwnLayers) return Nothing(canvas.SourceFrame >= 0 ? $"holds the pose of frame {canvas.SourceFrame + 1}" : "has no image layers");
        if (canvas.Limitation != null) return Nothing(canvas.Limitation);
        var layers = renderer.Document.Model.Animations[animation].Frames[frame].Layers;
        if (replacement.Source == ColorSource.SelectedLayer && (uint)replacement.Layer >= (uint)layers.Count) return Nothing($"has no layer {replacement.Layer + 1}");
        if (replacement.Target == ColorTarget.Index && (replacement.Index < 0 || replacement.Index > 255 || replacement.Index != key && replacement.Index >= meta.Palette.Length))
            throw new ArgumentException($"Palette index {replacement.Index} does not exist in this {meta.Palette.Length}-entry palette.", nameof(replacement));
        if (replacement.Target == ColorTarget.Reference && replacement.Reference is not { IsIndexed: true }) throw new ArgumentException("Replacing from the reference needs an indexed reference.", nameof(replacement));
        var matches = Matches(renderer, animation, frame, replacement);
        if (matches.IsEmpty) return Nothing("no matching pixels", matches);
        CanvasRaster source = replacement.Target switch
        {
            ColorTarget.Reference => replacement.Reference!,
            _ => Solid(w, h, replacement.Target == ColorTarget.Transparent ? key : (byte)replacement.Index, meta.Palette, key),
        };
        // Owner-layer policy: a composite pixel is changed in the layer that displays it; a layer rule changes only its own layer.
        var byLayer = new Dictionary<int, List<int>>(); int skipped = 0;
        foreach (int p in matches.Pixels())
        {
            int layer = replacement.Source == ColorSource.SelectedLayer ? replacement.Layer : canvas.Owner[p];
            if (layer < 0) layer = restrictLayer >= 0 ? restrictLayer : ProjectRegionRepair.AutoLayer(canvas, matches); // a transparent match: written into one layer
            if (replacement.Source == ColorSource.VisibleFrame && restrictLayer >= 0 && layer != restrictLayer) { skipped++; continue; }
            if (!byLayer.TryGetValue(layer, out var list)) byLayer[layer] = list = [];
            list.Add(p);
        }
        if (byLayer.Count == 0) return Nothing($"{matches.Count:N0} matching px belong to other layers", matches, skipped);
        var proposals = byLayer.OrderBy(kv => kv.Key).Select(kv => ProjectRegionRepair.Propose(renderer, animation, frame, source, CanvasMask.FromPixels(w, h, kv.Value), new(RepairCopyMode.AllPixels, kv.Key, false))).ToList();
        if (proposals.FirstOrDefault(p => p.Refusal != null) is { } refused) return new(animation, frame, matches, skipped, byLayer.Keys.Order().ToArray(), refused, refused.Refusal!);
        var merged = ProjectRegionRepair.Merge(renderer, animation, frame, proposals);
        string detail = $"{matches.Count:N0} matching px" + (skipped > 0 ? $", {skipped:N0} on other layers left unchanged" : "") + $" · layers {string.Join(", ", byLayer.Keys.Order().Select(l => l + 1))}"
            + (merged.ChangedPixels == 0 ? " · no visible change" : $" · {merged.ChangedPixels:N0} px change") + (merged.UnresolvedPixels > 0 ? $" · {merged.UnresolvedPixels:N0} px still covered or showing layers behind" : "");
        return new(animation, frame, matches, skipped, byLayer.Keys.Order().ToArray(), merged, detail);
    }

    static CanvasRaster Solid(int w, int h, byte index, IReadOnlyList<uint> palette, byte key)
    {
        var solid = new byte[w * h]; solid.AsSpan().Fill(index); return CanvasRaster.FromIndices(w, h, solid, palette, key);
    }
}

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.Core;

/// <summary>Editor-only project metadata whose members are all optional in the strict project JSON (validated by its own rules instead).</summary>
public interface IEditorMetadata;

/// <summary>A5 project diagnostic configuration (editor-only, next to region presets; never compiled into the ACS). Built-in profiles are code;
/// only customized profiles and persistent suppressions are stored.</summary>
public sealed class ProjectDiagnosticSettings : IEditorMetadata
{
    public int Version { get; set; } = 1;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ActiveProfileId { get; set; }
    public List<DiagnosticProfileData> Profiles { get; set; } = [];
    public List<DiagnosticSuppression> Suppressions { get; set; } = [];
}

/// <summary>A diagnostic profile: enabled rules with thresholds, region expectations and sequence (pose, loop, transition) expectations.</summary>
public sealed class DiagnosticProfileData : IEditorMetadata
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The built-in profile this one was copied from, if any.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? BasedOn { get; set; }
    public List<RuleSettingData> Rules { get; set; } = [];
    public List<RegionExpectationData> Regions { get; set; } = [];
    public List<SequenceExpectationData> Sequences { get; set; } = [];
}

/// <summary>A rule's switch, thresholds (overriding the rule defaults) and optional region restriction (a region preset ID).</summary>
public sealed class RuleSettingData : IEditorMetadata
{
    public string RuleId { get; set; } = "";
    public bool Enabled { get; set; } = true;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string, double>? Settings { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RegionId { get; set; }
}

/// <summary>Expected behavior of one named region (a region preset) in some animations (all when <see cref="Animations"/> is null).
/// Modes: static (compared with the reference policy), reference (compared with an explicit approved reference), silhouette (alpha only),
/// color (colors of pixels opaque in both), may-change (exempt from temporal flicker checks), excluded (ignored by every rule).</summary>
public sealed class RegionExpectationData : IEditorMetadata
{
    public string RegionId { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Animations { get; set; }
    public string Mode { get; set; } = "static";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FrameReferenceData? Reference { get; set; }
    /// <summary>Per-channel color tolerance (0 = exact).</summary>
    public double Tolerance { get; set; }
    /// <summary>Changed pixels allowed before a finding is reported.</summary>
    public double MaxChangedPixels { get; set; }
}

/// <summary>A reference frame: first, last or previous frame of the analyzed animation, or an explicit frame of a named animation. An explicit
/// frame stores the fingerprint of its layer records when it was chosen: if the frame was replaced, reordered or edited, the expectation is
/// reported as invalid instead of silently comparing with another frame.</summary>
public sealed class FrameReferenceData : IEditorMetadata
{
    public string Policy { get; set; } = "first";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Animation { get; set; }
    public int Frame { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Fingerprint { get; set; }
}

/// <summary>Start pose, end pose, loop seam or transition expectation of an animation (explicitly configured or accepted from a suggestion).</summary>
public sealed class SequenceExpectationData : IEditorMetadata
{
    /// <summary>"start-pose", "end-pose", "loop" or "transition".</summary>
    public string Kind { get; set; } = "end-pose";
    public string Animation { get; set; } = "";
    /// <summary>Start/end pose: the expected pose frame. Transition: the start of the next animation (frame 0 when no frame is given).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FrameReferenceData? Target { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RegionId { get; set; }
    /// <summary>Loop range (zero-based, inclusive); -1 = first/last frame.</summary>
    public int FromFrame { get; set; } = -1;
    public int ToFrame { get; set; } = -1;
    public double Tolerance { get; set; }
    public double MaxChangedPixels { get; set; }
}

/// <summary>A persistent suppression: a rule for an animation and/or region, or (with <see cref="FindingKey"/> and <see cref="Fingerprint"/>) one
/// finding as long as its evidence pixels are unchanged.</summary>
public sealed class DiagnosticSuppression : IEditorMetadata
{
    public string RuleId { get; set; } = "";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Animation { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RegionId { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? FindingKey { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Fingerprint { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Note { get; set; }

    public bool Matches(DiagnosticIssue issue) => issue.RuleId == RuleId && (Animation == null || Animation.Equals(issue.Location.AnimationName, StringComparison.OrdinalIgnoreCase))
        && (RegionId == null || RegionId == issue.Location.RegionId) && (FindingKey == null || FindingKey == issue.Key && Fingerprint == issue.Fingerprint);
    public string Describe() => FindingKey != null ? $"{RuleId}: one finding ({FindingKey.Split('|')[1]} frame {int.Parse(FindingKey.Split('|')[2]) + 1})" : $"{RuleId}" + (Animation != null ? $" in {Animation}" : " everywhere") + (RegionId != null ? $" · region {RegionId}" : "");
}

/// <summary>One rule of the catalog: ID, title, category, default thresholds and the built-in profiles that enable it.</summary>
public sealed record DiagnosticRuleInfo(string Id, string Title, IssueCategory Category, string Description, IReadOnlyDictionary<string, double> Defaults, IReadOnlyList<string> EnabledIn);

/// <summary>A profile with every rule resolved to its effective switch, thresholds and region.</summary>
public sealed record ResolvedProfile(string Id, string Name, bool IsBuiltIn, IReadOnlyDictionary<string, ResolvedRule> Rules, IReadOnlyList<RegionExpectationData> Regions, IReadOnlyList<SequenceExpectationData> Sequences)
{
    public bool Enabled(string ruleId) => Rules.TryGetValue(ruleId, out var r) && r.Enabled;
    public double Setting(string ruleId, string name) => Rules[ruleId].Settings[name];
}
public sealed record ResolvedRule(bool Enabled, IReadOnlyDictionary<string, double> Settings, string? RegionId)
{
    /// <summary>Value equality including the thresholds (two resolutions of the same profile are equal).</summary>
    public bool Equals(ResolvedRule? other) => other != null && Enabled == other.Enabled && RegionId == other.RegionId
        && Settings.Count == other.Settings.Count && Settings.All(kv => other.Settings.TryGetValue(kv.Key, out var v) && v == kv.Value);
    public override int GetHashCode() => HashCode.Combine(Enabled, RegionId, Settings.Count);
}

/// <summary>The rule catalog and built-in profiles (A5/A6).</summary>
public static class DiagnosticCatalog
{
    public const string General = "general", MostlyStatic = "static", Moving = "moving", Strict = "strict";
    static Dictionary<string, double> D(params (string, double)[] values) => values.ToDictionary(v => v.Item1, v => v.Item2);
    static readonly string[] All = [General, MostlyStatic, Moving, Strict], NotMoving = [General, MostlyStatic, Strict];

    public static IReadOnlyList<DiagnosticRuleInfo> Rules { get; } =
    [
        new("structure.validation", "Structural integrity", IssueCategory.Structural, "Errors and warnings of the existing project/ACS validation: missing or undecodable images, invalid branch, exit, state and mouth references.", D(), All),
        new("region.static", "Static region inconsistency", IssueCategory.RegionConsistency, "A region expected to stay static differs from its reference.", D(), All),
        new("region.reference", "Reference mismatch", IssueCategory.RegionConsistency, "A region differs from its explicitly approved reference pose.", D(), All),
        new("region.color", "Region color change", IssueCategory.RegionConsistency, "Colors changed in a stable region (pixels opaque in both).", D(), All),
        new("region.silhouette", "Region silhouette change", IssueCategory.RegionConsistency, "Unwanted transparency or unexpected opaque pixels in a stable region.", D(), All),
        new("region.flicker", "Region flicker", IssueCategory.Temporal, "A stable region changes for a short time and returns to its previous appearance.", D(("maxTicks", 30), ("minPixels", 1), ("tolerance", 0)), NotMoving),
        new("pose.start", "Start pose mismatch", IssueCategory.Continuity, "The first frame differs from the configured start pose.", D(), All),
        new("pose.end", "End pose mismatch", IssueCategory.Continuity, "The last frame differs from the configured end pose.", D(), All),
        new("loop.seam", "Loop seam", IssueCategory.Continuity, "Last and first frame of a declared loop differ (compared with ordinary adjacent-frame changes).", D(("seamFactor", 2)), All),
        new("transition.continuity", "Transition discontinuity", IssueCategory.Continuity, "The end of an animation does not match the start of the animation that follows it.", D(), All),
        new("color.contour-contamination", "Bright pixels in a dark contour", IssueCategory.Spatial, "Light pixels interrupting a dark outline (for example white pixels in the mouth contour).",
            D(("radius", 2), ("contrast", 80), ("support", 0.5), ("maxCluster", 6), ("uniqueRadius", 5), ("uniqueTolerance", 48)), All),
        new("color.bright-outlier", "Bright pixel outlier", IssueCategory.Spatial, "Pixels much brighter than their surroundings (not necessarily in a contour).",
            D(("radius", 2), ("contrast", 80), ("support", 0.5), ("maxCluster", 6), ("uniqueRadius", 5), ("uniqueTolerance", 48)), [MostlyStatic, Strict]),
        new("color.dark-outlier", "Dark pixel outlier", IssueCategory.Spatial, "Pixels much darker than a lighter surrounding. Dark outline pixels are often intentional; off by default.",
            D(("radius", 2), ("contrast", 90), ("support", 0.6), ("maxCluster", 4), ("uniqueRadius", 5), ("uniqueTolerance", 48)), [Strict]),
        new("color.local-outlier", "Unusual local color", IssueCategory.Spatial, "Pixels whose color differs strongly from the local median color.",
            D(("radius", 2), ("distance", 120), ("support", 0.75), ("maxCluster", 6), ("uniqueRadius", 5), ("uniqueTolerance", 48)), [Strict]),
        new("spatial.isolated-pixels", "Isolated pixels", IssueCategory.Spatial, "Small opaque components away from the artwork (stray pixels, specks).", D(("maxSize", 4), ("minDistance", 2), ("eightConnected", 1)), All),
        new("spatial.transparent-holes", "Transparent hole", IssueCategory.Spatial, "Small transparent holes enclosed by artwork.", D(("maxSize", 4)), All),
        new("spatial.halo", "Halo or fringe", IssueCategory.Spatial, "Light, desaturated pixels on the silhouette edge brighter than the artwork just inside (background contamination).",
            D(("contrast", 70), ("maxSaturation", 0.35), ("depth", 3), ("maxCluster", 400)), All),
        new("spatial.background-residue", "Background residue", IssueCategory.Spatial, "Small components near the canvas border or in the configured background color (set backgroundRgb, −1 = none).",
            D(("backgroundRgb", -1), ("tolerance", 40), ("maxSize", 64), ("borderDistance", 2)), All),
        new("spatial.clipping", "Clipping", IssueCategory.Spatial, "Layer pixels outside the character canvas; artwork touching the canvas edge.", D(), All),
        new("temporal.pixel-flicker", "Temporal pixel flicker", IssueCategory.Temporal, "Pixels that change color for one or two short frames and return while the rest of the frame stays the same (frames with larger motion are not judged).", D(("maxTicks", 20), ("maxCluster", 40), ("motionShare", 0.005), ("maxFrames", 2), ("minColorDistance", 48)), NotMoving),
        new("temporal.contour-anomaly", "Contour anomaly", IssueCategory.Temporal, "Small short-lived protrusions or indentations of the silhouette.", D(("maxTicks", 20), ("maxCluster", 30), ("motionShare", 0.005)), NotMoving),
        new("temporal.position-jitter", "Position jitter", IssueCategory.Temporal, "A short-lived jump of the character's anchor or baseline while the neighbors agree.", D(("threshold", 3)), NotMoving),
        new("temporal.scale-jitter", "Scale jitter", IssueCategory.Temporal, "A short-lived change of the visible height while the neighbors agree.", D(("thresholdPercent", 4)), NotMoving),
        new("temporal.duplicate-frames", "Duplicate frames", IssueCategory.Temporal, "Consecutive frames with identical artwork (often intentional for timing or sound).", D(), All),
        // Phase 5G: inspection only (research U-04). Off in every built-in profile; enabled for one run by the Diagnostics strip's "Mouth anchors"
        // check box or in a custom profile. It never changes anchors or any other data.
        new("mouth.anchor", "Mouth anchor (diagnostic)", IssueCategory.Structural, "Stored mouth anchor words compared with the geometric center of the mouth rectangle (an estimate, not the correct anchor; the meaning of the words is unverified).", D(), []),
    ];

    public static DiagnosticRuleInfo Rule(string id) => Rules.First(r => r.Id == id);

    public static IReadOnlyList<(string Id, string Name, string Description)> BuiltInProfiles { get; } =
    [
        (General, "General artwork review", "Structure, spatial checks (contour contamination, isolated pixels, holes, halo, clipping), temporal flicker and jitter, duplicates; region and pose rules where configured."),
        (MostlyStatic, "Mostly static animation", "General, plus bright outliers and stricter temporal thresholds for animations that should barely move."),
        (Moving, "Moving animation", "General without temporal flicker, contour and jitter checks, for walking, jumping or gesturing animations."),
        (Strict, "Strict reference consistency", "Every rule, including dark and local color outliers, with exact tolerances."),
    ];

    static readonly Dictionary<string, Dictionary<string, Dictionary<string, double>>> BuiltInOverrides = new()
    {
        [MostlyStatic] = new() { ["temporal.pixel-flicker"] = D(("maxCluster", 200), ("maxTicks", 40)), ["temporal.position-jitter"] = D(("threshold", 2)), ["temporal.scale-jitter"] = D(("thresholdPercent", 2)) },
        [Strict] = new() { ["temporal.position-jitter"] = D(("threshold", 1)), ["temporal.scale-jitter"] = D(("thresholdPercent", 1)), ["spatial.isolated-pixels"] = D(("maxSize", 8), ("minDistance", 1)) },
    };

    public static bool IsBuiltIn(string id) => BuiltInProfiles.Any(p => p.Id == id);

    /// <summary>Resolves a profile: a built-in one, or a customized one from the settings. Unknown IDs fall back to the general profile.</summary>
    public static ResolvedProfile Resolve(ProjectDiagnosticSettings? settings, string? id)
    {
        var custom = settings?.Profiles.FirstOrDefault(p => p.Id == id);
        if (custom == null)
        {
            string builtIn = id != null && IsBuiltIn(id) ? id : General;
            var rules = Rules.ToDictionary(r => r.Id, r => new ResolvedRule(r.EnabledIn.Contains(builtIn), Merge(r.Defaults, BuiltInOverrides.GetValueOrDefault(builtIn)?.GetValueOrDefault(r.Id)), null));
            return new(builtIn, BuiltInProfiles.First(p => p.Id == builtIn).Name, true, rules, [], []);
        }
        var baseRules = Resolve(null, custom.BasedOn ?? General).Rules;
        var resolved = Rules.ToDictionary(r => r.Id, r =>
        {
            var b = baseRules[r.Id]; var o = custom.Rules.FirstOrDefault(x => x.RuleId == r.Id);
            return o == null ? b : new ResolvedRule(o.Enabled, Merge(b.Settings, o.Settings), o.RegionId);
        });
        return new(custom.Id, custom.Name, false, resolved, custom.Regions, custom.Sequences);
    }

    static IReadOnlyDictionary<string, double> Merge(IReadOnlyDictionary<string, double> defaults, IReadOnlyDictionary<string, double>? overrides)
    {
        var result = defaults.ToDictionary(kv => kv.Key, kv => kv.Value);
        if (overrides != null) foreach (var (k, v) in overrides) if (result.ContainsKey(k)) result[k] = v;
        return result;
    }

    /// <summary>A customizable copy of a profile (the built-in rule switches and thresholds become explicit settings).</summary>
    public static DiagnosticProfileData Customize(ProjectDiagnosticSettings? settings, string sourceId, string newId, string name)
    {
        var source = Resolve(settings, sourceId); var existing = settings?.Profiles.FirstOrDefault(p => p.Id == sourceId);
        return new()
        {
            Id = newId, Name = name, BasedOn = source.IsBuiltIn ? source.Id : existing?.BasedOn,
            Rules = source.Rules.Select(kv => new RuleSettingData { RuleId = kv.Key, Enabled = kv.Value.Enabled, Settings = kv.Value.Settings.ToDictionary(x => x.Key, x => x.Value), RegionId = kv.Value.RegionId }).ToList(),
            Regions = existing?.Regions.Select(Copy).ToList() ?? [], Sequences = existing?.Sequences.Select(Copy).ToList() ?? [],
        };
    }

    public static RegionExpectationData Copy(RegionExpectationData r) => new() { RegionId = r.RegionId, Animations = r.Animations?.ToList(), Mode = r.Mode, Reference = Copy(r.Reference), Tolerance = r.Tolerance, MaxChangedPixels = r.MaxChangedPixels };
    public static SequenceExpectationData Copy(SequenceExpectationData s) => new() { Kind = s.Kind, Animation = s.Animation, Target = Copy(s.Target), RegionId = s.RegionId, FromFrame = s.FromFrame, ToFrame = s.ToFrame, Tolerance = s.Tolerance, MaxChangedPixels = s.MaxChangedPixels };
    public static FrameReferenceData? Copy(FrameReferenceData? f) => f == null ? null : new() { Policy = f.Policy, Animation = f.Animation, Frame = f.Frame, Fingerprint = f.Fingerprint };
    public static ProjectDiagnosticSettings Copy(ProjectDiagnosticSettings s) => new()
    {
        Version = s.Version, ActiveProfileId = s.ActiveProfileId,
        Profiles = s.Profiles.Select(p => new DiagnosticProfileData
        {
            Id = p.Id, Name = p.Name, BasedOn = p.BasedOn, Rules = p.Rules.Select(r => new RuleSettingData { RuleId = r.RuleId, Enabled = r.Enabled, Settings = r.Settings?.ToDictionary(x => x.Key, x => x.Value), RegionId = r.RegionId }).ToList(),
            Regions = p.Regions.Select(Copy).ToList(), Sequences = p.Sequences.Select(Copy).ToList(),
        }).ToList(),
        Suppressions = s.Suppressions.Select(x => new DiagnosticSuppression { RuleId = x.RuleId, Animation = x.Animation, RegionId = x.RegionId, FindingKey = x.FindingKey, Fingerprint = x.Fingerprint, Note = x.Note }).ToList(),
    };

    /// <summary>Fingerprint of a frame's layer records (images and offsets): binds an explicit reference to the frame content it was chosen for.</summary>
    public static string FrameFingerprint(IFrameCanvasSource source, int animation, int frame) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source.AnimationName(animation) + "|" + source.Details(animation, frame).LayerKey)))[..16];

    public static readonly string[] RegionModes = ["static", "reference", "silhouette", "color", "may-change", "excluded"];
    public static readonly string[] ReferencePolicies = ["first", "last", "previous", "frame"];
    public static readonly string[] SequenceKinds = ["start-pose", "end-pose", "loop", "transition"];
}

/// <summary>Persistence of the diagnostic configuration: one history entry per change (Undo/Redo, dirty flag, Save). Running diagnostics never
/// changes the project.</summary>
public sealed partial class ProjectDocument
{
    public ProjectDiagnosticSettings? DiagnosticSettings => Model.Diagnostics is { } d ? DiagnosticCatalog.Copy(d) : null;

    /// <summary>Replaces the diagnostic configuration as ONE history entry; validated before history. Returns false when nothing changes.</summary>
    public bool SetDiagnosticSettings(ProjectEditHistory history, ProjectDiagnosticSettings? settings, string label)
    {
        ArgumentNullException.ThrowIfNull(history); history.RequireProject(Model);
        var after = settings == null ? null : DiagnosticCatalog.Copy(settings); if (after != null) ProjectValidation.Diagnostics(after);
        var before = Model.Diagnostics == null ? null : DiagnosticCatalog.Copy(Model.Diagnostics);
        bool empty = after == null || after.Profiles.Count == 0 && after.Suppressions.Count == 0 && after.ActiveProfileId == null;
        return history.ApplyMutation(-1, -1, label, () => Model.Diagnostics = empty ? null : DiagnosticCatalog.Copy(after!), () => Model.Diagnostics = before == null ? null : DiagnosticCatalog.Copy(before));
    }
}

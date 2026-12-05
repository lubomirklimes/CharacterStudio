using System.Collections.ObjectModel;
using System.Globalization;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>Editable row of a rule: switch, thresholds as "name=value" pairs, optional region restriction.</summary>
public sealed class RuleEditRow
{
    public string RuleId { get; init; } = "";
    public string Title { get; init; } = "";
    public string Category { get; init; } = "";
    public string Description { get; init; } = "";
    public bool Enabled { get; set; }
    public string Settings { get; set; } = "";
    public string RegionId { get; set; } = "";
}

/// <summary>Editable region expectation (frames are one-based in the editor).</summary>
public sealed class RegionEditRow
{
    public string RegionId { get; set; } = "";
    public string Mode { get; set; } = "static";
    /// <summary>"all" or a comma-separated list of animation names.</summary>
    public string Animations { get; set; } = "all";
    public string Policy { get; set; } = "first";
    public string ReferenceAnimation { get; set; } = "";
    public int ReferenceFrame { get; set; } = 1;
    public double Tolerance { get; set; }
    public double MaxChangedPixels { get; set; }
    internal FrameReferenceData? Original { get; set; }
}

/// <summary>Editable start pose / end pose / loop / transition expectation (frames are one-based; 0 = first/last).</summary>
public sealed class SequenceEditRow
{
    public string Kind { get; set; } = "end-pose";
    public string Animation { get; set; } = "";
    public string TargetAnimation { get; set; } = "";
    public int TargetFrame { get; set; } = 1;
    public string RegionId { get; set; } = "";
    public int FromFrame { get; set; }
    public int ToFrame { get; set; }
    public double Tolerance { get; set; }
    public double MaxChangedPixels { get; set; }
    internal FrameReferenceData? Original { get; set; }
}

/// <summary>Working copy of a diagnostic profile for the profile window. Saving a built-in profile creates a customized copy; the project is
/// changed only by <see cref="CharacterEditorViewModel.SaveDiagnosticEditorAsync"/> (one Undo step).</summary>
public sealed class DiagnosticProfileEditor
{
    public string ProfileId { get; init; } = "";
    public bool IsBuiltIn { get; init; }
    public string Name { get; set; } = "";
    public string BasedOn { get; init; } = "";
    public ObservableCollection<RuleEditRow> Rules { get; } = [];
    public ObservableCollection<RegionEditRow> Regions { get; } = [];
    public ObservableCollection<SequenceEditRow> Sequences { get; } = [];
    public ObservableCollection<DiagnosticSuppression> Suppressions { get; } = [];
    public IReadOnlyList<string> RegionIds { get; init; } = [];
    public IReadOnlyList<string> RegionChoices => ["", .. RegionIds];
    public IReadOnlyList<string> AnimationNames { get; init; } = [];
    public IReadOnlyList<string> Modes => DiagnosticCatalog.RegionModes;
    public IReadOnlyList<string> Policies => DiagnosticCatalog.ReferencePolicies;
    public IReadOnlyList<string> Kinds => DiagnosticCatalog.SequenceKinds;
    public string RegionLegend { get; init; } = "";

    internal static string FormatSettings(IReadOnlyDictionary<string, double> settings) => string.Join(", ", settings.Select(kv => $"{kv.Key}={kv.Value.ToString(CultureInfo.InvariantCulture)}"));

    internal static Dictionary<string, double> ParseSettings(string text, IReadOnlyDictionary<string, double> defaults)
    {
        var result = new Dictionary<string, double>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = part.Split('=', 2, StringSplitOptions.TrimEntries);
            if (kv.Length != 2 || !defaults.ContainsKey(kv[0]) || !double.TryParse(kv[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !double.IsFinite(v))
                throw new FormatException($"'{part}' is not a known setting (use {string.Join(", ", defaults.Keys)}).");
            result[kv[0]] = v;
        }
        return result;
    }
}

public sealed partial class CharacterEditorViewModel
{
    /// <summary>A working copy of the active profile for the profile window.</summary>
    public DiagnosticProfileEditor CreateDiagnosticProfileEditor()
    {
        var profile = ActiveDiagnosticProfile; var data = DiagnosticSettingsInUse?.Profiles.FirstOrDefault(p => p.Id == profile.Id);
        var presets = document?.Project?.RegionPresets ?? []; var source = CanvasSource;
        var editor = new DiagnosticProfileEditor
        {
            ProfileId = profile.Id, IsBuiltIn = profile.IsBuiltIn, Name = profile.IsBuiltIn ? profile.Name + " (custom)" : profile.Name, BasedOn = data?.BasedOn ?? profile.Id,
            RegionIds = presets.Select(p => p.Id).ToArray(), AnimationNames = source == null ? [] : Enumerable.Range(0, source.AnimationCount).Select(source.AnimationName).ToArray(),
            RegionLegend = presets.Count == 0 ? "No named regions yet: create them with the selection's region menu." : "Regions: " + string.Join(", ", presets.Select(p => $"{p.Id} = {p.Name}")),
        };
        foreach (var rule in DiagnosticCatalog.Rules)
        {
            var r = profile.Rules[rule.Id];
            editor.Rules.Add(new() { RuleId = rule.Id, Title = rule.Title, Category = rule.Category.ToString(), Description = rule.Description, Enabled = r.Enabled, Settings = DiagnosticProfileEditor.FormatSettings(r.Settings), RegionId = r.RegionId ?? "" });
        }
        foreach (var e in profile.Regions)
            editor.Regions.Add(new()
            {
                RegionId = e.RegionId, Mode = e.Mode, Animations = e.Animations == null ? "all" : string.Join(", ", e.Animations), Policy = e.Reference?.Policy ?? "first",
                ReferenceAnimation = e.Reference?.Animation ?? "", ReferenceFrame = (e.Reference?.Frame ?? 0) + 1, Tolerance = e.Tolerance, MaxChangedPixels = e.MaxChangedPixels, Original = DiagnosticCatalog.Copy(e.Reference),
            });
        foreach (var s in profile.Sequences)
            editor.Sequences.Add(new()
            {
                Kind = s.Kind, Animation = s.Animation, TargetAnimation = s.Target?.Animation ?? "", TargetFrame = (s.Target?.Frame ?? 0) + 1, RegionId = s.RegionId ?? "",
                FromFrame = s.FromFrame + 1, ToFrame = s.ToFrame + 1, Tolerance = s.Tolerance, MaxChangedPixels = s.MaxChangedPixels, Original = DiagnosticCatalog.Copy(s.Target),
            });
        foreach (var x in DiagnosticSuppressions) editor.Suppressions.Add(x);
        return editor;
    }

    FrameReferenceData Reference(string policy, string animation, int frameOneBased, FrameReferenceData? original)
    {
        var reference = new FrameReferenceData { Policy = policy, Animation = animation.Length == 0 ? null : animation.Trim(), Frame = Math.Max(0, frameOneBased - 1) };
        if (policy != "frame") return reference;
        // An unchanged explicit reference keeps its original fingerprint (so later replacement is still detected); a new one binds to the frame now.
        if (original is { Policy: "frame" } o && string.Equals(o.Animation, reference.Animation, StringComparison.OrdinalIgnoreCase) && o.Frame == reference.Frame) { reference.Fingerprint = o.Fingerprint; return reference; }
        if (CanvasSource is { } s && reference.Animation != null)
        {
            int a = Enumerable.Range(0, s.AnimationCount).FirstOrDefault(i => s.AnimationName(i).Equals(reference.Animation, StringComparison.OrdinalIgnoreCase), -1);
            if (a < 0 || reference.Frame >= s.FrameCount(a)) throw new FormatException($"'{reference.Animation}' frame {frameOneBased} does not exist.");
            reference.Fingerprint = DiagnosticCatalog.FrameFingerprint(s, a, reference.Frame);
        }
        return reference;
    }

    /// <summary>Saves the profile window (a built-in profile becomes a customized copy) and the suppression list as ONE Undo step.</summary>
    public async Task<string?> SaveDiagnosticEditorAsync(DiagnosticProfileEditor editor)
    {
        DiagnosticProfileData profile;
        try
        {
            string id = editor.IsBuiltIn || DiagnosticSettingsInUse?.Profiles.All(p => p.Id != editor.ProfileId) != false ? NewDiagnosticProfileId() : editor.ProfileId;
            profile = new()
            {
                Id = id, Name = string.IsNullOrWhiteSpace(editor.Name) ? "Custom profile" : editor.Name.Trim(), BasedOn = DiagnosticCatalog.IsBuiltIn(editor.BasedOn) ? editor.BasedOn : DiagnosticCatalog.General,
                Rules = editor.Rules.Select(r => new RuleSettingData { RuleId = r.RuleId, Enabled = r.Enabled, Settings = DiagnosticProfileEditor.ParseSettings(r.Settings, DiagnosticCatalog.Rule(r.RuleId).Defaults), RegionId = r.RegionId.Length == 0 ? null : r.RegionId }).ToList(),
                Regions = editor.Regions.Where(r => r.RegionId.Length > 0).Select(r => new RegionExpectationData
                {
                    RegionId = r.RegionId, Mode = r.Mode, Animations = r.Animations.Trim().Equals("all", StringComparison.OrdinalIgnoreCase) || r.Animations.Trim().Length == 0 ? null : r.Animations.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
                    Reference = r.Mode is "static" or "reference" or "silhouette" or "color" ? Reference(r.Policy, r.ReferenceAnimation, r.ReferenceFrame, r.Original) : null, Tolerance = r.Tolerance, MaxChangedPixels = r.MaxChangedPixels,
                }).ToList(),
                Sequences = editor.Sequences.Where(s => s.Animation.Length > 0).Select(s => new SequenceExpectationData
                {
                    Kind = s.Kind, Animation = s.Animation.Trim(), Target = s.Kind == "loop" ? null : Reference("frame", s.TargetAnimation.Length > 0 ? s.TargetAnimation : s.Animation, s.TargetFrame, s.Original),
                    RegionId = s.RegionId.Length == 0 ? null : s.RegionId, FromFrame = s.FromFrame - 1, ToFrame = s.ToFrame - 1, Tolerance = s.Tolerance, MaxChangedPixels = s.MaxChangedPixels,
                }).ToList(),
            };
        }
        catch (FormatException ex) { StructureStatus = "The profile was not saved: " + ex.Message; return null; }
        var suppressions = editor.Suppressions.ToList();
        bool done = await UpdateDiagnosticSettingsAsync(s =>
        {
            s.Profiles.RemoveAll(p => p.Id == profile.Id); s.Profiles.Add(profile); s.ActiveProfileId = profile.Id;
            s.Suppressions = suppressions.Select(x => new DiagnosticSuppression { RuleId = x.RuleId, Animation = x.Animation, RegionId = x.RegionId, FindingKey = x.FindingKey, Fingerprint = x.Fingerprint, Note = x.Note }).ToList();
        }, editor.IsBuiltIn ? "Customize diagnostic profile" : "Edit diagnostic profile");
        if (!done) return null;
        ActiveDiagnosticProfileId = profile.Id; StructureStatus = $"Diagnostic profile '{profile.Name}' saved: {profile.Regions.Count} region and {profile.Sequences.Count} sequence expectation(s), {suppressions.Count} suppression(s).";
        return profile.Id;
    }
}

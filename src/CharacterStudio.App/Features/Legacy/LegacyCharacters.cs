using System.IO;
using System.Text;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>ACS 1.5 characters in the editor (phase L6): the normal Open ACS path recognizes compound files and plays them read-only through
/// the runtime (<see cref="Acs15CharacterSource"/>); Decompile imports them into an editable project and asks for an explicit decision
/// before a partial import omits damaged animations. A compact status-bar warning gives access to the loading or import report.</summary>
public sealed partial class MainWindowViewModel
{
    Func<string, CancellationToken, Task<Acs15Document>> loadLegacy = (path, token) => Task.Run(() => Acs15Document.Open(path, cancellation: token), token);
    Func<string, CancellationToken, Task<LegacyImportReport>> inspectLegacy = (path, token) => Task.Run(() => LegacyImport.Inspect(path, token), token);
    Func<string, string, CancellationToken, Task> decompilePartial = (source, destination, token) => Task.Run(() => LegacyImport.Decompile(source, destination, new(AllowPartial: true), token), token);
    /// <summary>Asked before a partial ACS 1.5 import (the report lists what would be omitted); true continues. Null declines.</summary>
    public Func<LegacyImportReport, Task<bool>>? PartialImportPrompt { get; set; }
    /// <summary>Raised when the user asks to see the ACS 1.5 loading or import report.</summary>
    public event Action<string, string>? LegacyReportRequested;
    public RelayCommand ShowLegacyReportCommand { get; private set; } = null!;

    void InitializeLegacy() => ShowLegacyReportCommand = new(() => LegacyReportRequested?.Invoke(LegacyReportTitle, LegacyReportText), () => HasLegacySource);

    /// <summary>True for an ACS 1.5 file opened directly or for a project imported from one.</summary>
    public bool HasLegacySource => document?.Legacy != null || document?.Project?.Model.Legacy != null;
    /// <summary>Source format and version for Properties: "ACS 1.5 (1.31) · read-only" or "ACS 1.5 (1.31) imported · compiles to ACS 2.1".</summary>
    public string SourceFormatText => document?.Legacy is { } l ? $"ACS 1.5 ({l.Header.Version}) · read-only"
        : document?.Project?.Model.Legacy is { } p ? $"ACS 1.5 ({p.Version}) imported · compiles to ACS 2.1" : "";
    int LegacyUnavailableCount => document?.Legacy?.Unavailable.Count ?? document?.Project?.Model.Legacy?.Streams.Count(s => s.Status == "omitted") ?? 0;
    /// <summary>The compact persistent warning of a partial legacy character (empty otherwise).</summary>
    public string LegacyWarningText => LegacyUnavailableCount switch
    {
        0 => "",
        int n => document?.Legacy != null ? $"⚠ {n} damaged animation{(n == 1 ? "" : "s")} unavailable" : $"⚠ {n} damaged animation{(n == 1 ? "" : "s")} omitted",
    };
    public bool HasLegacyWarning => LegacyUnavailableCount > 0;
    string LegacyReportTitle => document?.Legacy != null ? "ACS 1.5 loading report" : "ACS 1.5 import report";

    /// <summary>The loading report of a directly opened ACS 1.5 file, or the stored import report of an imported project.</summary>
    public string LegacyReportText
    {
        get
        {
            var b = new StringBuilder();
            void Section(string title, IEnumerable<string> lines) { var list = lines.ToList(); b.AppendLine($"{title} ({list.Count})"); foreach (string l in list) b.AppendLine("  " + l); b.AppendLine(); }
            if (document?.Legacy is { } d)
            {
                var h = d.Header;
                b.AppendLine($"{Path.GetFileName(d.Source)} · ACS {h.Version} · container MS-CFB v{d.File.Container.MajorVersion} · root CLSID {d.File.Container.RootClsid.ToString("B").ToUpperInvariant()}");
                b.AppendLine($"Style 0x{h.Style:X8} · {h.Width}×{h.Height} · {h.Palette.Length} colors · read-only (Decompile to import; output is ACS 2.1)").AppendLine();
                Section("Loaded animations", d.Character.Animations.Select(a => a.Name));
                Section("Unavailable animations (damaged streams)", d.Unavailable.Select(u => $"{u.Name} — {u.StreamName}: {u.Category}/{u.Kind}: {u.Message}"));
                Section("Findings (missing state and return targets, unknown values, checksums)", d.Findings);
                Section("Conversion conventions used for playback and import", d.Conventions);
                var sounds = new List<string>();
                for (int i = 0; i < d.SoundOrigins.Count; i++)
                {
                    try { d.ReadSound(i); }
                    catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { sounds.Add($"{d.SoundOrigins[i].StreamName} sound {d.SoundOrigins[i].LocalSound}: {ex.Message} (bytes preserved)"); }
                }
                Section("Unsupported or malformed sounds", sounds);
            }
            else if (document?.Project?.Model is { Legacy: { } g } m)
            {
                b.AppendLine($"Imported from ACS {g.Version} · source SHA-256 {m.SourceSha256} ({m.SourceBytes:N0} bytes) · container MS-CFB v{g.ContainerVersion} · root CLSID {g.RootClsid}");
                b.AppendLine($"Original Style 0x{g.Style:X8} · balloon tail {(g.BalloonTail.Length == 0 ? "none" : g.BalloonTail)} · decoded offsets refer to decoded streams, not to the file").AppendLine();
                Section("Imported streams", g.Streams.Where(s => s.Status == "imported").Select(s => $"{s.Animation} — {s.Name} ({s.DecodedBytes:N0} decoded bytes, checksum 0x{s.Checksum:X8})"));
                Section("Omitted animations (damaged streams)", g.Streams.Where(s => s.Status == "omitted").Select(s => $"{s.Animation} — {s.Name}: {s.Error}"));
                Section("Findings", g.Findings);
                Section("Applied conventions and defaults", g.Conventions);
                Section("Preserved unknown values and dropped records", g.UnknownValues.Select(v => $"{v.Stream} @0x{v.DecodedOffset:X}: {v.Field} = {v.Value}"));
                b.AppendLine($"Provenance records: {g.Origins.Count} (frame images {g.Origins.Count(o => o.Kind == "frame-image")}, mouth bitmaps {g.Origins.Count(o => o.Kind == "mouth-image")}, sounds {g.Origins.Count(o => o.Kind == "sound")})");
            }
            return b.ToString();
        }
    }

    void NotifyLegacy()
    {
        Changed(nameof(HasLegacySource)); Changed(nameof(SourceFormatText)); Changed(nameof(LegacyWarningText)); Changed(nameof(HasLegacyWarning));
        ShowLegacyReportCommand?.Refresh();
    }

    static bool IsCompoundFile(string path)
    {
        // A file that cannot be read is left to the normal reader, which reports the error with its own message.
        Span<byte> head = stackalloc byte[8];
        try { using var stream = File.OpenRead(path); return stream.ReadAtLeast(head, 8, throwOnEndOfStream: false) == 8 && CompoundFile.HasSignature(head); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Opens the runtime source of a directly opened character file: ACS 2.x (unchanged path) or ACS 1.5.</summary>
    async Task<PreviewSource> OpenCharacterFileAsync(string path, CancellationToken token)
        => IsCompoundFile(path) ? new PreviewSource(new Acs15CharacterSource(await loadLegacy(path, token))) : new PreviewSource(new AcsCharacterSource(await load(path, token)));

    /// <summary>For an ACS 1.5 source: false when the import must not start (the user declined a partial import); <paramref name="partial"/>
    /// is set when the confirmed import omits damaged animations.</summary>
    async Task<(bool Proceed, bool Partial)> ConfirmLegacyImportAsync(string source, CancellationToken token)
    {
        if (!IsCompoundFile(source)) return (true, false);
        var report = await inspectLegacy(source, token);
        if (!report.IsPartial) return (true, false);
        bool accepted = PartialImportPrompt != null && await PartialImportPrompt(report);
        return (accepted, true);
    }

    /// <summary>The question asked before a partial import.</summary>
    public static string PartialImportQuestion(LegacyImportReport report) =>
        $"{Path.GetFileName(report.Source)} (ACS {report.Version}) has {report.Unavailable.Count} damaged animation{(report.Unavailable.Count == 1 ? "" : "s")} that cannot be imported:\n\n" +
        string.Join("\n", report.Unavailable.Select(u => $"  • {u.Name} ({u.Category}: {u.Kind})")) +
        $"\n\n{report.ImportedAnimations.Count} intact animations will be imported. States and returns that name the damaged animations are kept and reported; nothing is replaced or repaired. The original file is not changed.\n\nImport the intact animations?";
}

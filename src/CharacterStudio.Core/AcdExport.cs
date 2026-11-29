using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CharacterRuntime.Acs;

namespace CharacterStudio.Core;

/// <summary>Options of an ACD export.</summary>
/// <param name="Name">File stem of the <c>.acd</c> file; default: the character name of the first localized entry (sanitized), else "character".</param>
/// <param name="FontDpi">DPI used to convert the stored LOGFONT pixel height into the ACD point size (ACE converts back with the DPI of the
/// machine that builds the character; observed: FontHeight 13 → −22 at 120 DPI). 96 reproduces the stored height for the corpus values.</param>
public sealed record AcdExportOptions(string? Name = null, int FontDpi = 96);

/// <summary>One kind of information that the ACD text format cannot carry (or that a consumer regenerates), with how often it occurs.</summary>
/// <param name="Code">Stable identifier, for example <c>image-region</c>.</param>
/// <param name="Count">Number of affected items.</param>
/// <param name="Examples">Up to eight affected locations.</param>
public sealed record AcdLossyItem(string Code, int Count, string Message, IReadOnlyList<string> Examples);

/// <summary>The machine-readable report of an ACD export: what was written and every feature that is not represented losslessly.</summary>
public sealed record AcdExportReport(string Format, string Directory, string Acd, string Sha256, int Images, int Sounds, int Animations, int Frames,
    int States, IReadOnlyList<string> Files, IReadOnlyList<AcdLossyItem> Lossy, IReadOnlyList<string> Notices);

/// <summary>An ACD definition built in memory: the text (Windows-1252, CRLF), the asset files by relative path, and the report items.</summary>
public sealed record AcdPackage(string AcdFileName, byte[] Text, IReadOnlyList<KeyValuePair<string, byte[]>> Files, IReadOnlyList<AcdLossyItem> Lossy,
    IReadOnlyList<string> Notices, int Frames);

/// <summary>
/// Exports an editable project as a Microsoft Agent Character Description (ACD, "Character Version 2.1"): the text format read by the
/// Microsoft Agent Character Editor (ACE 2.00.0.2124). The layout follows the real ACD files of the corpus (Victor, the panda files):
/// tab indentation, CRLF, separators, 8-bit indexed BMP files per image record with the character palette, <c>Images\ColorTable.bmp</c>,
/// WAV files as stored. Evidence and verification: docs/architecture/AcdExportVerification.md.
/// </summary>
/// <remarks>Nothing is dropped silently: everything the format cannot carry, and everything a consumer regenerates (checksums, image
/// regions, mouth anchor words), is listed in <see cref="AcdPackage.Lossy"/>. The export never writes into an existing directory.</remarks>
public static class AcdExporter
{
    public const string Separator = "//-------------------------------------------------------------------//";
    /// <summary>The DefaultFrameDuration written (no ACS field; ACE editor default for new frames, 10 in all four corpus ACDs).</summary>
    public const int DefaultFrameDuration = 10;
    /// <summary>The largest Duration ACE accepts ("Expected Duration = 0-655", probe); the ACS field is a u16.</summary>
    public const int MaxDuration = 655;
    static string Upper(string value) => value.ToUpperInvariant();
    static string Invariant(FormattableString value) => FormattableString.Invariant(value);
    /// <summary>The Microsoft Agent standard state names in their documented case (as written in the Victor ACD).</summary>
    static readonly string[] StandardStates = ["Showing", "Hiding", "GesturingLeft", "GesturingRight", "GesturingUp", "GesturingDown", "Listening",
        "Hearing", "IdlingLevel1", "IdlingLevel2", "IdlingLevel3", "MovingLeft", "MovingRight", "MovingUp", "MovingDown", "Speaking"];
    static readonly string[] MouthNames = ["Closed", "OpenWide1", "OpenWide2", "OpenWide3", "OpenWide4", "OpenMedium", "OpenNarrow"];

    /// <summary>Builds the ACD text and its asset files in memory (nothing is written).</summary>
    public static AcdPackage Build(ProjectDocument project, AcdExportOptions? options = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        var o = options ?? new();
        if (o.FontDpi is < 48 or > 960) throw new ArgumentOutOfRangeException(nameof(options), "FontDpi must be 48..960.");
        project.Validate(cancellation);
        var m = project.Model; var meta = m.Metadata;
        var lossy = new Dictionary<string, (string Message, int Count, List<string> Examples)>(StringComparer.Ordinal);
        void Lossy(string code, string message, string where, int count = 1)
        {
            if (!lossy.TryGetValue(code, out var entry)) entry = (message, 0, []);
            if (entry.Examples.Count < 8 && where.Length > 0) entry.Examples.Add(where);
            lossy[code] = (entry.Message, entry.Count + count, entry.Examples);
        }
        var notices = new List<string>
        {
            "Format: Microsoft Agent Character Description, Character Version 2.1 (ANSI text: Windows-1252, each DefineInfo block in the ANSI code page of its LANGID; CRLF, tab indentation) as written in the corpus ACD files and accepted by ACE 2.00.0.2124.",
            $"DefaultFrameDuration = {DefaultFrameDuration} is an editor default; the ACS format has no such field.",
            "Frame, branch and exit numbers are written 1-based (ACS stores 0-based targets).",
        };
        var files = new List<KeyValuePair<string, byte[]>>();
        int digitsImages = Math.Max(4, m.Images.Count.ToString(CultureInfo.InvariantCulture).Length);
        int digitsSounds = Math.Max(4, m.Sounds.Count.ToString(CultureInfo.InvariantCulture).Length);
        string ImagePath(int i) => "Images\\" + i.ToString("D" + digitsImages, CultureInfo.InvariantCulture) + ".bmp";
        string SoundPath(int i) => "Audio\\" + i.ToString("D" + digitsSounds, CultureInfo.InvariantCulture) + ".wav";
        var imageIds = m.Images.Select((x, i) => (x.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);
        var soundIds = m.Sounds.Select((x, i) => (x.Id, i)).ToDictionary(x => x.Id, x => x.i, StringComparer.Ordinal);
        var w = new AcdTextWriter(Lossy);

        // Palette and images.
        uint[] palette = meta.Palette;
        if (palette.Length != 256) Lossy("palette-size", "The palette has fewer than 256 entries; ColorTable.bmp and every image BMP carry 256 entries (missing entries are written as 0), and a consumer reads 256.", $"{palette.Length} entries");
        if (palette.Any(c => (c & 0xFF000000) != 0)) Lossy("palette-reserved-byte", "Palette entries with a nonzero high (RGBQUAD reserved) byte are written raw; whether a consumer keeps the byte is unverified.", "", palette.Count(c => (c & 0xFF000000) != 0));
        var fullPalette = new uint[256]; palette.AsSpan(0, Math.Min(256, palette.Length)).CopyTo(fullPalette);
        files.Add(new("Images\\ColorTable.bmp", Bmp.Indexed(256, 1, Enumerable.Range(0, 256).Select(i => (byte)i).ToArray(), fullPalette)));
        // ACE numbers images and sounds by first use (observed: per frame the DefineImage files, then the DefineMouth files, in text
        // order; one index per file name). A rebuilt character keeps the project indices only when they already follow that order.
        var imageOrder = new List<int>(); var soundOrder = new List<int>(); var usedImages = new HashSet<int>(); var usedSounds = new HashSet<int>();
        foreach (var a in m.Animations) foreach (var f in a.Frames)
        {
            foreach (var l in f.Layers) if (usedImages.Add(imageIds[l.ImageId])) imageOrder.Add(imageIds[l.ImageId]);
            foreach (var r in MouthOverlayRecords.Read(f.MouthRecords)) if (r.Type <= 6 && r.ImageIndex < m.Images.Count && usedImages.Add((int)r.ImageIndex)) imageOrder.Add((int)r.ImageIndex);
            if (f.SoundId != null && usedSounds.Add(soundIds[f.SoundId])) soundOrder.Add(soundIds[f.SoundId]);
        }
        int movedImages = imageOrder.Where((index, position) => index != position).Count(), movedSounds = soundOrder.Where((index, position) => index != position).Count();
        if (movedImages > 0) Lossy("image-order", "ACE numbers images by first use; these images get another index in a rebuilt character (content and references are unchanged).", "", movedImages);
        if (movedSounds > 0) Lossy("sound-order", "ACE numbers sounds by first use; these sounds get another index in a rebuilt character (content and references are unchanged).", "", movedSounds);
        for (int i = 0; i < m.Images.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested(); var image = m.Images[i];
            byte[] indices = project.ReadBlob(image.Indices);
            files.Add(new(ImagePath(i), Bmp.Indexed(image.Width, image.Height, indices, fullPalette)));
            if (image.Undecodable != null) Lossy("image-undecodable", "The source image block cannot be decoded; its original bytes cannot be represented, a transparent placeholder BMP is written.", ImagePath(i));
            byte[] raw = project.ReadBlob(image.Original);
            if (image.Undecodable == null && ImageRecordFormat.TryReadHeader(raw, out var header) && ImageRecordFormat.PayloadFits(raw, header) && ImageRecordFormat.Suffix(raw, header) is { Length: > 0 } suffix && !IsEmptyRegion(suffix))
                Lossy("image-region", "Image region data (the auxiliary mask/region envelope after the pixels) has no ACD keyword; the consumer regenerates it from the pixels.", ImagePath(i));
            if (image.Checksum != 0) Lossy("image-checksum", "Image index checksum words have no ACD keyword; the consumer computes its own.", ImagePath(i));
            if (!usedImages.Contains(i)) Lossy("image-unreferenced", "Image is not referenced by any frame or mouth; the BMP is written but the ACD cannot reference it, so a rebuilt character omits it.", ImagePath(i));
        }
        for (int i = 0; i < m.Sounds.Count; i++)
        {
            byte[] sound = project.ReadSound(i); files.Add(new(SoundPath(i), sound));
            if (!(sound.Length >= 12 && sound.AsSpan(0, 4).SequenceEqual("RIFF"u8) && sound.AsSpan(8, 4).SequenceEqual("WAVE"u8)))
                Lossy("sound-not-wave", "The stored sound is not a RIFF/WAVE file; it is written as stored with the .wav extension, a consumer may refuse it.", SoundPath(i));
            if (m.Sounds[i].Checksum != 0) Lossy("sound-checksum", "Sound index checksum words have no ACD keyword; the consumer computes its own.", SoundPath(i));
            if (!usedSounds.Contains(i)) Lossy("sound-unreferenced", "Sound is not referenced by any frame; the WAV is written but a rebuilt character omits it.", SoundPath(i));
        }

        // Header comment and character.
        if (meta.Major != 2 || meta.Minor != 1) Lossy("character-version", "ACE writes Character Version 2.1; a different stored version is not representable.", $"{meta.Major}.{meta.Minor}");
        w.Line(Separator); w.Line("//"); w.Line("//\tMicrosoft Agent Character Description"); w.Line("//");
        w.Line($"//\tCharacter Version {meta.Major}.{meta.Minor}"); w.Line("//\tCopyright (c) 1996-98, Microsoft Corporation"); w.Line("//"); w.Line(Separator);
        w.Line(); w.Line("DefineCharacter"); w.Line();
        foreach (var name in meta.Names)
        {
            string at = $"DefineInfo 0x{name.Language:X4}";
            int cp = CodePage(name.Language);
            if (cp is 0 or 65001) { Lossy("names-code-page", "The language has no ANSI code page (or an unknown LANGID); its text is written in Windows-1252.", at); cp = AcdTextWriter.DefaultCodePage; }
            w.Line($"\tDefineInfo 0x{name.Language:X4}");
            if (name.Name.Length > 0) w.Line("\t\tName = " + w.Quote(name.Name, at + " Name", cp), cp);
            if (name.Description.Length > 0) w.Line("\t\tDescription = " + w.Quote(name.Description, at + " Description", cp), cp);
            if (name.ExtraDescription.Length > 0) w.Line("\t\tExtraData = " + w.Quote(name.ExtraDescription, at + " ExtraData", cp), cp);
            w.Line("\tEndInfo"); w.Line();
        }
        if (meta.Names.Count == 0) Lossy("names-empty", "The character has no localized name; ACE requires at least the default language entry.", "");
        if (meta.Names.Select(n => n.Language).Distinct().Count() != meta.Names.Count) Lossy("names-duplicate-language", "Several localized entries use the same language; a consumer keeps one per language.", "");
        w.Line("\tGUID = " + meta.Id.ToString("B", CultureInfo.InvariantCulture).ToUpperInvariant());
        var icon = m.Opaque.FirstOrDefault(x => x.Kind == "icon") is { } iconBlock ? project.ReadBlob(iconBlock.Data) : null;
        if (icon is { Length: > 1 })
        {
            if (Ico.FromIconBlock(icon) is { } ico)
            {
                files.Add(new("Images\\Icon.ico", ico)); w.Line("\tIcon = \"Images\\Icon.ico\"");
                Lossy("icon-reloaded", "ACE loads the .ico at the building machine's icon size and stores its own DIBs (observed: Genie's 16×16 icon became 20×20 at 120 DPI); the icon bytes are not kept.", "Images\\Icon.ico");
            }
            else Lossy("icon-unsupported", "The icon block is not a mask+color DIB pair that converts to an .ico file; it is not exported.", "");
        }
        w.Line($"\tWidth = {meta.Width}"); w.Line($"\tHeight = {meta.Height}"); w.Line($"\tTransparency = {meta.TransparentIndex}");
        w.Line($"\tDefaultFrameDuration = {DefaultFrameDuration}");
        w.Line("\tStyle = " + StyleText(meta.Style, Lossy));
        if (meta.UnknownHeader != HeaderConventions.ObservedHeaderWord)
            Lossy("header-word", "The header word after Style has no ACD keyword; ACE writes 2 (observed after an ACE build of Victor).", meta.UnknownHeader.ToString(CultureInfo.InvariantCulture));
        var metadata = project.CharacterMetadata;
        if (metadata.Tts.State == MetadataBlockState.Active)
        {
            if (metadata.Tts.Value is { } tts)
            {
                w.Line("\tTTSEngineID = " + tts.Engine.ToString("B", CultureInfo.InvariantCulture).ToUpperInvariant());
                w.Line("\tTTSModeID = " + tts.Mode.ToString("B", CultureInfo.InvariantCulture).ToUpperInvariant());
                if (tts.Speed != -1) w.Line($"\tTTSSpeed = {tts.Speed.ToString(CultureInfo.InvariantCulture)}");
                if (tts.Pitch != -1) w.Line($"\tTTSPitch = {tts.Pitch.ToString(CultureInfo.InvariantCulture)}");
                if (tts.Voice is { } v)
                {
                    w.Line($"\tTTSLangID = 0x{v.Language:X4}");
                    if (v.LanguageText.Length > 0) w.Line("\tTTSLangDialect = " + w.Quote(v.LanguageText, "TTSLangDialect"));
                    w.Line($"\tTTSGender = {v.Gender}"); w.Line($"\tTTSAge = {v.Age}");
                    if (v.Style.Length > 0) w.Line("\tTTSStyle = " + w.Quote(v.Style, "TTSStyle"));
                }
                else Lossy("tts-voice-absent", "The TTS block has no voice part (flag 0); the ACD voice keywords always produce one.", "");
            }
            else Lossy("tts-unreadable", "The TTS block is not well formed and is not exported: " + metadata.Tts.Problem, "");
        }
        if (metadata.Tts.State == MetadataBlockState.Disabled) Lossy("tts-disabled", "Retained configuration of disabled text-to-speech is editor-only and not exported.", "");
        w.Line("\tColorTable = \"Images\\ColorTable.bmp\"");
        w.Line(); w.Line("EndCharacter"); w.Block();

        if (metadata.Balloon.State == MetadataBlockState.Active)
        {
            if (metadata.Balloon.Value is { } b)
            {
                w.Line("DefineBalloon"); w.Line($"\tNumLines = {b.Lines}"); w.Line($"\tCharsPerLine = {b.CharsPerLine}");
                w.Line("\tFontName = " + w.Quote(b.FontName, "FontName"));
                int points = b.FontHeight < 0 ? (int)Math.Round(-b.FontHeight * 72.0 / o.FontDpi, MidpointRounding.AwayFromZero) : b.FontHeight;
                w.Line($"\tFontHeight = {points.ToString(CultureInfo.InvariantCulture)}");
                Lossy("balloon-font-height", $"FontHeight is a point size; the stored LOGFONT height {b.FontHeight} was converted at {o.FontDpi} DPI and ACE converts it back with the DPI of the building machine.", b.FontHeight.ToString(CultureInfo.InvariantCulture));
                if (b.FontHeight >= 0) Lossy("balloon-font-cell-height", "A non-negative LOGFONT height (cell height) has no ACD form; it is written unchanged as a point size.", b.FontHeight.ToString(CultureInfo.InvariantCulture));
                var style = new List<string>();
                if (b.FontWeight == 700) style.Add("BOLD"); else if (b.FontWeight != 400) Lossy("balloon-font-weight", "Only FW_NORMAL (400) and FW_BOLD (700, ACD BOLD) are representable.", b.FontWeight.ToString(CultureInfo.InvariantCulture));
                // Observed: ACE writes FontStyle ITALIC as the second word after the weight = 1 (U-06); the first word stays 0.
                if (b.UnknownWord2 == 1) style.Add("ITALIC"); else if (b.UnknownWord2 != 0) Lossy("balloon-font-italic-word", "Only 0 and 1 (ACD ITALIC) are representable in the second font word after the weight.", b.UnknownWord2.ToString(CultureInfo.InvariantCulture));
                if (b.UnknownWord1 != 0) Lossy("balloon-font-word", "The first font word after the weight (U-06) has no ACD keyword (ACE writes 0).", b.UnknownWord1.ToString(CultureInfo.InvariantCulture));
                if (style.Count > 0) w.Line("\tFontStyle = " + string.Join(" | ", style));
                w.Line($"\tForeColor = {b.ForeColor:x8}"); w.Line($"\tBackColor = {b.BackColor:x8}"); w.Line($"\tBorderColor = {b.BorderColor:x8}");
                w.Line("EndBalloon"); w.Block();
            }
            else Lossy("balloon-unreadable", "The balloon block is not well formed and is not exported: " + metadata.Balloon.Problem, "");
        }
        if (metadata.Balloon.State == MetadataBlockState.Disabled) Lossy("balloon-disabled", "Retained configuration of a disabled word balloon is editor-only and not exported.", "");
        foreach (var opaque in m.Opaque.Where(x => x.Kind is not ("tts" or "balloon" or "icon" or "header-tail") && !ProjectDocument.IsMetadataKind(x.Kind)))
            Lossy("opaque-block", "Retained bytes without an ACD keyword (unknown or redundant ACS blocks) are not exported.", opaque.Kind);

        // Animations.
        int frames = 0;
        foreach (var a in m.Animations)
        {
            cancellation.ThrowIfCancellationRequested();
            string an = a.Name;
            w.Line("DefineAnimation " + w.Quote(a.Name, "animation " + an)); w.Line();
            // Observed: ACE stores the animation record name, the return name and state names upper-cased (Victor, Genie, probe).
            if (!a.StoredName.Equals(Upper(a.Name), StringComparison.Ordinal)) Lossy("animation-stored-name", "ACE stores the upper-cased index name inside the animation record; a different stored name is not representable.", $"{an} (stored '{a.StoredName}')");
            if (a.ReturnType == 0)
            {
                w.Line("\tReturn = " + w.Quote(a.ReturnName, "return of " + an));
                if (!a.ReturnName.Equals(Upper(a.ReturnName), StringComparison.Ordinal)) Lossy("name-case", "ACE upper-cases return and state names; the stored case is not kept.", "return of " + an);
            }
            else
            {
                w.Line($"\tTransitionType = {a.ReturnType}");
                if (a.ReturnName.Length > 0) Lossy("animation-return-name", "A return animation name stored with TransitionType 1 or 2 is not representable.", an);
            }
            if (a.ReturnType > 2) Lossy("animation-transition-unknown", "TransitionType values above 2 are unknown to ACE.", an);
            if (a.Tail.Length > 0) Lossy("animation-tail", "Uninterpreted bytes after the animation record are not representable.", an, a.Tail.Length);
            w.Line();
            var sentinels = ExitSentinels(a);
            for (int fi = 0; fi < a.Frames.Count; fi++)
            {
                var f = a.Frames[fi]; string at = $"{an}[{fi}]"; frames++; short sentinel = sentinels[fi];
                w.Line("\tDefineFrame"); w.Line($"\t\tDuration = {f.DurationTicks}");
                if (f.DurationTicks > MaxDuration) Lossy("frame-duration-range", $"ACE refuses durations above {MaxDuration} (\"Duration = 0-{MaxDuration}\"); the stored value is written and the definition does not build in ACE.", $"{at} ({f.DurationTicks})");
                if (f.SoundId != null) w.Line($"\t\tSoundEffect = \"{SoundPath(soundIds[f.SoundId])}\"");
                else if (f.SoundSentinel != -1) Lossy("frame-sound-sentinel", "A 'no sound' value other than −1 is not representable (written as no SoundEffect).", $"{at} ({f.SoundSentinel})");
                if (f.ExitFrame >= 0) w.Line($"\t\tExitBranch = {f.ExitFrame + 1}");
                else if (f.ExitFrame != sentinel) Lossy("frame-exit-sentinel", "The 'no exit branch' value (−1/−2, U-05) has no ACD form; ACE chooses it from the branching (inferred rule, see ExitSentinels), and these stored values are predicted to change.", $"{at} ({f.ExitFrame} → {sentinel})");
                if (f.ExitFrame >= a.Frames.Count) Lossy("frame-exit-out-of-range", "ExitBranch points past the last frame; ACE may refuse or change it.", at);
                if (f.Branches.Length > 0)
                {
                    w.Line("\t\tDefineBranching"); int sum = 0;
                    foreach (uint branch in f.Branches)
                    {
                        int target = (int)(branch & 0xffff), probability = (int)(branch >> 16); sum += probability;
                        w.Line($"\t\t\tBranchTo = {target + 1}"); w.Line($"\t\t\tProbability = {probability}");
                        if (target >= a.Frames.Count) Lossy("branch-target-out-of-range", "BranchTo points past the last frame; ACE may refuse it.", at);
                        if (probability is 0 or > 100) Lossy("branch-probability-range", "ACE accepts probabilities 1..100 only.", $"{at} ({probability})");
                    }
                    w.Line("\t\tEndBranching");
                    if (f.Branches.Length > 3) Lossy("branch-count", "ACE accepts at most 3 branches per frame.", at);
                    if (sum > 100) Lossy("branch-probability-sum", "ACE refuses frames whose branch probabilities exceed 100 in total.", at);
                }
                var mouths = MouthOverlayRecords.Read(f.MouthRecords);
                foreach (var r in mouths)
                {
                    if (r.Type > 6) { Lossy("mouth-type-unknown", "Mouth records with an unknown type are not representable and are not exported.", $"{at} (type {r.Type})"); continue; }
                    if (r.ImageIndex >= m.Images.Count) { Lossy("mouth-image-out-of-range", "Mouth records whose image index is not an image are not representable and are not exported.", $"{at} ({r.ImageIndex})"); continue; }
                    w.Line("\t\tDefineMouth"); w.Line("\t\t\tType = " + MouthNames[r.Type]); w.Line($"\t\t\tFilename = \"{ImagePath((int)r.ImageIndex)}\"");
                    if (r.X != 0) w.Line(Invariant($"\t\t\tOffsetX = {r.X}"));
                    if (r.Y != 0) w.Line(Invariant($"\t\t\tOffsetY = {r.Y}"));
                    // ACE: 'Expected "ReplaceBaseFrame = 0-1"'; 1 sets the record's replace flag (probe), 0 is the default.
                    if (r.ReplaceFlag == 1) w.Line("\t\t\tReplaceBaseFrame = 1");
                    else if (r.ReplaceFlag != 0) Lossy("mouth-replace-flag", "Mouth replace flags other than 0/1 are not representable.", $"{at} ({r.ReplaceFlag})");
                    w.Line("\t\tEndMouth");
                    Lossy("mouth-anchor", "The mouth anchor words (record +10/+12, U-04) have no ACD keyword; ACE computes them when it builds the character (equal to the source for Victor 296/296 and Genie 217/217).", "");
                }
                if (mouths.Select(r => r.Type).Distinct().Count() != mouths.Count) Lossy("mouth-type-duplicate", "ACE refuses a frame that defines the same mouth type twice.", at);
                foreach (var l in f.Layers)
                {
                    w.Line("\t\tDefineImage"); w.Line($"\t\t\tFilename = \"{ImagePath(imageIds[l.ImageId])}\"");
                    if (l.X != 0) w.Line(Invariant($"\t\t\tOffsetX = {l.X}"));
                    if (l.Y != 0) w.Line(Invariant($"\t\t\tOffsetY = {l.Y}"));
                    w.Line("\t\tEndImage");
                }
                w.Line("\tEndFrame"); w.Line();
            }
            w.Line("EndAnimation"); w.Block();
        }

        // States.
        var animationNames = new HashSet<string>(m.Animations.Select(a => a.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var s in m.States)
        {
            // ACS stores state names upper-cased (ACE upper-cases them); like the corpus ACDs, the standard state names and the animation
            // index names are written in their usual case. Only the case changes, which ACE undoes.
            string stateName = StandardStates.FirstOrDefault(x => x.Equals(s.Name, StringComparison.OrdinalIgnoreCase)) ?? s.Name;
            w.Line("DefineState " + w.Quote(stateName, "state " + s.Name));
            if (!s.Name.Equals(Upper(s.Name), StringComparison.Ordinal)) Lossy("name-case", "ACE upper-cases return and state names; the stored case is not kept.", "state " + s.Name);
            foreach (string name in s.Animations)
            {
                var matches = m.Animations.Where(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToArray();
                w.Line("\tAnimation = " + w.Quote(matches.Length == 1 ? matches[0].Name : name, "state " + s.Name));
                if (!name.Equals(Upper(name), StringComparison.Ordinal)) Lossy("name-case", "ACE upper-cases return and state names; the stored case is not kept.", $"state {s.Name}: {name}");
                if (!animationNames.Contains(name)) Lossy("state-animation-missing", "A state names an animation that does not exist; ACE reports it when building.", $"{s.Name}: {name}");
            }
            w.Line("EndState"); w.Block();
        }

        if (m.ImportSettings != null || m.RegionPresets != null || m.Diagnostics != null || m.Legacy != null)
            notices.Add("Editor-only project data (import settings, region presets, diagnostic profiles, ACS 1.5 provenance) is not part of a character definition and is not exported.");
        // ACE is an ANSI program: it cannot open a path outside the ANSI code page (observed: an Arabic file name was not built). The stem is
        // ASCII: the requested name, else the first English, else any localized name that has ASCII letters or digits, else "character".
        static string Ascii(string value) => CharacterStudio.Imaging.PngExport.Sanitize(new string(value.Select(c => c is >= ' ' and <= '~' && c != '.' ? c : '_').ToArray()));
        string stem = new[] { o.Name }.Concat(meta.Names.OrderBy(n => (n.Language & 0x3FF) == 9 ? 0 : 1).Select(n => n.Name)).Append("character")
            .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => Ascii(n!)).First(n => n.Any(char.IsAsciiLetterOrDigit));
        if (o.Name != null && stem != Ascii(o.Name)) notices.Add("The requested file name was replaced because it has no ASCII letters or digits.");
        var list = lossy.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => new AcdLossyItem(x.Key, x.Value.Count, x.Value.Message, x.Value.Examples.AsReadOnly())).ToArray();
        return new(stem + ".acd", w.ToArray(), files.AsReadOnly(), list, notices.AsReadOnly(), frames);
    }

    /// <summary>Writes <c>&lt;name&gt;.acd</c>, its assets and <c>export-report.json</c> into the new directory <paramref name="destination"/>.</summary>
    /// <param name="original">The project (or source) directory; the export is refused inside it.</param>
    /// <exception cref="IOException">The destination exists (existing files and directories are never replaced).</exception>
    /// <exception cref="ArgumentException">The destination is protected, inside <paramref name="original"/> or crosses a link.</exception>
    public static AcdExportReport Export(ProjectDocument project, string destination, AcdExportOptions? options = null, string? original = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        string output = ProjectPaths.Output(destination);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (original != null)
        {
            string source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(original));
            if (output.Equals(source, comparison) || output.StartsWith(source + Path.DirectorySeparatorChar, comparison))
                throw new ArgumentException("ACD export cannot be written into the original project or source directory.");
        }
        if (File.Exists(output) || Directory.Exists(output)) throw new IOException("ACD export destination must not exist; existing files and directories are never replaced.");
        var package = Build(project, options, cancellation);
        string parent = Path.GetDirectoryName(output)!; Directory.CreateDirectory(parent);
        string staging = Path.Combine(parent, ".agentstudio-acd-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            Directory.CreateDirectory(staging);
            void Put(string relative, byte[] bytes)
            {
                cancellation.ThrowIfCancellationRequested(); string slash = relative.Replace('\\', '/'); ProjectPaths.Relative(slash);
                string path = Path.GetFullPath(Path.Combine(staging, slash));
                if (!path.StartsWith(staging + Path.DirectorySeparatorChar, comparison)) throw new ArgumentException("Unsafe export path: " + relative);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!); ProjectPaths.NoLinks(path);
                using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None); stream.Write(bytes); stream.Flush(true);
            }
            Put(package.AcdFileName, package.Text);
            foreach (var file in package.Files) Put(file.Key, file.Value);
            string sha = Convert.ToHexString(SHA256.HashData(package.Text));
            var names = new[] { package.AcdFileName }.Concat(package.Files.Select(f => f.Key)).Append("export-report.json").ToArray();
            var report = new AcdExportReport("Microsoft Agent Character Description 2.1", output, Path.Combine(output, package.AcdFileName), sha,
                project.Model.Images.Count, project.Model.Sounds.Count, project.Model.Animations.Count, package.Frames, project.Model.States.Count, names, package.Lossy, package.Notices);
            Put("export-report.json", System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(report with { Directory = "", Acd = package.AcdFileName }, ReportJson));
            cancellation.ThrowIfCancellationRequested(); ProjectPaths.NoLinks(output); ProjectPaths.NoLinks(staging);
            Directory.Move(staging, output);
            return report;
        }
        finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
    }
    static readonly System.Text.Json.JsonSerializerOptions ReportJson = new() { WriteIndented = true, PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase };

    /// <summary>The value ACE stores for a frame without ExitBranch, inferred from ACE builds (docs/architecture/AcdExportVerification.md):
    /// −1 when the animation has no ExitBranch; otherwise −2 when every normal-playback path from the frame (branch targets with a nonzero
    /// probability, and the next frame unless the probabilities reach 100; branches of the last frame ignored) reaches a frame with an
    /// ExitBranch or the end without revisiting a frame, and −1 when a path can loop. An inference that predicts every such frame of
    /// Victor, Genie, Merlin, Bill and Genius and all but one frame of the synthetic character; not a documented rule.</summary>
    internal static short[] ExitSentinels(ProjectAnimation animation)
    {
        int n = animation.Frames.Count; var result = new short[n];
        bool exits = animation.Frames.Any(f => f.ExitFrame >= 0);
        if (!exits) { Array.Fill(result, (short)-1); return result; }
        // Successors in normal playback: every branch target with a nonzero probability, and the next frame unless the probabilities reach
        // 100; branches of the last frame are ignored (Genie Idle2_1 loops 18 → 0 and keeps −2).
        var next = new List<int>?[n];
        for (int i = 0; i < n; i++)
        {
            var f = animation.Frames[i]; var branches = f.Branches.Where(b => b >> 16 != 0).ToArray();
            next[i] = [];
            if (i + 1 >= n) continue;
            foreach (uint b in branches) next[i]!.Add((int)(b & 0xffff));
            if (branches.Sum(b => (int)(b >> 16)) < 100) next[i]!.Add(i + 1);
        }
        // 0 new, 1 on the search stack, 2 every path ends (a frame with ExitBranch or past the last frame), 3 a path loops or is undeterminable.
        var state = new byte[n];
        bool Ends(int v)
        {
            if (v >= n || animation.Frames[v].ExitFrame >= 0) return true;
            if (state[v] is 2 or 3) return state[v] == 2;
            if (state[v] == 1 || next[v] == null) return false;
            state[v] = 1; bool ends = true;
            foreach (int w in next[v]!) if (!Ends(w)) { ends = false; break; }
            state[v] = (byte)(ends ? 2 : 3); return ends;
        }
        for (int i = 0; i < n; i++) result[i] = (short)(Ends(i) ? -2 : -1);
        return result;
    }

    static bool IsEmptyRegion(ReadOnlySpan<byte> suffix) => suffix.Length == 8 && BinaryPrimitives.ReadUInt64LittleEndian(suffix) == 0;

    /// <summary>The Style keywords in ACE's order; bits without a keyword are reported.</summary>
    internal static string StyleText(uint style, Action<string, string, string, int> lossy)
    {
        var parts = new List<string>();
        if ((style & CharacterStyle.VoiceNone) != 0) parts.Add("AXS_VOICE_NONE");
        if ((style & CharacterStyle.VoiceTts) != 0) parts.Add("AXS_VOICE_TTS");
        if ((style & CharacterStyle.BalloonNone) != 0) parts.Add("AXS_BALLOON_NONE");
        if ((style & CharacterStyle.BalloonOn) != 0) parts.Add("AXS_BALLOON_ROUNDRECT");
        if ((style & CharacterStyle.SizeToText) != 0) parts.Add("AXS_BALLOON_SIZETOTEXT");
        if ((style & CharacterStyle.NoAutoHide) != 0) parts.Add("AXS_BALLOON_NOAUTOHIDE");
        if ((style & CharacterStyle.NoAutoPace) != 0) parts.Add("AXS_BALLOON_NOAUTOPACE");
        if ((style & CharacterStyle.SystemCharacter) != 0) parts.Add("AXS_SYSTEM_CHAR");
        uint unknown = CharacterStyle.UnknownBits(style);
        if (unknown != 0) lossy("style-unknown-bits", "Style bits without an ACD keyword are not exported.", $"0x{unknown:X8}", 1);
        int voice = ((style & CharacterStyle.VoiceNone) != 0 ? 1 : 0) + ((style & CharacterStyle.VoiceTts) != 0 ? 1 : 0);
        int balloon = ((style & CharacterStyle.BalloonNone) != 0 ? 1 : 0) + ((style & CharacterStyle.BalloonOn) != 0 ? 1 : 0);
        if (voice != 1 || balloon != 1) lossy("style-pairs", "The Style does not set exactly one voice and one balloon bit; ACE derives the pairs from the keywords it reads.", $"0x{style:X8}", 1);
        return string.Join(" | ", parts);
    }

    /// <summary>The ANSI code page ACE decodes a <c>DefineInfo</c> block with: the code page of its LANGID (observed: 0x0405 → 1250,
    /// 0x0411 → 932, 0x0419 → 1251). 0 when the language has no ANSI code page (Unicode-only languages).</summary>
    public static int CodePage(ushort language)
    {
        try { return CultureInfo.GetCultureInfo(language).TextInfo.ANSICodePage; }
        catch (CultureNotFoundException) { return 0; }
    }

    /// <summary>Line writer for the ACD text: ANSI code pages (Windows-1252 unless a DefineInfo block names another), CRLF.</summary>
    sealed class AcdTextWriter(Action<string, string, string, int> lossy)
    {
        public const int DefaultCodePage = 1252;
        readonly MemoryStream bytes = new();
        static readonly Dictionary<int, Encoding> encodings = [];
        internal static Encoding Encoding(int codePage)
        {
            lock (encodings)
            {
                if (!encodings.TryGetValue(codePage, out var e))
                    encodings[codePage] = e = CodePagesEncodingProvider.Instance.GetEncoding(codePage, new EncoderReplacementFallback("?"), new DecoderReplacementFallback("?"))
                        ?? System.Text.Encoding.GetEncoding(codePage, new EncoderReplacementFallback("?"), new DecoderReplacementFallback("?"));
                return e;
            }
        }
        public void Line(string text = "", int codePage = DefaultCodePage)
        {
            bytes.Write(Encoding(codePage).GetBytes(text));
            bytes.WriteByte(13); bytes.WriteByte(10);
        }
        /// <summary>The blank line, separator and blank line that follow every top-level block.</summary>
        public void Block() { Line(); Line(Separator); Line(); }
        /// <summary>A double-quoted value. ACE has no escape for a double quote inside a value ("The value must be enclosed in double
        /// quotes" for <c>"</c>, <c>""</c> and <c>\"</c>), a line cannot hold CR/LF, and the text must fit the code page; such characters are
        /// written as '?' and reported.</summary>
        public string Quote(string value, string where, int codePage = DefaultCodePage)
        {
            var encoding = Encoding(codePage); var clean = new StringBuilder(value.Length + 2).Append('"');
            bool replaced = false;
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool ok = c != '"' && (c >= 32 || c == '\t') && !char.IsSurrogate(c) && encoding.GetString(encoding.GetBytes(c.ToString())) == c.ToString();
                if (ok) clean.Append(c); else { clean.Append('?'); replaced = true; }
            }
            if (replaced) lossy("text-unrepresentable", "Text with a double quote, a control character (other than tab) or a character outside the ANSI code page of its block is not representable in ACD; such characters are written as '?'.", where, 1);
            return clean.Append('"').ToString();
        }
        public byte[] ToArray() => bytes.ToArray();
    }
}

/// <summary>Uncompressed bottom-up 8-bit BMP files, laid out like the BMPs of the corpus ACD files.</summary>
internal static class Bmp
{
    /// <param name="indices">Padded bottom-up rows (the ACS/project index layout, stride = (width + 3) &amp; ~3).</param>
    public static byte[] Indexed(int width, int height, byte[] indices, uint[] palette256)
    {
        int stride = (width + 3) & ~3; int size = stride * height;
        if (indices.Length != size) throw new AcsFormatException("acd-image", "Indexed image length does not match its dimensions.");
        var b = new byte[54 + 1024 + size]; var s = b.AsSpan();
        b[0] = (byte)'B'; b[1] = (byte)'M'; BinaryPrimitives.WriteInt32LittleEndian(s[2..], b.Length); BinaryPrimitives.WriteInt32LittleEndian(s[10..], 54 + 1024);
        BinaryPrimitives.WriteInt32LittleEndian(s[14..], 40); BinaryPrimitives.WriteInt32LittleEndian(s[18..], width); BinaryPrimitives.WriteInt32LittleEndian(s[22..], height);
        BinaryPrimitives.WriteUInt16LittleEndian(s[26..], 1); BinaryPrimitives.WriteUInt16LittleEndian(s[28..], 8); BinaryPrimitives.WriteInt32LittleEndian(s[34..], size);
        for (int i = 0; i < 256; i++) BinaryPrimitives.WriteUInt32LittleEndian(s[(54 + i * 4)..], palette256[i]);
        indices.CopyTo(b, 54 + 1024); return b;
    }
}

/// <summary>Converts the ACS icon block (u8 presence, u32-sized mask DIB, u32-sized color DIB) to a single-image .ico file.</summary>
internal static class Ico
{
    public static byte[]? FromIconBlock(byte[] block)
    {
        try
        {
            if (block.Length < 9 || block[0] != 1) return null;
            int at = 1; uint maskSize = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(at)); at += 4;
            if (maskSize > block.Length - at) return null;
            var mask = block.AsSpan(at, (int)maskSize); at += (int)maskSize;
            uint colorSize = BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(at)); at += 4;
            if (colorSize != block.Length - at) return null;
            var color = block.AsSpan(at, (int)colorSize);
            if (!Dib(mask, out int mw, out int mh, out int mbits, out int mcolors) || !Dib(color, out int w, out int h, out int bits, out int colors)) return null;
            if (mbits != 1 || mw != w || mh != h || w > 256 || h > 256) return null;
            // The mask palette must be black/white so that its bits are the AND mask unchanged.
            if (BinaryPrimitives.ReadUInt32LittleEndian(mask[40..]) != 0 || (BinaryPrimitives.ReadUInt32LittleEndian(mask[44..]) & 0xFFFFFF) != 0xFFFFFF) return null;
            var maskBits = mask[(40 + mcolors * 4)..]; var header = color[..40].ToArray(); var colorRest = color[40..];
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), h * 2);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(20), colorRest.Length - colors * 4 + maskBits.Length);
            int image = header.Length + colorRest.Length + maskBits.Length;
            var ico = new byte[6 + 16 + image]; var s = ico.AsSpan();
            BinaryPrimitives.WriteUInt16LittleEndian(s[2..], 1); BinaryPrimitives.WriteUInt16LittleEndian(s[4..], 1);
            ico[6] = (byte)(w == 256 ? 0 : w); ico[7] = (byte)(h == 256 ? 0 : h); ico[8] = (byte)(bits < 8 ? colors : 0);
            BinaryPrimitives.WriteUInt16LittleEndian(s[10..], 1); BinaryPrimitives.WriteUInt16LittleEndian(s[12..], (ushort)bits);
            BinaryPrimitives.WriteInt32LittleEndian(s[14..], image); BinaryPrimitives.WriteInt32LittleEndian(s[18..], 22);
            header.CopyTo(ico, 22); colorRest.CopyTo(s[(22 + 40)..]); maskBits.CopyTo(s[(22 + 40 + colorRest.Length)..]);
            return ico;
        }
        catch (ArgumentOutOfRangeException) { return null; }
    }
    static bool Dib(ReadOnlySpan<byte> b, out int width, out int height, out int bits, out int colors)
    {
        width = height = bits = colors = 0;
        if (b.Length < 40 || BinaryPrimitives.ReadUInt32LittleEndian(b) != 40 || BinaryPrimitives.ReadUInt32LittleEndian(b[16..]) != 0) return false;
        width = BinaryPrimitives.ReadInt32LittleEndian(b[4..]); height = BinaryPrimitives.ReadInt32LittleEndian(b[8..]); bits = BinaryPrimitives.ReadUInt16LittleEndian(b[14..]);
        uint used = BinaryPrimitives.ReadUInt32LittleEndian(b[32..]); colors = used != 0 ? (int)used : bits <= 8 ? 1 << bits : 0;
        long image = ((width * (long)bits + 31) / 32) * 4 * height;
        return width > 0 && height > 0 && b.Length == 40 + colors * 4 + image;
    }
}

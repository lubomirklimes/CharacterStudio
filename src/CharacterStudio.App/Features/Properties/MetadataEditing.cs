using System.Globalization;
using System.Windows.Media;
using CharacterRuntime.Acs;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>A choice of the TTS gender picker. Values outside 0–2 are listed as they are (never corrected).</summary>
public sealed record GenderChoice(ushort Value, string Label);

// Phases 5A–5C: Character Style, Text-to-Speech and Speech Balloon sections of the Properties tab. Original ACS files show the same values
// read-only; projects edit them through ProjectDocument (one Undo step per change). Text fields apply on Enter or when the section loses
// focus, Esc reverts (the convention of the character name editor); check boxes apply immediately.
public sealed partial class MainWindowViewModel
{
    string ttsEngineDraft = "", ttsModeDraft = "", ttsSpeedDraft = "", ttsPitchDraft = "", ttsLanguageDraft = "", ttsAgeDraft = "", ttsStyleDraft = "";
    string balloonLinesDraft = "", balloonCharsDraft = "", balloonForeDraft = "", balloonBackDraft = "", balloonBorderDraft = "", balloonFontDraft = "", balloonHeightDraft = "";
    ushort ttsGenderDraft; bool balloonBoldDraft;
    string metadataStatus = "", metadataError = "";

    /// <summary>Style, TTS and balloon of the open character (project: editable model; ACS: read-only reader blocks).</summary>
    public CharacterMetadataView? MetadataView => document?.Project is { } p ? p.CharacterMetadata : document?.Acs is { } acs ? CharacterMetadataView.From(acs.Character)
        : document?.Legacy is { } legacy ? CharacterMetadataView.From(legacy.Character) : null; // ACS 1.5: the stored Style and the converted (ACS 2.1-layout) blocks, read-only
    public bool CanEditMetadata => CanEditCharacterWide;
    public bool CanEditTts => CanEditMetadata && MetadataView is { Tts: { State: MetadataBlockState.Active, Value: not null } } v && v.TtsEnabled;
    public bool CanEditTtsVoice => CanEditTts && MetadataView?.Tts.Value?.Voice != null;
    public bool CanEditBalloon => CanEditMetadata && MetadataView is { Balloon: { State: MetadataBlockState.Active, Value: not null } } v && v.BalloonEnabled;
    /// <summary>Bold is offered only for the two weights of the corpus (400/700); other weights are shown as they are.</summary>
    public bool CanEditBalloonBold => CanEditBalloon && MetadataView?.Balloon.Value?.FontWeight is 400 or 700;
    public string MetadataStatus { get => metadataStatus; private set => Set(ref metadataStatus, value); }
    /// <summary>The last validation error of a metadata edit; also shown in the section where it happened.</summary>
    public string MetadataError { get => metadataError; private set { if (Set(ref metadataError, value)) { Changed(nameof(StyleErrorText)); Changed(nameof(TtsErrorText)); Changed(nameof(BalloonErrorText)); } } }
    string errorArea = "";
    public string StyleErrorText => errorArea == "style" ? metadataError : "";
    public string TtsErrorText => errorArea == "tts" ? metadataError : "";
    public string BalloonErrorText => errorArea == "balloon" ? metadataError : "";
    void Area(string area) { if (errorArea == area) return; errorArea = area; Changed(nameof(StyleErrorText)); Changed(nameof(TtsErrorText)); Changed(nameof(BalloonErrorText)); }

    // ---- Character Style ----
    public string StyleText => MetadataView is { } v ? $"0x{v.Style:X8}" : "";
    public bool StyleTts { get => MetadataView?.TtsEnabled ?? false; set => ApplyStyle(p => p.SetTtsEnabled(history!, value), value ? "Text-to-speech enabled." : "Text-to-speech disabled; its configuration is kept in the project.", nameof(StyleTts)); }
    public bool StyleBalloon { get => MetadataView?.BalloonEnabled ?? false; set => ApplyStyle(p => p.SetBalloonEnabled(history!, value), value ? "Word balloon enabled." : "Word balloon disabled; its configuration is kept in the project.", nameof(StyleBalloon)); }
    public bool StyleSizeToText { get => (MetadataView?.Style & CharacterStyle.SizeToText) != 0; set => ApplyStyle(p => p.SetStyleFlag(history!, CharacterStyle.SizeToText, value), "Balloon size-to-text " + (value ? "set." : "cleared."), nameof(StyleSizeToText)); }
    public bool StyleSystemCharacter { get => (MetadataView?.Style & CharacterStyle.SystemCharacter) != 0; set => ApplyStyle(p => p.SetStyleFlag(history!, CharacterStyle.SystemCharacter, value), "System character " + (value ? "set." : "cleared."), nameof(StyleSystemCharacter)); }
    /// <summary>Phase 7D F5: shown only when the project's Style has no balloon bit (Microsoft Agent 6.1 refuses it and Compile ACS refuses
    /// it). Never applied automatically.</summary>
    public bool ShowRepairStyle => document?.Project?.CanRepairStyle == true;
    /// <summary>What Repair Style will do, in words.</summary>
    public string RepairStyleText => document?.Project is { } p && p.CanRepairStyle
        ? $"Microsoft Agent 6.1 refuses this Style. Repair Style sets only the missing \"off\" bits: 0x{p.Model.Metadata.Style:X8} → 0x{HeaderConventions.RepairStyle(p.Model.Metadata.Style):X8} (balloon off{((p.Model.Metadata.Style & (CharacterStyle.VoiceNone | CharacterStyle.VoiceTts)) == 0 ? ", text-to-speech off" : "")}). Other bits and blocks are kept; Undo reverts it."
        : "";
    /// <summary>The explicit Style repair (<see cref="ProjectDocument.RepairStyle"/>), one Undo step.</summary>
    public RelayCommand RepairStyleCommand { get; private set; } = null!;
    /// <summary>Applies the documented Style repair as one Undo step. Returns false when nothing changed.</summary>
    public bool RepairStyle()
    {
        if (!ShowRepairStyle) return false;
        string before = StyleText;
        ApplyStyle(p => p.RepairStyle(history!), "Style repaired: the missing balloon and text-to-speech \"off\" bits were set.", nameof(StyleText));
        return StyleText != before;
    }
    /// <summary>Flags that are shown but not edited: names known only from Double Agent, and bits without any known name.</summary>
    public string StyleOtherFlags
    {
        get
        {
            if (MetadataView is not { } v) return "";
            var parts = new List<string>();
            if ((v.Style & CharacterStyle.NoAutoHide) != 0) parts.Add("No auto-hide (0x20000)");
            if ((v.Style & CharacterStyle.NoAutoPace) != 0) parts.Add("No auto-pace (0x40000)");
            if (CharacterStyle.UnknownBits(v.Style) is var u and not 0) parts.Add($"unknown 0x{u:X8}");
            return parts.Count == 0 ? "None" : string.Join(" · ", parts);
        }
    }
    /// <summary>Consistency and corpus findings of the metadata (validation feedback; nothing is corrected).</summary>
    public string MetadataFindingsText
    {
        get
        {
            if (MetadataView is not { } v) return "";
            var lines = v.Findings().Select(f => (f.Severity == DiagnosticSeverity.Error ? "Error: " : "") + f.Message).ToList();
            // ACS 1.5 has no header word: the convention check applies to ACS 2.x only.
            if (document?.Legacy == null && HeaderConventions.Deviations(v.Style, v.HeaderWord) is { Count: > 0 } d) lines.Insert(0, "Outside the examined conventions: " + string.Join("; ", d) + ".");
            return string.Join("\n", lines);
        }
    }
    public bool HasMetadataFindings => MetadataFindingsText.Length > 0;

    void ApplyStyle(Func<ProjectDocument, bool> edit, string status, string property)
    {
        if (!CanEditMetadata || document?.Project is not { } p) { Changed(property); return; }
        Area("style");
        try
        {
            if (edit(p)) { MetadataError = ""; AfterMetadataEdit(status); }
            else Changed(property);
        }
        catch (Exception ex) when (IsExpected(ex) || ex is InvalidOperationException) { MetadataError = ex.Message; RefreshMetadata(); }
    }

    // ---- Text-to-Speech ----
    public string TtsStateText => MetadataView is not { } v ? "" : StateText(v.Tts, v.TtsEnabled);
    public string TtsEngineDraft { get => ttsEngineDraft; set => Set(ref ttsEngineDraft, value); }
    public string TtsModeDraft { get => ttsModeDraft; set => Set(ref ttsModeDraft, value); }
    public string TtsSpeedDraft { get => ttsSpeedDraft; set => Set(ref ttsSpeedDraft, value); }
    public string TtsPitchDraft { get => ttsPitchDraft; set => Set(ref ttsPitchDraft, value); }
    public string TtsLanguageDraft { get => ttsLanguageDraft; set { if (Set(ref ttsLanguageDraft, value)) Changed(nameof(TtsLanguageName)); } }
    public string TtsLanguageName => TryLanguage(ttsLanguageDraft, out ushort id) ? LanguageLabel(id) : "";
    public string TtsAgeDraft { get => ttsAgeDraft; set => Set(ref ttsAgeDraft, value); }
    public string TtsStyleDraft { get => ttsStyleDraft; set => Set(ref ttsStyleDraft, value); }
    public string[] TtsStyleSuggestions { get; } = ["Business", "Casual", "Normal"];
    public GenderChoice[] TtsGenderChoices
    {
        get
        {
            var list = new List<GenderChoice> { new(0, "Neutral (0)"), new(1, "Female (1)"), new(2, "Male (2)") };
            if (MetadataView?.Tts.Value?.Voice is { Gender: > 2 } v) list.Add(new(v.Gender, $"Value {v.Gender} (unknown)"));
            return list.ToArray();
        }
    }
    /// <summary>The gender applies immediately (a picker, not a text field).</summary>
    public ushort TtsGender
    {
        get => ttsGenderDraft;
        set { if (ttsGenderDraft == value) return; ttsGenderDraft = value; Changed(); CommitTts(); }
    }
    public string TtsLanguageText => MetadataView?.Tts.Value?.Voice?.LanguageText is { } t ? (t.Length == 0 ? "(empty)" : $"\"{t}\"") : "—";

    /// <summary>Applies the TTS drafts as one Undo step. Invalid drafts keep their error and change nothing.</summary>
    public bool CommitTts()
    {
        if (!CanEditTts || MetadataView?.Tts.Value is not { } current) return false;
        Area("tts");
        if (!Guid.TryParse(ttsEngineDraft.Trim(), out var engine)) return Fail("Enter the engine ID as a GUID such as {CA141FD0-AC7F-11D1-97A3-0060082730FF}.");
        if (!Guid.TryParse(ttsModeDraft.Trim(), out var mode)) return Fail("Enter the mode ID as a GUID.");
        if (!int.TryParse(ttsSpeedDraft.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int speed)) return Fail("Speed is a whole number (−1 = engine default).");
        if (!short.TryParse(ttsPitchDraft.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out short pitch)) return Fail("Pitch is a whole number from −32768 to 32767 (−1 = engine default).");
        var voice = current.Voice;
        if (voice != null)
        {
            if (!TryLanguage(ttsLanguageDraft, out ushort language)) return Fail("Enter the voice language as a LANGID (1033 or 0x0409) or a culture name (en-US).");
            if (!ushort.TryParse(ttsAgeDraft.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort age)) return Fail("Age is a whole number from 0 to 65535.");
            voice = voice with { Language = language, Gender = ttsGenderDraft, Age = age, Style = ttsStyleDraft };
        }
        return ApplyBlock(p => p.SetTts(history!, current with { Engine = engine, Mode = mode, Speed = speed, Pitch = pitch, Voice = voice }), "Text-to-speech settings applied.");
    }

    // ---- Speech balloon ----
    public string BalloonStateText => MetadataView is not { } v ? "" : StateText(v.Balloon, v.BalloonEnabled);
    public string BalloonLinesDraft { get => balloonLinesDraft; set => Set(ref balloonLinesDraft, value); }
    public string BalloonCharsDraft { get => balloonCharsDraft; set => Set(ref balloonCharsDraft, value); }
    public string BalloonForeDraft { get => balloonForeDraft; set => Set(ref balloonForeDraft, value); }
    public string BalloonBackDraft { get => balloonBackDraft; set => Set(ref balloonBackDraft, value); }
    public string BalloonBorderDraft { get => balloonBorderDraft; set => Set(ref balloonBorderDraft, value); }
    public string BalloonFontDraft { get => balloonFontDraft; set => Set(ref balloonFontDraft, value); }
    public string BalloonHeightDraft { get => balloonHeightDraft; set => Set(ref balloonHeightDraft, value); }
    public bool BalloonBold
    {
        get => balloonBoldDraft;
        set { if (balloonBoldDraft == value) return; balloonBoldDraft = value; Changed(); CommitBalloon(); }
    }
    public string BalloonWeightText => MetadataView?.Balloon.Value is { } b ? $"{b.FontWeight}{(b.FontWeight is 400 ? " (normal)" : b.FontWeight is 700 ? " (bold)" : "")}" : "—";

    /// <summary>Applies the balloon drafts as one Undo step. Invalid drafts keep their error and change nothing.</summary>
    public bool CommitBalloon()
    {
        if (!CanEditBalloon || MetadataView?.Balloon.Value is not { } current) return false;
        Area("balloon");
        if (!byte.TryParse(balloonLinesDraft.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte lines)) return Fail("Lines is a whole number from 0 to 255.");
        if (!byte.TryParse(balloonCharsDraft.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out byte chars)) return Fail("Characters per line is a whole number from 0 to 255.");
        if (!TryBalloonColor(balloonForeDraft, current.ForeColor, out uint fore)) return Fail("Enter the text color as #RRGGBB.");
        if (!TryBalloonColor(balloonBackDraft, current.BackColor, out uint back)) return Fail("Enter the background color as #RRGGBB.");
        if (!TryBalloonColor(balloonBorderDraft, current.BorderColor, out uint border)) return Fail("Enter the border color as #RRGGBB.");
        if (!int.TryParse(balloonHeightDraft.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int height)) return Fail("Font height is a whole number (negative = character height in pixels, as stored).");
        ushort weight = CanEditBalloonBold ? (ushort)(balloonBoldDraft ? 700 : 400) : current.FontWeight;
        return ApplyBlock(p => p.SetBalloon(history!, current with { Lines = lines, CharsPerLine = chars, ForeColor = fore, BackColor = back, BorderColor = border,
            FontName = balloonFontDraft.Trim(), FontHeight = height, FontWeight = weight }), "Word balloon settings applied.");
    }
    /// <summary>#RRGGBB into a COLORREF, keeping the stored reserved high byte (preserved, never interpreted).</summary>
    static bool TryBalloonColor(string text, uint current, out uint color)
    {
        color = 0; string t = text.Trim().TrimStart('#');
        if (t.Length != 6 || !uint.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb)) return false;
        color = CharacterMetadataCodec.ColorRef((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, current); return true;
    }

    // ---- Balloon preview (an editor representation of the configured values, not Microsoft Agent's renderer) ----
    BalloonMetadata? PreviewBalloon => MetadataView?.Balloon.Value;
    public bool HasBalloonPreview => PreviewBalloon != null;
    public Brush BalloonPreviewBack => Swatch(PreviewBalloon?.BackColor ?? 0xFFFFFF);
    public Brush BalloonPreviewFore => Swatch(PreviewBalloon?.ForeColor ?? 0);
    public Brush BalloonPreviewBorder => Swatch(PreviewBalloon?.BorderColor ?? 0);
    public FontFamily BalloonPreviewFont => new(PreviewBalloon is { FontName.Length: > 0 } b ? b.FontName : "Segoe UI");
    /// <summary>Negative LOGFONT heights are the character (em) height in pixels, which is a WPF font size at 96 dpi; a positive height is the
    /// cell height, approximated here as 80 % of it.</summary>
    public double BalloonPreviewSize => PreviewBalloon is { FontHeight: var h and not 0 } ? Math.Clamp(h < 0 ? -h : h * 0.8, 4, 72) : 13;
    public System.Windows.FontWeight BalloonPreviewWeight => System.Windows.FontWeight.FromOpenTypeWeight(Math.Clamp((int)(PreviewBalloon?.FontWeight ?? 400), 1, 999));
    /// <summary>Sample text wrapped at the configured characters per line and cut to the configured number of lines.</summary>
    public string BalloonPreviewText
    {
        get
        {
            if (PreviewBalloon is not { } b) return "";
            const string sample = "Hello! I am your character. This balloon shows how speech text is laid out with these settings.";
            int width = Math.Max(1, (int)b.CharsPerLine), max = Math.Max(1, (int)b.Lines);
            var lines = new List<string>(); string line = "";
            foreach (string word in sample.Split(' '))
            {
                string next = line.Length == 0 ? word : line + " " + word;
                if (next.Length <= width) { line = next; continue; }
                if (line.Length > 0) lines.Add(line);
                line = word.Length > width ? word[..width] : word;
            }
            if (line.Length > 0) lines.Add(line);
            if (lines.Count > max) { lines = lines.Take(max).ToList(); lines[^1] = lines[^1].Length >= width ? lines[^1][..Math.Max(0, width - 1)] + "…" : lines[^1] + "…"; }
            return string.Join("\n", lines);
        }
    }
    static Brush Swatch(uint colorRef) { var (r, g, b) = CharacterMetadataCodec.Rgb(colorRef); var brush = new SolidColorBrush(Color.FromRgb(r, g, b)); brush.Freeze(); return brush; }

    // ---- Advanced ACS metadata (read-only facts of preserved, uninterpreted fields) ----
    public string MetadataAdvancedText
    {
        get
        {
            if (MetadataView is not { } v) return "";
            string Block<T>(string name, MetadataBlock<T> b) where T : class => b.State switch
            {
                MetadataBlockState.Absent => $"{name} block: none",
                _ => $"{name} block: {b.Length} bytes · {(b.State == MetadataBlockState.Disabled ? "disabled, kept in the project, not compiled" : "compiled")} · {(b.IsAuthored ? "written by CharacterStudio" : "imported bytes")}",
            };
            var lines = new List<string> { $"Header word after Style: {v.HeaderWord} (2 in every examined character; meaning unknown)", Block("TTS", v.Tts), Block("Balloon", v.Balloon) };
            if (v.Tts.Value?.Voice is { } voice) lines.Add($"TTS text field after the language: {(voice.LanguageText.Length == 0 ? "(empty)" : "\"" + voice.LanguageText + "\"")} (meaning unknown, kept)");
            if (v.Tts.Value is { Voice: null }) lines.Add("TTS block without the optional language/gender/age/style part (flag 0)");
            if (v.Balloon.Value is { } b) lines.Add($"Balloon words after the weight: {b.UnknownWord1}, {b.UnknownWord2} (meaning unknown, kept)");
            return string.Join("\n", lines);
        }
    }

    static string StateText<T>(MetadataBlock<T> block, bool enabled) where T : class => (enabled, block.State) switch
    {
        (true, MetadataBlockState.Active) when block.Value == null => "Enabled · block cannot be read; kept unchanged",
        (true, MetadataBlockState.Active) => "Enabled",
        (true, _) => "Enabled in Style, but the block is missing",
        (false, MetadataBlockState.Disabled) => "Disabled · configuration kept in the project (not compiled)",
        (false, MetadataBlockState.Active) => "Disabled in Style, but a block is present",
        _ => "Disabled · not configured",
    };
    static bool TryLanguage(string text, out ushort id)
    {
        id = 0; string t = text.Trim();
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return ushort.TryParse(t[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out id);
        if (ushort.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out id)) return true;
        try { var c = CultureInfo.GetCultureInfo(t); if (c.LCID is > 0 and <= ushort.MaxValue && c.LCID != 0x1000) { id = (ushort)c.LCID; return true; } }
        catch (CultureNotFoundException) { }
        return false;
    }
    bool Fail(string message) { MetadataError = message; return false; }
    bool ApplyBlock(Func<ProjectDocument, bool> edit, string status)
    {
        if (document?.Project is not { } p) return false;
        try
        {
            if (!edit(p)) { MetadataError = ""; return false; }
            MetadataError = ""; AfterMetadataEdit(status); return true;
        }
        catch (Exception ex) when (IsExpected(ex) || ex is InvalidOperationException) { MetadataError = ex.Message; return false; }
    }
    void AfterMetadataEdit(string status)
    {
        IsDirty = history!.IsDirty; document!.RefreshCharacter(); Changed(nameof(LoadedCharacter));
        UndoCommand.Refresh(); RedoCommand.Refresh(); MetadataStatus = status; EditStatus = status;
    }

    /// <summary>Shows the stored values again (Esc, opening, Undo/Redo, after an edit).</summary>
    public void RevertMetadataDrafts()
    {
        var v = MetadataView; var t = v?.Tts.Value; var b = v?.Balloon.Value;
        ttsEngineDraft = t?.Engine.ToString("B").ToUpperInvariant() ?? ""; ttsModeDraft = t?.Mode.ToString("B").ToUpperInvariant() ?? "";
        ttsSpeedDraft = t?.Speed.ToString(CultureInfo.InvariantCulture) ?? ""; ttsPitchDraft = t?.Pitch.ToString(CultureInfo.InvariantCulture) ?? "";
        ttsLanguageDraft = t?.Voice is { } voice ? $"0x{voice.Language:X4}" : ""; ttsAgeDraft = t?.Voice?.Age.ToString(CultureInfo.InvariantCulture) ?? "";
        ttsStyleDraft = t?.Voice?.Style ?? ""; ttsGenderDraft = t?.Voice?.Gender ?? 0;
        balloonLinesDraft = b?.Lines.ToString(CultureInfo.InvariantCulture) ?? ""; balloonCharsDraft = b?.CharsPerLine.ToString(CultureInfo.InvariantCulture) ?? "";
        balloonForeDraft = b == null ? "" : CharacterMetadataCodec.ColorText(b.ForeColor); balloonBackDraft = b == null ? "" : CharacterMetadataCodec.ColorText(b.BackColor);
        balloonBorderDraft = b == null ? "" : CharacterMetadataCodec.ColorText(b.BorderColor); balloonFontDraft = b?.FontName ?? "";
        balloonHeightDraft = b?.FontHeight.ToString(CultureInfo.InvariantCulture) ?? ""; balloonBoldDraft = b?.FontWeight == 700;
        MetadataError = "";
        RefreshMetadata();
    }
    void RefreshMetadata()
    {
        foreach (string name in new[] { nameof(MetadataView), nameof(CanEditMetadata), nameof(CanEditTts), nameof(CanEditTtsVoice), nameof(CanEditBalloon), nameof(CanEditBalloonBold),
            nameof(StyleText), nameof(StyleTts), nameof(StyleBalloon), nameof(StyleSizeToText), nameof(StyleSystemCharacter), nameof(StyleOtherFlags), nameof(ShowRepairStyle), nameof(RepairStyleText), nameof(MetadataFindingsText), nameof(HasMetadataFindings),
            nameof(TtsStateText), nameof(TtsEngineDraft), nameof(TtsModeDraft), nameof(TtsSpeedDraft), nameof(TtsPitchDraft), nameof(TtsLanguageDraft), nameof(TtsLanguageName), nameof(TtsAgeDraft),
            nameof(TtsStyleDraft), nameof(TtsGenderChoices), nameof(TtsGender), nameof(TtsLanguageText),
            nameof(BalloonStateText), nameof(BalloonLinesDraft), nameof(BalloonCharsDraft), nameof(BalloonForeDraft), nameof(BalloonBackDraft), nameof(BalloonBorderDraft), nameof(BalloonFontDraft),
            nameof(BalloonHeightDraft), nameof(BalloonBold), nameof(BalloonWeightText), nameof(HasBalloonPreview), nameof(BalloonPreviewBack), nameof(BalloonPreviewFore), nameof(BalloonPreviewBorder),
            nameof(BalloonPreviewFont), nameof(BalloonPreviewSize), nameof(BalloonPreviewWeight), nameof(BalloonPreviewText), nameof(MetadataAdvancedText) })
            Changed(name);
        RepairStyleCommand?.Refresh();
    }

    void InitializeMetadataEditing()
    {
        RepairStyleCommand = new(() => RepairStyle(), () => CanEditMetadata && ShowRepairStyle);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LoadedCharacter) or nameof(IsProject)) RevertMetadataDrafts();
            else if (e.PropertyName is nameof(IsFileBusy) or nameof(IsPreviewPlaying) or nameof(IsDirty) or nameof(HasPendingEdits)) { Changed(nameof(CanEditMetadata)); Changed(nameof(CanEditTts)); Changed(nameof(CanEditTtsVoice)); Changed(nameof(CanEditBalloon)); Changed(nameof(CanEditBalloonBold)); RepairStyleCommand?.Refresh(); }
        };
    }
}

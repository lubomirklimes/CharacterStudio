using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace CharacterStudio.Tests;

/// <summary>
/// A minimal, strict reader of the ACD text that exists only to verify the exporter (phase 6C). It is written from the corpus ACD files
/// (Victor, the panda files) and the probe results of ACE 2.00.0.2124, not from the exporter: every line must be CRLF terminated, indented
/// with exactly one tab per nesting level, and be a known keyword of its block; blocks must be closed in order. It is not an importer.
/// </summary>
internal sealed class AcdTestParser
{
    internal sealed record Info(ushort Language, string? Name, string? Description, string? ExtraData);
    internal sealed record Mouth(string Type, string File, int X, int Y, int Replace);
    internal sealed record Image(string File, int X, int Y);
    internal sealed record Frame(int Duration, string? Sound, int? Exit, List<(int To, int Probability)> Branches, List<Mouth> Mouths, List<Image> Images);
    internal sealed record Animation(string Name, int? TransitionType, string? Return, List<Frame> Frames);
    internal sealed record State(string Name, List<string> Animations);
    internal sealed class Definition
    {
        public List<Info> Infos { get; } = [];
        public Dictionary<string, string> Character { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string>? Balloon { get; set; }
        public List<Animation> Animations { get; } = [];
        public List<State> States { get; } = [];
        public string Version { get; set; } = "";
    }

    static readonly HashSet<string> CharacterKeys = ["GUID", "Icon", "Width", "Height", "Transparency", "DefaultFrameDuration", "Style", "TTSEngineID", "TTSModeID", "TTSSpeed", "TTSPitch", "TTSLangID", "TTSLangDialect", "TTSGender", "TTSAge", "TTSStyle", "ColorTable"];
    static readonly HashSet<string> BalloonKeys = ["NumLines", "CharsPerLine", "FontName", "FontHeight", "FontStyle", "ForeColor", "BackColor", "BorderColor"];
    static readonly string[] MouthTypes = ["Closed", "OpenWide1", "OpenWide2", "OpenWide3", "OpenWide4", "OpenMedium", "OpenNarrow"];

    readonly byte[][] lines; int at;
    AcdTestParser(byte[][] lines) { this.lines = lines; }

    public static Definition Parse(byte[] text)
    {
        var split = new List<byte[]>(); int start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == 10) throw Fail(split.Count, "LF without CR");
            if (text[i] == 13) { if (i + 1 >= text.Length || text[i + 1] != 10) throw Fail(split.Count, "CR without LF"); split.Add(text[start..i]); start = i + 2; i++; }
        }
        if (start != text.Length) throw Fail(split.Count, "Last line is not CRLF terminated");
        return new AcdTestParser([.. split]).Run();
    }
    static FormatException Fail(int line, string message) => new($"ACD line {line + 1}: {message}");
    static string Ansi(byte[] bytes, int codePage) => CodePagesEncodingProvider.Instance.GetEncoding(codePage)!.GetString(bytes);

    (int Depth, string Text) Next(int codePage = 1252)
    {
        while (at < lines.Length)
        {
            var raw = lines[at++]; string text = Ansi(raw, codePage); if (text.Length == 0 || text.StartsWith("//", StringComparison.Ordinal)) continue;
            int depth = 0; while (depth < text.Length && text[depth] == '\t') depth++;
            if (text[depth..].StartsWith(' ') || text.EndsWith(' ') || text.EndsWith('\t')) throw Fail(at - 1, "Unexpected spaces");
            return (depth, text[depth..]);
        }
        return (-1, "");
    }
    (int Depth, string Text) Expect(int depth, int codePage = 1252)
    {
        var line = Next(codePage); if (line.Depth != depth) throw Fail(at - 1, $"Indentation {line.Depth}, expected {depth}: {line.Text}"); return line;
    }
    static (string Key, string Value) Pair(string text, int line)
    {
        int eq = text.IndexOf(" = ", StringComparison.Ordinal); if (eq <= 0) throw Fail(line, "Expected 'Key = Value': " + text);
        return (text[..eq], text[(eq + 3)..]);
    }
    static string Quoted(string value, int line)
    {
        if (value.Length < 2 || value[0] != '"' || value[^1] != '"' || value[1..^1].Contains('"')) throw Fail(line, "Expected a double-quoted value: " + value);
        return value[1..^1];
    }
    static int Int(string value, int line) => int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int v) ? v : throw Fail(line, "Expected an integer: " + value);
    static string RelativeFile(string value, int line)
    {
        string path = Quoted(value, line);
        if (path.Length == 0 || Path.IsPathRooted(path) || path.Contains(':') || path.Contains('/') || path.Split('\\').Any(p => p is "" or "." or "..")) throw Fail(line, "Unsafe path: " + path);
        return path;
    }

    Definition Run()
    {
        var d = new Definition();
        var header = lines.Take(8).Select(l => Ansi(l, 1252)).ToArray();
        if (header.Length < 8 || header[2] != "//\tMicrosoft Agent Character Description" || !header[4].StartsWith("//\tCharacter Version ", StringComparison.Ordinal)) throw Fail(0, "Missing ACD header comment");
        d.Version = header[4]["//\tCharacter Version ".Length..];
        for (var line = Next(); line.Depth >= 0; line = Next())
        {
            if (line.Depth != 0) throw Fail(at - 1, "Top-level block expected: " + line.Text);
            if (line.Text == "DefineCharacter") ParseCharacter(d);
            else if (line.Text == "DefineBalloon") { if (d.Balloon != null) throw Fail(at - 1, "Second balloon"); d.Balloon = ParseFlat(1, "EndBalloon", BalloonKeys); }
            else if (line.Text.StartsWith("DefineAnimation ", StringComparison.Ordinal)) d.Animations.Add(ParseAnimation(Quoted(line.Text["DefineAnimation ".Length..], at - 1)));
            else if (line.Text.StartsWith("DefineState ", StringComparison.Ordinal)) d.States.Add(ParseState(Quoted(line.Text["DefineState ".Length..], at - 1)));
            else throw Fail(at - 1, "Unknown block " + line.Text);
        }
        return d;
    }
    void ParseCharacter(Definition d)
    {
        while (true)
        {
            int mark = at; var line = Next();
            if (line.Depth == 0 && line.Text == "EndCharacter") return;
            if (line.Depth != 1) throw Fail(at - 1, "Character entry expected");
            if (line.Text.StartsWith("DefineInfo 0x", StringComparison.Ordinal))
            {
                ushort language = ushort.Parse(line.Text["DefineInfo 0x".Length..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                int cp = CultureInfo.GetCultureInfo(language).TextInfo.ANSICodePage; if (cp is 0 or 65001) cp = 1252;
                string? name = null, description = null, extra = null;
                while (true)
                {
                    var entry = Next(cp);
                    if (entry.Depth == 1 && entry.Text == "EndInfo") break;
                    if (entry.Depth != 2) throw Fail(at - 1, "Info entry expected");
                    var (key, value) = Pair(entry.Text, at - 1); string text = Quoted(value, at - 1);
                    switch (key) { case "Name": name = text; break; case "Description": description = text; break; case "ExtraData": extra = text; break; default: throw Fail(at - 1, "Unknown info key " + key); }
                }
                d.Infos.Add(new(language, name, description, extra)); continue;
            }
            var (k, v) = Pair(line.Text, at - 1);
            if (!CharacterKeys.Contains(k) || !d.Character.TryAdd(k, v)) throw Fail(at - 1, "Unknown or repeated character key " + k);
            _ = mark;
        }
    }
    Dictionary<string, string> ParseFlat(int depth, string end, HashSet<string> keys)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        while (true)
        {
            var line = Next();
            if (line.Depth == depth - 1 && line.Text == end) return map;
            if (line.Depth != depth) throw Fail(at - 1, "Entry expected");
            var (k, v) = Pair(line.Text, at - 1); if (!keys.Contains(k) || !map.TryAdd(k, v)) throw Fail(at - 1, "Unknown or repeated key " + k);
        }
    }
    Animation ParseAnimation(string name)
    {
        int? transition = null; string? ret = null; var frames = new List<Frame>();
        while (true)
        {
            var line = Next();
            if (line.Depth == 0 && line.Text == "EndAnimation") return new(name, transition, ret, frames);
            if (line.Depth != 1) throw Fail(at - 1, "Animation entry expected");
            if (line.Text == "DefineFrame") { frames.Add(ParseFrame()); continue; }
            if (frames.Count > 0) throw Fail(at - 1, "Animation keys must precede the frames");
            var (k, v) = Pair(line.Text, at - 1);
            if (k == "TransitionType" && transition == null && ret == null) transition = Int(v, at - 1);
            else if (k == "Return" && transition == null && ret == null) ret = Quoted(v, at - 1);
            else throw Fail(at - 1, "Unknown animation key " + k);
        }
    }
    Frame ParseFrame()
    {
        int? duration = null, exit = null; string? sound = null; var branches = new List<(int, int)>(); var mouths = new List<Mouth>(); var images = new List<Image>();
        while (true)
        {
            var line = Next();
            if (line.Depth == 1 && line.Text == "EndFrame") return new(duration ?? throw Fail(at - 1, "Frame without Duration"), sound, exit, branches, mouths, images);
            if (line.Depth != 2) throw Fail(at - 1, "Frame entry expected");
            if (line.Text == "DefineBranching")
            {
                for (var b = Expect(3); b.Text != "EndBranching" || b.Depth != 2; b = Next())
                {
                    var (k, v) = Pair(b.Text, at - 1); if (k != "BranchTo") throw Fail(at - 1, "BranchTo expected");
                    var p = Expect(3); var (pk, pv) = Pair(p.Text, at - 1); if (pk != "Probability") throw Fail(at - 1, "Probability expected");
                    branches.Add((Int(v, at - 2), Int(pv, at - 1)));
                }
                continue;
            }
            if (line.Text == "DefineMouth")
            {
                string? type = null, file = null; int x = 0, y = 0, replace = 0;
                for (var m = Expect(3); !(m.Depth == 2 && m.Text == "EndMouth"); m = Next())
                {
                    if (m.Depth != 3) throw Fail(at - 1, "Mouth entry expected");
                    var (k, v) = Pair(m.Text, at - 1);
                    switch (k)
                    {
                        case "Type": type = Array.IndexOf(MouthTypes, v) >= 0 ? v : throw Fail(at - 1, "Unknown mouth type " + v); break;
                        case "Filename": file = RelativeFile(v, at - 1); break;
                        case "OffsetX": x = Int(v, at - 1); break;
                        case "OffsetY": y = Int(v, at - 1); break;
                        case "ReplaceBaseFrame": replace = Int(v, at - 1) is 0 or 1 ? Int(v, at - 1) : throw Fail(at - 1, "ReplaceBaseFrame = 0-1"); break;
                        default: throw Fail(at - 1, "Unknown mouth key " + k);
                    }
                }
                mouths.Add(new(type ?? throw Fail(at - 1, "Mouth without Type"), file ?? throw Fail(at - 1, "Mouth without Filename"), x, y, replace)); continue;
            }
            if (line.Text == "DefineImage")
            {
                string? file = null; int x = 0, y = 0;
                for (var m = Expect(3); !(m.Depth == 2 && m.Text == "EndImage"); m = Next())
                {
                    if (m.Depth != 3) throw Fail(at - 1, "Image entry expected");
                    var (k, v) = Pair(m.Text, at - 1);
                    switch (k) { case "Filename": file = RelativeFile(v, at - 1); break; case "OffsetX": x = Int(v, at - 1); break; case "OffsetY": y = Int(v, at - 1); break; default: throw Fail(at - 1, "Unknown image key " + k); }
                }
                images.Add(new(file ?? throw Fail(at - 1, "Image without Filename"), x, y)); continue;
            }
            var (key, value) = Pair(line.Text, at - 1);
            switch (key)
            {
                case "Duration" when duration == null: duration = Int(value, at - 1); break;
                case "SoundEffect" when sound == null: sound = RelativeFile(value, at - 1); break;
                case "ExitBranch" when exit == null: exit = Int(value, at - 1); break;
                default: throw Fail(at - 1, "Unknown or repeated frame key " + key);
            }
        }
    }
    State ParseState(string name)
    {
        var list = new List<string>();
        while (true)
        {
            var line = Next();
            if (line.Depth == 0 && line.Text == "EndState") return new(name, list);
            if (line.Depth != 1) throw Fail(at - 1, "State entry expected");
            var (k, v) = Pair(line.Text, at - 1); if (k != "Animation") throw Fail(at - 1, "Animation expected"); list.Add(Quoted(v, at - 1));
        }
    }

    /// <summary>The 256 palette entries after a BITMAPINFOHEADER, ignoring bfOffBits (the corpus ColorTable.bmp has bfOffBits 54).</summary>
    internal static uint[] ReadBmpPaletteOnly(byte[] b) =>
        b.Length >= 54 + 1024 && BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(14)) == 40 && BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(28)) == 8
            ? Enumerable.Range(0, 256).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(54 + i * 4))).ToArray() : throw new FormatException("Not an 8-bit BMP");

    /// <summary>Reads an uncompressed bottom-up 8-bit BMP: (width, height, 256 palette entries, padded rows).</summary>
    internal static (int Width, int Height, uint[] Palette, byte[] Rows) ReadBmp(byte[] b)
    {
        if (b.Length < 54 + 1024 || b[0] != 'B' || b[1] != 'M') throw new FormatException("Not a BMP");
        int offset = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(10)), header = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(14));
        int w = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(18)), h = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(22));
        int bits = BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(28)), compression = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(30)), used = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(46));
        if (header != 40 || bits != 8 || compression != 0 || h <= 0 || w <= 0 || used is not (0 or 256) || BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(2)) != b.Length) throw new FormatException("Unsupported BMP");
        var palette = Enumerable.Range(0, 256).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(54 + i * 4))).ToArray();
        int size = ((w + 3) & ~3) * h; if (offset != 54 + 1024 || b.Length - offset != size) throw new FormatException("BMP pixel data size");
        return (w, h, palette, b[offset..]);
    }
}

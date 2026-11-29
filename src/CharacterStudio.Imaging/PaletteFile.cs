using System.Globalization;
using System.Text;
using System.Text.Json;
using CharacterRuntime.Acs;

namespace CharacterStudio.Imaging;

/// <summary>Palette file formats understood by <see cref="PaletteFile"/>.</summary>
public enum PaletteFileFormat { Json, Gimp, Jasc }

/// <summary>An ordered palette read from a file. Entries are 0x00RRGGBB in file order; duplicates are kept as separate entries.</summary>
/// <param name="TransparentIndex">The transparent index the file declares (JSON <c>transparent_index</c>), or null.</param>
/// <param name="DuplicateEntries">Entries whose color also appears at a lower index (kept, never merged).</param>
public sealed record PaletteFileResult(uint[] Entries, int? TransparentIndex, PaletteFileFormat Format, int DuplicateEntries, IReadOnlyList<string> Notes);

/// <summary>
/// Reads explicit character palettes without reordering, deduplicating, padding or regenerating them:
/// JSON (an object with <c>rgb_entries</c>, <c>entries</c>, <c>colors</c> or <c>palette</c> holding [r, g, b] triples or
/// "#RRGGBB" strings, optional <c>transparent_index</c>; or a bare array of the same), GIMP <c>.gpl</c> and JASC-PAL <c>.pal</c>.
/// At most 256 entries (the ACS palette size); every channel must be an integer 0..255. Errors name the offending entry or line.
/// </summary>
public static class PaletteFile
{
    public const int MaxEntries = 256;
    public const long MaxFileBytes = 1024 * 1024;

    public static PaletteFileResult Read(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("Palette file not found.", path);
        if (info.Length > MaxFileBytes) throw new FormatException("Palette files larger than 1 MiB are not supported.");
        return Parse(File.ReadAllBytes(path), Path.GetExtension(path));
    }

    /// <summary>Parses palette bytes; <paramref name="extension"/> is only a hint, the content decides the format.</summary>
    public static PaletteFileResult Parse(byte[] bytes, string? extension = null)
    {
        string text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('﻿');
        string head = text.TrimStart();
        if (head.StartsWith("GIMP Palette", StringComparison.Ordinal)) return Gimp(text);
        if (head.StartsWith("JASC-PAL", StringComparison.Ordinal)) return Jasc(text);
        if (head.StartsWith('{') || head.StartsWith('[')) return Json(text);
        throw new FormatException(extension?.ToLowerInvariant() switch
        {
            ".gpl" => "A GIMP palette must start with \"GIMP Palette\".",
            ".pal" => "Only JASC-PAL text palettes are supported (the file must start with \"JASC-PAL\"); binary RIFF palettes are not.",
            _ => "Unrecognized palette file. Use a JSON palette (rgb_entries), a GIMP .gpl or a JASC-PAL .pal file.",
        });
    }

    static PaletteFileResult Json(string text)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip, MaxDepth = 16 }); }
        catch (JsonException ex) { throw new FormatException("Invalid JSON palette: " + ex.Message, ex); }
        using (document)
        {
            var root = document.RootElement; JsonElement array; int? transparent = null; var notes = new List<string>(); string source = "array";
            if (root.ValueKind == JsonValueKind.Array) array = root;
            else if (root.ValueKind == JsonValueKind.Object)
            {
                string? key = new[] { "rgb_entries", "entries", "colors", "palette" }.FirstOrDefault(k => root.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Array);
                if (key == null) throw new FormatException("The JSON palette needs an \"rgb_entries\" (or \"entries\", \"colors\", \"palette\") array.");
                array = root.GetProperty(key); source = key;
                if (root.TryGetProperty("transparent_index", out var t) && t.ValueKind != JsonValueKind.Null)
                {
                    if (t.ValueKind != JsonValueKind.Number || !t.TryGetInt32(out int value)) throw new FormatException("\"transparent_index\" must be a whole number.");
                    transparent = value;
                }
            }
            else throw new FormatException("A JSON palette must be an object or an array.");
            var entries = new List<uint>();
            int n = 0;
            foreach (var item in array.EnumerateArray())
            {
                if (++n > MaxEntries) throw new FormatException($"The palette has more than {MaxEntries} entries; ACS palettes hold at most {MaxEntries}.");
                entries.Add(item.ValueKind switch
                {
                    JsonValueKind.Array => Triple(item, n - 1),
                    JsonValueKind.String => Hex(item.GetString()!, $"entry {n - 1}"),
                    _ => throw new FormatException($"Palette entry {n - 1} must be [r, g, b] or \"#RRGGBB\"."),
                });
            }
            notes.Add($"JSON \"{source}\"");
            return Finish(entries, transparent, PaletteFileFormat.Json, notes);
        }
    }

    static uint Triple(JsonElement item, int index)
    {
        if (item.GetArrayLength() != 3) throw new FormatException($"Palette entry {index} must have exactly three channels [r, g, b].");
        uint color = 0;
        foreach (var channel in item.EnumerateArray())
        {
            if (channel.ValueKind != JsonValueKind.Number || !channel.TryGetInt32(out int v) || v is < 0 or > 255)
                throw new FormatException($"Palette entry {index} has a channel that is not a whole number 0..255.");
            color = color << 8 | (uint)v;
        }
        return color;
    }

    static uint Hex(string value, string where)
    {
        string digits = value.StartsWith('#') ? value[1..] : value;
        if (digits.Length != 6 || !uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint color))
            throw new FormatException($"Palette {where} must be a #RRGGBB color.");
        return color;
    }

    static PaletteFileResult Gimp(string text)
    {
        var entries = new List<uint>(); var notes = new List<string> { "GIMP palette" };
        var lines = text.Split('\n');
        for (int i = 1; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith("Name:", StringComparison.Ordinal) || line.StartsWith("Columns:", StringComparison.Ordinal)) continue;
            var parts = line.Split((char[]?)null, 4, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) throw new FormatException($"GIMP palette line {i + 1} must start with three channel values.");
            if (entries.Count >= MaxEntries) throw new FormatException($"The palette has more than {MaxEntries} entries; ACS palettes hold at most {MaxEntries}.");
            entries.Add(Channels(parts, i + 1));
        }
        return Finish(entries, null, PaletteFileFormat.Gimp, notes);
    }

    static PaletteFileResult Jasc(string text)
    {
        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        if (lines.Length < 3 || lines[1] != "0100") throw new FormatException("A JASC-PAL file needs the version line 0100 and an entry count.");
        if (!int.TryParse(lines[2], NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count is < 1 or > MaxEntries)
            throw new FormatException($"The JASC-PAL entry count must be 1..{MaxEntries}.");
        if (lines.Length - 3 != count) throw new FormatException($"The JASC-PAL file declares {count} entries but lists {lines.Length - 3}.");
        var entries = new List<uint>();
        for (int i = 0; i < count; i++)
        {
            var parts = lines[3 + i].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 3) throw new FormatException($"JASC-PAL entry {i} must have three channel values.");
            entries.Add(Channels(parts, i + 4));
        }
        return Finish(entries, null, PaletteFileFormat.Jasc, ["JASC-PAL palette"]);
    }

    static uint Channels(string[] parts, int line)
    {
        uint color = 0;
        for (int c = 0; c < 3; c++)
        {
            if (!int.TryParse(parts[c], NumberStyles.None, CultureInfo.InvariantCulture, out int v) || v > 255)
                throw new FormatException($"Line {line}: channel values must be whole numbers 0..255.");
            color = color << 8 | (uint)v;
        }
        return color;
    }

    static PaletteFileResult Finish(List<uint> entries, int? transparent, PaletteFileFormat format, List<string> notes)
    {
        if (entries.Count == 0) throw new FormatException("The palette file contains no entries.");
        if (transparent is int t && (t < 0 || t >= entries.Count))
            throw new FormatException($"The file's transparent index {t} is outside its {entries.Count} entries.");
        var seen = new HashSet<uint>(); int duplicates = entries.Count(e => !seen.Add(e));
        if (duplicates > 0) notes.Add($"{duplicates} duplicate color entr{(duplicates == 1 ? "y" : "ies")} kept at their own indices");
        return new(entries.ToArray(), transparent, format, duplicates, notes.AsReadOnly());
    }
}

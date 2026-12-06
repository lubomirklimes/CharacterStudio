using System.Text.Json.Serialization;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.Core;

// Mutable, detached editing model. No source reader, locator or WPF objects are required to load it.
public sealed class CharacterProject
{
    public int SchemaVersion { get; set; } = 1;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsAuthored { get; set; }
    public string ToolVersion { get; set; } = "AgentStudio-GateD-1";
    public string SourceSha256 { get; set; } = "";
    public long SourceBytes { get; set; }
    public ProjectMetadata Metadata { get; set; } = new();
    public List<ProjectState> States { get; set; } = [];
    public List<ProjectAnimation> Animations { get; set; } = [];
    public List<ProjectImage> Images { get; set; } = [];
    public List<ProjectSound> Sounds { get; set; } = [];
    public List<ProjectOpaque> Opaque { get; set; } = [];
    /// <summary>Editable batch-import settings (JSON written by the editor). Kept in the project only; never compiled into the ACS.</summary>
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? ImportSettings { get; set; }
    /// <summary>Named regions (editor-only, like <see cref="ImportSettings"/>): reusable selections in character-canvas pixels.
    /// Omitted when empty, so projects without presets are unchanged; never compiled into the ACS.</summary>
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public List<ProjectRegionPreset>? RegionPresets { get; set; }
    /// <summary>Diagnostic profiles and suppressions (editor-only, like <see cref="RegionPresets"/>). Omitted when empty; never compiled.</summary>
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ProjectDiagnosticSettings? Diagnostics { get; set; }
    /// <summary>Format of the imported source: <c>acs15</c> for an ACS 1.5 import; omitted (null) for ACS 2.x and authored projects, so
    /// existing projects are written unchanged. With <c>acs15</c>, <see cref="SourceSha256"/>/<see cref="SourceBytes"/> describe the
    /// compound file and asset <c>SourceOffset</c> fields are 0 (provenance is <see cref="Legacy"/>).</summary>
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? SourceFormat { get; set; }
    /// <summary>ACS 1.5 provenance, conversion assumptions and the import report (editor-only, never compiled). Present exactly when
    /// <see cref="SourceFormat"/> is <c>acs15</c>.</summary>
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public ProjectLegacySource? Legacy { get; set; }
}
/// <summary>Provenance of a project imported from ACS 1.5. Offsets are positions in the <b>decoded</b> (LZ-expanded) stream named by
/// <c>Stream</c>; they are not file offsets.</summary>
public sealed class ProjectLegacySource
{
    /// <summary>Legacy version as stored, for example <c>1.31</c> (the project itself compiles to ACS 2.1).</summary>
    public string Version { get; set; } = "";
    public uint VersionWord { get; set; }
    /// <summary>MS-CFB major version of the source container.</summary>
    public int ContainerVersion { get; set; }
    /// <summary>CLSID of the root storage (reported, not required).</summary>
    public string RootClsid { get; set; } = "";
    /// <summary>Style as stored in the legacy header (the project's Style is the converted value).</summary>
    public uint Style { get; set; }
    /// <summary>Hex of the legacy balloon tail as stored (3 or 4 bytes); empty without a balloon.</summary>
    public string BalloonTail { get; set; } = "";
    /// <summary>Decoded size of char.acf.</summary>
    public int HeaderDecodedBytes { get; set; }
    public List<ProjectLegacyStream> Streams { get; set; } = [];
    /// <summary>Every source record each imported asset came from (deduplicated assets list several).</summary>
    public List<ProjectLegacyOrigin> Origins { get; set; } = [];
    /// <summary>Preserved values of fields whose meaning is unknown and that differ from the corpus value, and dropped records.</summary>
    public List<ProjectLegacyValue> UnknownValues { get; set; } = [];
    /// <summary>The conversion conventions that were applied (synthesized, defaulted or transformed information).</summary>
    public List<string> Conventions { get; set; } = [];
    /// <summary>Findings of the import (checksum discrepancies, missing targets, unsupported sounds, implicit-return candidates, ...).</summary>
    public List<string> Findings { get; set; } = [];
}
public sealed class ProjectLegacyStream
{
    public string Name { get; set; } = "";
    public string Animation { get; set; } = "";
    /// <summary>Checksum word of the char.acf list entry (algorithm unknown; provenance only).</summary>
    public uint Checksum { get; set; }
    /// <summary>Checksum word stored in the stream envelope (0 when the envelope could not be read).</summary>
    public uint StreamChecksum { get; set; }
    public int StreamBytes { get; set; }
    public int DecodedBytes { get; set; }
    /// <summary><c>imported</c> or <c>omitted</c> (damaged stream, only in a confirmed partial import).</summary>
    public string Status { get; set; } = "";
    /// <summary>Why the stream was omitted (<c>category/kind: message</c>); empty for imported streams.</summary>
    public string Error { get; set; } = "";
}
public sealed class ProjectLegacyOrigin
{
    public string AssetId { get; set; } = "";
    /// <summary><c>frame-image</c>, <c>mouth-image</c> or <c>sound</c>.</summary>
    public string Kind { get; set; } = "";
    public string Stream { get; set; } = "";
    public int DecodedOffset { get; set; }
}
public sealed class ProjectLegacyValue
{
    public string Stream { get; set; } = "";
    public int DecodedOffset { get; set; }
    /// <summary>For example <c>frame-word-6</c>, <c>frame-word-8</c>, <c>mouth-flag</c>, <c>empty-mouth-record</c>.</summary>
    public string Field { get; set; } = "";
    public long Value { get; set; }
}
/// <summary>A named, reusable selection: a rectangle or a run-length encoded pixel mask for one canvas size.</summary>
public sealed class ProjectRegionPreset
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; set; }
    /// <summary>Canvas size the coordinates belong to. A preset of another size is kept but never applied to this canvas.</summary>
    public int CanvasWidth { get; set; }
    public int CanvasHeight { get; set; }
    /// <summary>Rectangle as [x, y, width, height]; set when the region is exactly a rectangle.</summary>
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int[]? Rectangle { get; set; }
    /// <summary>Row-major run lengths, starting with an unselected run (CanvasMask.ToRuns); set for irregular masks.</summary>
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public int[]? Runs { get; set; }
}
public sealed class ProjectMetadata
{
    public ushort Major { get; set; } = 2;
    public ushort Minor { get; set; }
    public Guid Id { get; set; }
    public ushort Width { get; set; }
    public ushort Height { get; set; }
    public byte TransparentIndex { get; set; }
    public uint Style { get; set; }
    public uint UnknownHeader { get; set; }
    public List<LocalizedName> Names { get; set; } = [];
    public uint[] Palette { get; set; } = [];
}
public sealed class ProjectState
{
    public string Name { get; set; } = "";
    public List<string> Animations { get; set; } = [];
}
public sealed class ProjectAnimation
{
    public string Name { get; set; } = "";
    public string StoredName { get; set; } = "";
    public byte ReturnType { get; set; }
    public string ReturnName { get; set; } = "";
    public List<ProjectFrame> Frames { get; set; } = [];
    public byte[] Tail { get; set; } = [];
}
public sealed class ProjectFrame
{
    public List<ProjectLayer> Layers { get; set; } = [];
    public string? SoundId { get; set; }
    public short SoundSentinel { get; set; } = -1;
    public ushort DurationTicks { get; set; }
    public short ExitFrame { get; set; } = -1;
    public uint[] Branches { get; set; } = [];
    public byte[] MouthRecords { get; set; } = [];
}
public sealed class ProjectLayer
{
    public string ImageId { get; set; } = "";
    public short X { get; set; }
    public short Y { get; set; }
}
public sealed class ProjectBlob
{
    public string Path { get; set; } = "";
    public long Bytes { get; set; }
    public string Sha256 { get; set; } = "";
}
public sealed class ProjectImage
{
    public string Id { get; set; } = "";
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsAuthored { get; set; }
    public uint Checksum { get; set; }
    public uint SourceOffset { get; set; }
    public ushort Width { get; set; }
    public ushort Height { get; set; }
    public ProjectBlob Original { get; set; } = new();
    public ProjectBlob Indices { get; set; } = new();
    /// <summary>Set when the source image block cannot be decoded (truncated, corrupt LZ stream, unknown flag or out-of-palette
    /// indices). Its original block is compiled verbatim and its indices are a transparent placeholder; it is never edited.</summary>
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public string? Undecodable { get; set; }
}
public sealed class ProjectSound
{
    public string Id { get; set; } = "";
    /// <summary>True for a sound imported in CharacterStudio (Add sound): its bytes are a validated WAV of the import contract and carry no
    /// source provenance (offset and checksum 0). Omitted when false, so imported and replaced source sounds are written unchanged.</summary>
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsAuthored { get; set; }
    public uint Checksum { get; set; }
    public uint SourceOffset { get; set; }
    public ProjectBlob Original { get; set; } = new();
}
public sealed class ProjectOpaque
{
    public string Id { get; set; } = "";
    /// <summary>Block kind. Besides the reader's kinds (<c>tts</c>, <c>balloon</c>, <c>icon</c>, <c>header-tail</c>, gaps and tails), the editor
    /// adds <c>tts-disabled</c> and <c>balloon-disabled</c>: the block of a feature the author disabled, kept in the project and never
    /// compiled. Earlier editor versions refuse to compile a project with these kinds (they never drop them).</summary>
    public string Kind { get; set; } = "";
    /// <summary>True for a TTS/balloon block written by CharacterStudio (created by enabling a feature, or rewritten by an edit): its bytes are
    /// not a copy of the source file, so <see cref="SourceOffset"/> is not provenance. Omitted when false, so unedited projects are unchanged.</summary>
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsAuthored { get; set; }
    public uint SourceOffset { get; set; }
    public ProjectBlob Data { get; set; } = new();
}
public sealed record ProjectLimits(int ManifestBytes = 32 * 1024 * 1024, int BlobBytes = 32 * 1024 * 1024,
    long TotalBlobBytes = 512L * 1024 * 1024, long TotalIndexBytes = 256L * 1024 * 1024,
    int MaxDimension = 2048, int MaxImages = 20_000, int MaxRecords = 100_000, int MaxLayers = 1_000_000);

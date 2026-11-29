using System.Buffers.Binary;
using System.Security.Cryptography;
using CharacterRuntime.Acs;

namespace CharacterStudio.Core;

/// <summary>Options of an ACS 1.5 import.</summary>
/// <param name="AllowPartial">The user confirmed importing a character whose damaged animations are omitted. Without it a partial
/// character is refused (code <c>legacy-partial</c>) and nothing is written.</param>
public sealed record LegacyImportOptions(bool AllowPartial = false);

public sealed record LegacyUnavailableAnimation(string Name, string Stream, string Category, string Kind, string Message);
public sealed record LegacyImportCounts(int ListedAnimations, int ImportedAnimations, int Frames, int FrameImageRecords, int DistinctFrameImages,
    int MouthBitmaps, int DistinctMouthImages, int EmptyMouthRecords, int SoundRecords, int DistinctSounds);
/// <summary>What an ACS 1.5 import does with a file: what is imported or omitted, which defaults and conversions apply, which unknown
/// values are preserved and which sounds the runtime cannot decode. Computed without writing anything (<see cref="LegacyImport.Inspect"/>)
/// and stored with the project (<see cref="CharacterProject.Legacy"/>).</summary>
public sealed record LegacyImportReport(string Source, string SourceSha256, long SourceBytes, string Version, string RootClsid, bool IsPartial,
    IReadOnlyList<string> ImportedAnimations, IReadOnlyList<LegacyUnavailableAnimation> Unavailable, IReadOnlyList<string> MissingStateTargets,
    IReadOnlyList<string> MissingReturnTargets, IReadOnlyList<string> ImplicitReturnCandidates, IReadOnlyList<string> UnsupportedSounds,
    IReadOnlyList<string> Conventions, IReadOnlyList<string> Findings, IReadOnlyList<ProjectLegacyValue> UnknownValues, LegacyImportCounts Counts);

/// <summary>
/// ACS 1.5 → editable CharacterStudio project (phase L4). Reads the file with the portable reader (<see cref="Acs15Document"/>), converts it with
/// the approved conventions (<see cref="Acs15Conversion"/>) into the existing <see cref="CharacterProject"/> model and publishes it with the
/// existing project store. The project compiles to ACS 2.1 with the unchanged <see cref="AcsCompiler"/>; ACS 1.5 is never written.
/// </summary>
/// <remarks>
/// <para>Images: frame images and mouth bitmaps become <see cref="ProjectImage"/>s deduplicated by exact content identity — kind,
/// width, height, indexed bytes (row padding included) and, for frame images, the stored region bytes. A SHA-256 over these selects the
/// candidate and the bytes are compared before reuse. Each image's <c>Original</c> is a synthesized ACS 2.x image record (LZ indices and an
/// LZ region suffix): the legacy RGNDATA verbatim for frame images (stale legacy regions included), a region generated from the pixels by
/// <see cref="AuxiliaryImageRegion"/> for mouth bitmaps (they store none). Sounds are deduplicated by exact bytes and kept byte-exact.</para>
/// <para>Provenance: <see cref="CharacterProject.SourceFormat"/> <c>acs15</c>, the source SHA-256 and size, and <see cref="ProjectLegacySource"/>
/// (legacy version, original Style and balloon tail, stream list with checksums, decoded-stream offsets of every source record,
/// preserved unknown values, conventions and findings). Asset <c>SourceOffset</c> fields are 0: decoded offsets are not file offsets.</para>
/// </remarks>
public static class LegacyImport
{
    public const string SourceFormat = "acs15";

    /// <summary>Computes the import report of a file without writing anything.</summary>
    public static LegacyImportReport Inspect(string path, CancellationToken cancellation = default)
    {
        byte[] bytes = ReadSource(path);
        return Build(bytes, path, new(AllowPartial: true), cancellation, new()).Report;
    }

    /// <summary>Imports <paramref name="source"/> into the new project directory <paramref name="destination"/>.</summary>
    public static (CharacterProject Model, LegacyImportReport Report) Decompile(string source, string destination, LegacyImportOptions? options = null,
        CancellationToken cancellation = default, ProjectLimits? limits = null)
        => Decompile(ReadSource(source), source, destination, options ?? new(), cancellation, limits ?? new());

    internal static (CharacterProject Model, LegacyImportReport Report) Decompile(byte[] bytes, string source, string destination, LegacyImportOptions options,
        CancellationToken cancellation, ProjectLimits? limits)
    {
        var policy = limits ?? new();
        var (model, blobs, report) = Build(bytes, source, options, cancellation, policy);
        ProjectStore.Publish(model, blobs, destination, policy, cancellation);
        return (model, report);
    }

    /// <summary>The project model and blobs an import would publish (used by <see cref="ProjectComparison"/> as the verification oracle).</summary>
    internal static (CharacterProject Model, Dictionary<string, byte[]> Blobs) Extract(byte[] bytes, ProjectLimits limits, CancellationToken cancellation)
    { var (m, b, _) = Build(bytes, "source", new(AllowPartial: true), cancellation, limits); return (m, b); }

    static byte[] ReadSource(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > AcsReader.MaxFileBytes) throw new AcsFormatException("limit", "Source exceeds 256 MiB.");
        var bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes); return bytes;
    }

    static (CharacterProject Model, Dictionary<string, byte[]> Blobs, LegacyImportReport Report) Build(byte[] bytes, string source, LegacyImportOptions options,
        CancellationToken cancellation, ProjectLimits limits)
    {
        var doc = Acs15Document.Open(bytes, source, cancellation: cancellation);
        var h = doc.Header;
        if (doc.IsPartial && !options.AllowPartial)
            throw new AcsFormatException("legacy-partial", $"{doc.Unavailable.Count} of {h.Animations.Length} animations are damaged and would be omitted ({string.Join(", ", doc.Unavailable.Select(u => u.Name))}). Confirm a partial import to continue; nothing was written.");
        var m = new CharacterProject
        {
            SourceSha256 = ProjectStore.Hash(bytes), SourceBytes = bytes.Length, SourceFormat = SourceFormat,
            Metadata = new()
            {
                Major = 2, Minor = 1, Id = h.Id, Width = h.Width, Height = h.Height, TransparentIndex = h.TransparentIndex,
                Style = Acs15Conversion.ConvertedStyle(h.Style), UnknownHeader = Acs15Conversion.Acs21UnknownHeader,
                Names = [new LocalizedName(Acs15Conversion.DefaultLanguage, h.Name, h.Description, h.ExtraDescription)], Palette = h.Palette.ToArray(),
            },
            States = h.States.Select(s => new ProjectState { Name = s.Name, Animations = s.Animations.ToList() }).ToList(),
        };
        var legacy = new ProjectLegacySource
        {
            Version = h.Version.ToString(), VersionWord = h.Version.Word, ContainerVersion = doc.File.Container.MajorVersion,
            RootClsid = doc.File.Container.RootClsid.ToString("B").ToUpperInvariant(), Style = h.Style,
            BalloonTail = h.Balloon == null ? "" : Convert.ToHexString(h.Balloon.Tail), HeaderDecodedBytes = (int)h.Envelope.DecodedSize,
            Conventions = doc.Conventions.ToList(),
        };
        var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal); long total = 0, indexTotal = 0;
        ProjectBlob Add(string path, byte[] data)
        {
            cancellation.ThrowIfCancellationRequested(); total += data.Length;
            if (data.Length > limits.BlobBytes || total > limits.TotalBlobBytes) throw new AcsFormatException("project-limit", "Project binary asset budget exceeded.");
            blobs.Add(path, data); return new() { Path = path, Bytes = data.Length, Sha256 = ProjectStore.Hash(data) };
        }
        var images = new Dictionary<string, (int Index, byte[] Pixels, byte[] Region)>(StringComparer.Ordinal);
        var sounds = new Dictionary<string, (string Id, byte[] Bytes)>(StringComparer.Ordinal);
        int frameRecords = 0, mouthRecords = 0, emptyMouths = 0, soundRecords = 0, distinctFrames = 0, distinctMouths = 0;
        string Key(string kind, int w, int hgt, ReadOnlySpan<byte> pixels, ReadOnlySpan<byte> region)
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Span<byte> head = stackalloc byte[12]; BinaryPrimitives.WriteInt32LittleEndian(head, w); BinaryPrimitives.WriteInt32LittleEndian(head[4..], hgt); BinaryPrimitives.WriteInt32LittleEndian(head[8..], region.Length);
            sha.AppendData(System.Text.Encoding.ASCII.GetBytes(kind)); sha.AppendData(head); sha.AppendData(pixels); sha.AppendData(region);
            return Convert.ToHexString(sha.GetHashAndReset());
        }
        int Image(string kind, int w, int hgt, byte[] pixels, byte[] region, string stream, int offset)
        {
            string key = Key(kind, w, hgt, pixels, region);
            if (images.TryGetValue(key, out var known) && known.Pixels.AsSpan().SequenceEqual(pixels) && known.Region.AsSpan().SequenceEqual(region))
            { legacy.Origins.Add(new() { AssetId = m.Images[known.Index].Id, Kind = kind, Stream = stream, DecodedOffset = offset }); return known.Index; }
            if (images.ContainsKey(key)) key += "#" + images.Count; // a SHA-256 collision never merges different bytes
            if (m.Images.Count >= limits.MaxImages) throw new AcsFormatException("project-limit", "Too many images.");
            indexTotal += pixels.Length;
            if (indexTotal > limits.TotalIndexBytes) throw new AcsFormatException("project-limit", "Indexed image budget exceeded.");
            int index = m.Images.Count; string id = ProjectStore.ImageId(index);
            byte[] suffix = kind == "frame-image" ? LegacyRegionSuffix(region) : AuxiliaryImageRegion.Encode(pixels, w, hgt, h.TransparentIndex, cancellation);
            byte[] encoded = AcsImageEncoder.Encode(pixels, cancellation: cancellation);
            byte[] record = new byte[ImageRecordFormat.HeaderLength + encoded.Length + suffix.Length];
            record[0] = 1; BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(1), (ushort)w); BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(3), (ushort)hgt);
            record[5] = 1; BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(6), (uint)encoded.Length);
            encoded.CopyTo(record, ImageRecordFormat.HeaderLength); suffix.CopyTo(record, ImageRecordFormat.HeaderLength + encoded.Length);
            m.Images.Add(new() { Id = id, Checksum = 0, SourceOffset = 0, Width = (ushort)w, Height = (ushort)hgt,
                Original = Add($"images/{id}.bin", record), Indices = Add($"images/{id}.indices", pixels) });
            images[key] = (index, pixels, region);
            legacy.Origins.Add(new() { AssetId = id, Kind = kind, Stream = stream, DecodedOffset = offset });
            if (kind == "frame-image") distinctFrames++; else distinctMouths++;
            return index;
        }
        string Sound(byte[] data, string stream, int offset)
        {
            string key = ProjectStore.Hash(data);
            if (!sounds.TryGetValue(key, out var known) || !known.Bytes.AsSpan().SequenceEqual(data))
            {
                if (sounds.ContainsKey(key)) key += "#" + sounds.Count;
                string id = ProjectStore.SoundId(m.Sounds.Count);
                m.Sounds.Add(new() { Id = id, Checksum = 0, SourceOffset = 0, Original = Add($"sounds/{id}.bin", data) });
                sounds[key] = known = (id, data);
            }
            legacy.Origins.Add(new() { AssetId = known.Id, Kind = "sound", Stream = stream, DecodedOffset = offset });
            return known.Id;
        }

        var unsupportedSounds = new List<string>();
        int frames = 0;
        for (int a = 0; a < h.Animations.Length; a++)
        {
            cancellation.ThrowIfCancellationRequested();
            var entry = h.Animations[a];
            var stream = doc.File.Container.Find(entry.StreamName);
            if (!Acs15Reader.TryLoadAnimation(doc.File, a, out var content, out var error, cancellation))
            {
                legacy.Streams.Add(new() { Name = entry.StreamName, Animation = entry.Name, Checksum = entry.Checksum, StreamChecksum = 0, StreamBytes = (int)(stream?.Length ?? 0), DecodedBytes = 0,
                    Status = "omitted", Error = $"{error!.Category}/{error.Kind}: {error.Message}" });
                continue;
            }
            var l = content!.Layout;
            legacy.Streams.Add(new() { Name = entry.StreamName, Animation = entry.Name, Checksum = entry.Checksum, StreamChecksum = l.Envelope.Checksum,
                StreamBytes = l.Envelope.StreamLength, DecodedBytes = l.DecodedSize, Status = "imported", Error = "" });
            var imageIds = new int[l.Images.Length];
            for (int i = 0; i < l.Images.Length; i++)
            {
                frameRecords++;
                imageIds[i] = Image("frame-image", h.Width, h.Height, content.Pixels(l.Images[i]).ToArray(), content.Region(l.Images[i]).ToArray(), entry.StreamName, l.Images[i].DecodedOffset);
            }
            var soundIds = new string[l.Sounds.Length];
            for (int s = 0; s < l.Sounds.Length; s++)
            {
                soundRecords++;
                byte[] data = content.Sound(l.Sounds[s]).ToArray();
                soundIds[s] = Sound(data, entry.StreamName, l.Sounds[s].DecodedOffset);
                try { WaveAudio.Read(data); }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
                { unsupportedSounds.Add($"Animation '{entry.Name}' sound {s} ({soundIds[s]}): {ex.Message} The bytes are preserved."); }
            }
            var animation = new ProjectAnimation { Name = entry.Name, StoredName = entry.Name, ReturnType = Acs15Conversion.ReturnType(entry), ReturnName = entry.ReturnName, Tail = [] };
            for (int f = 0; f < l.Frames.Length; f++)
            {
                var fr = l.Frames[f]; frames++;
                if (fr.Word6 != 0) legacy.UnknownValues.Add(new() { Stream = entry.StreamName, DecodedOffset = fr.DecodedOffset + 6, Field = "frame-word-6", Value = fr.Word6 });
                if (fr.Word8 != 0) legacy.UnknownValues.Add(new() { Stream = entry.StreamName, DecodedOffset = fr.DecodedOffset + 8, Field = "frame-word-8", Value = fr.Word8 });
                var mouthBytes = new List<byte>();
                foreach (var mo in fr.Mouths)
                {
                    if (mo.IsEmpty) { emptyMouths++; legacy.UnknownValues.Add(new() { Stream = entry.StreamName, DecodedOffset = mo.DecodedOffset, Field = "empty-mouth-record", Value = mo.Shape }); continue; }
                    mouthRecords++;
                    if (mo.Flag != 0) legacy.UnknownValues.Add(new() { Stream = entry.StreamName, DecodedOffset = mo.DecodedOffset + 5, Field = "mouth-flag", Value = mo.Flag });
                    int image = Image("mouth-image", mo.Width, mo.Height, content.Pixels(mo).ToArray(), [], entry.StreamName, mo.DecodedOffset);
                    if (image > ushort.MaxValue) throw new AcsFormatException("project-limit", "Mouth image index cannot be represented in an ACS mouth record.");
                    var record = new byte[14]; Acs15Conversion.WriteMouthRecord(record, mo, (ushort)image); mouthBytes.AddRange(record);
                }
                animation.Frames.Add(new()
                {
                    Layers = fr.Image == Acs15Frame.NoImage ? [] : [new() { ImageId = m.Images[imageIds[fr.Image]].Id, X = 0, Y = 0 }],
                    SoundId = fr.Sound >= 0 ? soundIds[fr.Sound] : null, SoundSentinel = -1, DurationTicks = fr.Duration,
                    ExitFrame = Acs15Conversion.ExitFrame, Branches = fr.Branches.ToArray(), MouthRecords = mouthBytes.ToArray(),
                });
            }
            m.Animations.Add(animation);
        }
        if (h.Tts != null) m.Opaque.Add(Opaque(m, Add, ProjectDocument.TtsKind, Acs15Conversion.TtsBlock(h.Tts)));
        if (h.Balloon != null) m.Opaque.Add(Opaque(m, Add, ProjectDocument.BalloonKind, Acs15Conversion.BalloonBlock(h.Balloon)));

        var imported = new HashSet<string>(m.Animations.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
        var damaged = new HashSet<string>(doc.Unavailable.Select(u => u.Name), StringComparer.OrdinalIgnoreCase);
        string Why(string name) => damaged.Contains(name) ? "omitted (damaged stream)" : "missing from the file";
        var missingStates = h.States.SelectMany(s => s.Animations.Where(x => !imported.Contains(x)).Select(x => $"State '{s.Name}' → '{x}' ({Why(x)})")).ToList();
        var missingReturns = h.Animations.Where(e => imported.Contains(e.Name) && e.ReturnName.Length > 0 && !imported.Contains(e.ReturnName))
            .Select(e => $"Animation '{e.Name}' returns to '{e.ReturnName}' ({Why(e.ReturnName)})").ToList();
        var implicitReturns = h.Animations.Where(e => imported.Contains(e.Name) && e.ReturnName.Length == 0 && imported.Contains(e.Name + "Return") && !e.Name.EndsWith("Return", StringComparison.OrdinalIgnoreCase))
            .Select(e => $"Animation '{e.Name}' has no return name although '{e.Name}Return' exists; no link is inferred (U15-11).").ToList();
        legacy.Findings.AddRange(doc.Findings); legacy.Findings.AddRange(unsupportedSounds); legacy.Findings.AddRange(implicitReturns);
        if (doc.IsPartial) legacy.Findings.Add($"Partial import confirmed: {doc.Unavailable.Count} damaged animation(s) omitted ({string.Join(", ", doc.Unavailable.Select(u => u.Name))}).");
        m.Legacy = legacy;
        ProjectValidation.Validate(m, blobs, limits, cancellation);
        var report = new LegacyImportReport(source, m.SourceSha256, bytes.Length, legacy.Version, legacy.RootClsid, doc.IsPartial,
            m.Animations.Select(x => x.Name).ToList(), doc.Unavailable.Select(u => new LegacyUnavailableAnimation(u.Name, u.StreamName, u.Category, u.Kind, u.Message)).ToList(),
            missingStates, missingReturns, implicitReturns, unsupportedSounds, legacy.Conventions, legacy.Findings, legacy.UnknownValues,
            new(h.Animations.Length, m.Animations.Count, frames, frameRecords, distinctFrames, mouthRecords, distinctMouths, emptyMouths, soundRecords, m.Sounds.Count));
        return (m, blobs, report);
    }

    static ProjectOpaque Opaque(CharacterProject m, Func<string, byte[], ProjectBlob> add, string kind, byte[] data)
    {
        string id = $"opaque-{m.Opaque.Count:D6}";
        // Converted, not copied from the source: written by CharacterStudio (IsAuthored), with no file offset.
        return new() { Id = id, Kind = kind, IsAuthored = true, SourceOffset = 0, Data = add($"opaque/{id}.bin", data) };
    }

    /// <summary>The ACS 2.x region suffix of a legacy frame image: the stored RGNDATA unchanged, LZ-compressed (u32 packed, u32 expanded,
    /// LZ bytes); an absent region becomes the empty 8-byte suffix.</summary>
    static byte[] LegacyRegionSuffix(byte[] region)
    {
        if (region.Length == 0) return new byte[8];
        byte[] packed = AcsImageEncoder.Encode(region), suffix = new byte[8 + packed.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(suffix, (uint)packed.Length); BinaryPrimitives.WriteUInt32LittleEndian(suffix.AsSpan(4), (uint)region.Length);
        packed.CopyTo(suffix, 8); return suffix;
    }
}

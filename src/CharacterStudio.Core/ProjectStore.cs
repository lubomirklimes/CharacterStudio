using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.Core;

public static class ProjectStore
{
    public const string ManifestName = "agentstudio.project.json";
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented=true, PropertyNamingPolicy=JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow, MaxDepth=64, TypeInfoResolver=RequiredProperties()
    };
    static IJsonTypeInfoResolver RequiredProperties()
    {
        var resolver=new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(type=>
        {
            if(type.Kind!=JsonTypeInfoKind.Object)return;
            // Editor-only diagnostic metadata: every member is optional; ProjectValidation.Diagnostics checks the content.
            if(typeof(IEditorMetadata).IsAssignableFrom(type.Type)){foreach(var p in type.Properties)p.IsRequired=false;return;}
            foreach(var p in type.Properties)if(p.Set!=null)
                p.IsRequired=!(p.Name=="isAuthored"&&(type.Type==typeof(CharacterProject)||type.Type==typeof(ProjectImage)||type.Type==typeof(ProjectSound)||type.Type==typeof(ProjectOpaque))||p.Name=="importSettings"&&type.Type==typeof(CharacterProject)
                    ||p.Name=="undecodable"&&type.Type==typeof(ProjectImage)||p.Name is "regionPresets" or "diagnostics" or "sourceFormat" or "legacy"&&type.Type==typeof(CharacterProject)
                    ||p.Name is "description" or "rectangle" or "runs"&&type.Type==typeof(ProjectRegionPreset));
        });
        return resolver;
    }
    public static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    internal static string ImageId(int i) => $"image-{i:D6}";
    internal static string SoundId(int i) => $"sound-{i:D6}";

    public static CharacterProject Decompile(string source, string destination, CancellationToken cancellation=default, ProjectLimits? limits=null)
    {
        var policy=limits??new(); cancellation.ThrowIfCancellationRequested();
        using var stream=File.OpenRead(source);
        if(stream.Length>AcsReader.MaxFileBytes) throw new AcsFormatException("limit","Source exceeds 256 MiB.");
        byte[] bytes=new byte[(int)stream.Length]; stream.ReadExactly(bytes);
        // ACS 1.5 compound files are recognized automatically; a partial character needs DecompileLegacy with allowPartial (explicit confirmation).
        if(Acs15Reader.IsCandidate(bytes)) return LegacyImport.Decompile(bytes,source,destination,new(),cancellation,policy).Model;
        var (model,blobs)=Extract(bytes,policy,cancellation);
        Publish(model,blobs,destination,policy,cancellation);
        return model;
    }

    internal static (CharacterProject Model,Dictionary<string,byte[]> Blobs) Extract(byte[] source,ProjectLimits limits,CancellationToken cancellation)
    {
        var c=AcsReader.Read(source); var m=new CharacterProject { SourceSha256=Hash(source), SourceBytes=source.Length,
            Metadata=new() { Major=c.Major, Minor=c.Minor, Id=c.Id, Width=c.Width, Height=c.Height, TransparentIndex=c.TransparentIndex,
                Style=c.Style, UnknownHeader=c.UnknownHeader, Names=c.Names.ToList(), Palette=c.Palette.ToArray() },
            States=c.States.Select(s=>new ProjectState { Name=s.Key, Animations=s.Value.ToList() }).ToList() };
        var blobs=new Dictionary<string,byte[]>(StringComparer.Ordinal); long total=0,indexTotal=0;
        ProjectBlob Add(string path,byte[] data)
        {
            cancellation.ThrowIfCancellationRequested(); total+=data.Length;
            if(data.Length>limits.BlobBytes||total>limits.TotalBlobBytes) throw new AcsFormatException("project-limit","Project binary asset budget exceeded.");
            blobs.Add(path,data); return new() { Path=path, Bytes=data.Length, Sha256=Hash(data) };
        }
        byte[] Read(Locator loc)
        {
            if(loc.Size>limits.BlobBytes)throw new AcsFormatException("project-limit","Source asset exceeds per-blob policy.");
            return source.AsSpan((int)loc.Offset,(int)loc.Size).ToArray();
        }
        if(c.Images.Length>limits.MaxImages) throw new AcsFormatException("project-limit","Too many images.");
        for(int i=0;i<c.Images.Length;i++)
        {
            cancellation.ThrowIfCancellationRequested();var asset=c.Images[i];var raw=Read(asset.Block);
            var (width,height,indices,undecodable)=ReadOrPlaceholder(raw,c.Palette.Length,c.TransparentIndex,limits);
            indexTotal+=indices.Length;
            if(indexTotal>limits.TotalIndexBytes) throw new AcsFormatException("project-limit","Indexed image budget exceeded.");
            string id=ImageId(i);
            m.Images.Add(new() { Id=id, Checksum=asset.Checksum, SourceOffset=asset.Block.Offset, Width=width, Height=height,
                Original=Add($"images/{id}.bin",raw), Indices=Add($"images/{id}.indices",indices), Undecodable=undecodable });
        }
        for(int i=0;i<c.Sounds.Length;i++)
        {
            var a=c.Sounds[i];string id=SoundId(i);
            m.Sounds.Add(new() { Id=id, Checksum=a.Checksum, SourceOffset=a.Block.Offset, Original=Add($"sounds/{id}.bin",Read(a.Block)) });
        }
        foreach(var a in c.Animations)
        {
            cancellation.ThrowIfCancellationRequested();
            m.Animations.Add(new() { Name=a.Name, StoredName=a.StoredName, ReturnType=a.ReturnType, ReturnName=a.ReturnName, Tail=a.TrailingBytes.ToArray(),
                Frames=a.Frames.Select(f=>new ProjectFrame { DurationTicks=f.DurationTicks, ExitFrame=f.ExitFrame, Branches=f.Branches.ToArray(),
                    MouthRecords=f.MouthOverlayBytes.ToArray(), SoundId=f.Sound>=0?SoundId(f.Sound):null, SoundSentinel=f.Sound>=0?(short)-1:f.Sound,
                    Layers=f.Layers.Select(l=>new ProjectLayer { ImageId=ImageId((int)l.Image), X=l.X, Y=l.Y }).ToList() }).ToList() });
        }
        foreach(var b in c.RetainedBlocks)
        {
            string id=$"opaque-{m.Opaque.Count:D6}";
            m.Opaque.Add(new() { Id=id, Kind=b.Kind, SourceOffset=b.Offset, Data=Add($"opaque/{id}.bin",b.Bytes) });
        }
        ProjectValidation.Validate(m,blobs,limits,cancellation);
        return (m,blobs);
    }

    /// <summary>Decodes an image block, or returns a transparent placeholder and the reason when the block itself cannot be decoded.</summary>
    internal static (ushort Width,ushort Height,byte[] Indices,string? Undecodable) ReadOrPlaceholder(byte[] raw,int paletteCount,byte transparent,ProjectLimits limits)
    {
        try
        {
            var (w,h,indices)=ReadIndices(raw,limits);int stride=(w+3)&~3;
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){byte v=indices[y*stride+x];if(v!=transparent&&v>=paletteCount)throw new AcsFormatException("palette","Pixel index "+v+" is outside the palette.");}
            return (w,h,indices,null);
        }
        catch(AcsFormatException ex) when (ex.IsUndecodableImage)
        {
            ushort w=1,h=1;
            if(raw.Length>=5)
            {
                ushort rw=BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(1)),rh=BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(3));
                if(rw is >=1 and <=256&&rh is >=1 and <=256){w=rw;h=rh;}
            }
            var placeholder=new byte[((w+3)&~3)*h];placeholder.AsSpan().Fill(transparent);
            return (w,h,placeholder,ex.Code+": "+ex.Message);
        }
    }

    internal static (ushort Width,ushort Height,byte[] Indices) ReadIndices(byte[] raw,ProjectLimits limits)
    {
        // Shared record layout (ImageRecordFormat); project limits, check order, codes ("project-limit" decides placeholder vs refusal in
        // ReadOrPlaceholder) and messages (persisted as the Undecodable reason) are decompile's own policy.
        if(!ImageRecordFormat.TryReadHeader(raw,out var header)) throw new AcsFormatException("image-bounds","Truncated source image record.");
        ushort w=header.Width, h=header.Height;
        if(header.Flag!=1||header.Compression>1) throw new AcsFormatException("unsupported-image","Decompile requires supported flag-1 raw/LZ indexed images; source is unchanged.");
        if(w<1||h<1||w>limits.MaxDimension||h>limits.MaxDimension) throw new AcsFormatException("project-limit","Image dimensions exceed project policy.");
        if(!ImageRecordFormat.PayloadFits(raw,header)) throw new AcsFormatException("image-bounds","Image payload exceeds block.");
        long expanded=header.PaddedLength;
        if(expanded>ImageCompression.MaxDecodedBytes)throw new AcsFormatException("project-limit","Indexed image exceeds decompressor policy.");
        int expected=(int)expanded;
        byte[] pixels=ImageRecordFormat.ExpandIndices(ImageRecordFormat.Payload(raw,header),header.Compression,expected)!;
        if(pixels.Length!=expected) throw new AcsFormatException("image-length","Wrong padded index length.");
        return (w,h,pixels);
    }

    /// <summary>Files of one publication: new hard links to unchanged blobs of a previous generation, and files written from memory.</summary>
    internal sealed record PublishResult(int Linked,int Written);

    /// <param name="linkSources">Optional relative path → absolute path of a file in a previous generation on the same volume
    /// whose bytes the caller has verified to equal the blob. Each is published as a new hard link; any link failure
    /// (other volume, filesystem without links, link limit, access) falls back to writing the bytes.</param>
    internal static PublishResult Publish(CharacterProject model,IReadOnlyDictionary<string,byte[]> blobs,string destination,ProjectLimits limits,CancellationToken cancellation,
        IReadOnlyDictionary<string,string>? linkSources=null,bool validated=false)
    {
        string output=ProjectPaths.Output(destination);
        if(Directory.Exists(output)||File.Exists(output)) throw new IOException("Project destination must not exist. Choose a new directory; overwrite is not supported.");
        // A caller that has just run ProjectDocument.Validate on this same private snapshot passes validated=true;
        // the staged result is validated again from disk before it can be published.
        if(!validated)ProjectValidation.Validate(model,blobs,limits,cancellation);
        byte[] json=JsonSerializer.SerializeToUtf8Bytes(model,Json);
        if(json.Length>limits.ManifestBytes) throw new AcsFormatException("project-limit","Manifest exceeds policy.");
        string parent=Path.GetDirectoryName(output)!; Directory.CreateDirectory(parent);
        string staging=Path.Combine(parent,".agentstudio-project-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        var ownedFiles=new System.Collections.Concurrent.ConcurrentBag<string>();var ownedDirectories=new HashSet<string>(StringComparer.Ordinal);
        var links=new ProjectPaths.LinkGuard(staging);
        try
        {
            string Prepare(string relative)
            {
                ProjectPaths.Relative(relative);string path=Path.GetFullPath(Path.Combine(staging,relative));
                // The leaf does not exist yet: CreateNew and CreateHardLink fail on any existing name, link or not.
                links.CheckParents(path);
                string folder=Path.GetDirectoryName(path)!;
                if(folder!=staging&&ownedDirectories.Add(folder)) Directory.CreateDirectory(folder);
                return path;
            }
            int linked=0;
            void Write(string path,byte[] data,string? source=null)
            {
                cancellation.ThrowIfCancellationRequested();
                // A link creates only a new name for an existing immutable generation file. Nothing in CharacterStudio
                // ever opens a generation file for writing, so no generation can change another one's bytes.
                if(source!=null&&HardLinks.TryCreate(path,source)){ownedFiles.Add(path);Interlocked.Increment(ref linked);return;}
                // Only files this call created are ever removed again.
                using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                ownedFiles.Add(path);
                file.Write(data);file.Flush(true);
            }
            // Directories are created up front; every blob is then written and flushed independently, in
            // parallel, because per-file creation (and on-access scanning of each new file) dominates.
            // Folders are created before any file now, so a file path that another path uses as a folder is
            // refused up front (previously the sequential write order made the folder creation fail).
            var folders=new HashSet<string>(blobs.Keys.Select(k=>k.Contains('/')?k[..k.LastIndexOf('/')]:"").Where(f=>f.Length>0),OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal);
            foreach(string folder in folders.ToArray())for(int at=folder.IndexOf('/');at>0;at=folder.IndexOf('/',at+1))folders.Add(folder[..at]);
            foreach(string key in blobs.Keys.Append(ManifestName).Append("decompile-report.json"))
                if(folders.Contains(key))throw new IOException("Project file path is also used as a folder: "+key);
            var ordered=blobs.OrderBy(x=>x.Key,StringComparer.Ordinal).Select(b=>(Path:Prepare(b.Key),b.Value,Source:linkSources?.GetValueOrDefault(b.Key))).ToArray();
            ProjectParallel.For(ordered.Length,cancellation,i=>Write(ordered[i].Path,ordered[i].Value,ordered[i].Source));
            Write(Prepare(ManifestName),json);
            var preservation=new[] {
                    new { fields="metadata,palette,names,states,animations,layers,ticks,signed-controls,packed-branches",status="parsed-editable" },
                    new { fields="indexed-pixels-with-padding",status="lossless-decompressed-editable" },
                    new { fields="mouth-records,animation-tails",status="exact-base64-opaque-with-derived-typed-views" },
                    new { fields="original-image-blocks,sounds,optional-header-blocks,index-tails,gaps",status="exact-binary-opaque" },
                    new { fields="RGBA,ms-durations,request-traces",status="derived-supported-subset" },
                    new { fields="ACD,ACS-writer,checksum-meaning,mask-semantics,native-runtime-equivalence",status="unsupported-unproven" } };
            var warnings=ProjectValidation.Warnings(model);
            // ACS 2.x and authored projects keep exactly the earlier report; ACS 1.5 imports add their provenance and import report.
            Write(Prepare("decompile-report.json"),model.Legacy==null
                ? JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion=1, model.ToolVersion, model.SourceSha256, model.SourceBytes,
                    images=model.Images.Count,sounds=model.Sounds.Count,animations=model.Animations.Count,frames=model.Animations.Sum(a=>a.Frames.Count),states=model.States.Count,opaqueBlocks=model.Opaque.Count,
                    preservation, warnings },Json)
                : JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion=1, model.ToolVersion, model.SourceSha256, model.SourceBytes, model.SourceFormat,
                    images=model.Images.Count,sounds=model.Sounds.Count,animations=model.Animations.Count,frames=model.Animations.Sum(a=>a.Frames.Count),states=model.States.Count,opaqueBlocks=model.Opaque.Count,
                    preservation, warnings, legacy=model.Legacy },Json));
            cancellation.ThrowIfCancellationRequested(); ProjectPaths.NoLinks(output); ProjectPaths.NoLinks(staging);
            Directory.Move(staging,output);
            return new(linked,ordered.Length+2-linked);
        }
        finally
        {
            // No recursive deletion and no traversal of unowned files.
            if(Directory.Exists(staging))
            {
                ProjectPaths.NoLinks(staging);
                foreach(string file in ownedFiles) { ProjectPaths.NoLinks(file); if(File.Exists(file)) File.Delete(file); }
                foreach(string dir in ownedDirectories.OrderByDescending(x=>x.Length)) if(Directory.Exists(dir)) Directory.Delete(dir);
                Directory.Delete(staging);
            }
        }
    }
}

internal static class HardLinks
{
    /// <summary>Test seam: forces the copy fallback, as on a filesystem without hard links.</summary>
    internal static bool Disabled;
    public static bool TryCreate(string link,string existing)
    {
        if(Disabled||!OperatingSystem.IsWindows())return false;
        // The source must be an ordinary file, never a link, at the moment the new name is created.
        try {if((File.GetAttributes(existing)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)return false;}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){return false;}
        return CreateHardLinkW(link,existing,0);
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    [return:System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    static extern bool CreateHardLinkW(string fileName,string existingFileName,nint securityAttributes);
}

internal static class ProjectPaths
{
    public static string Output(string destination)
    {
        // Reuse established protected-root and ancestor-link checks without imposing PNG extension.
        string full=Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        CharacterStudio.Imaging.PngExport.ValidateDestination(Path.Combine(full,"project-path-check.png"));
        NoLinks(full); return full;
    }
    public static string Resolve(string root,string relative)
    {
        Relative(relative);
        string full=Path.GetFullPath(Path.Combine(root,relative));NoLinks(full);return full;
    }
    public static void Relative(string relative)
    {
        if(string.IsNullOrEmpty(relative)||relative.Length>240||relative.Contains('\\')||relative.Contains(':')||Path.IsPathRooted(relative))
            throw new AcsFormatException("project-path","Asset path must be a safe relative slash path.");
        foreach(string part in relative.Split('/'))
        {
            if(part.Length==0||part is "." or ".."||part.Any(c=>c<32||"<>\"|?*".Contains(c))||part.EndsWith('.')||part.EndsWith(' ')||CharacterStudio.Imaging.PngExport.Sanitize(part)!=part)
                throw new AcsFormatException("project-path","Unsafe project path component: "+part);
        }
    }
    public static void NoLinks(string path)
    {
        for(string? at=Path.GetFullPath(path);at!=null;at=Path.GetDirectoryName(at))NotLink(at);
    }
    internal static void NotLink(string at)
    {
        try { if((File.GetAttributes(at)&FileAttributes.ReparsePoint)!=0) throw LinkError(); }
        catch(FileNotFoundException) { } catch(DirectoryNotFoundException) { }
    }
    internal static AcsFormatException LinkError()=>new("project-path","Project paths cannot cross symbolic links or junctions.");

    /// <summary>
    /// The same "no link on any component" rule as <see cref="NoLinks"/> for many paths under one root
    /// within one operation. The root and its ancestors are checked once; every directory under the root
    /// is checked the first time a path passes through it, and the leaf is checked on every call (before
    /// it is opened, as before). <see cref="Recheck"/> repeats the root walk and every directory check, so
    /// a directory replaced by a link while the operation ran is still refused at its end.
    /// </summary>
    internal sealed class LinkGuard
    {
        readonly string root;
        readonly HashSet<string> directories=new(OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal);
        public LinkGuard(string root){this.root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));NoLinks(this.root);}
        public string Root=>root;
        public void Check(string path)=>Check(path,true);
        /// <summary>Checks only the directories above <paramref name="path"/>, for a leaf that is opened without following links or created new.</summary>
        public void CheckParents(string path)=>Check(path,false);
        void Check(string path,bool leaf)
        {
            string full=Path.GetFullPath(path);if(leaf)NotLink(full);
            string? at=Path.GetDirectoryName(full);
            var pending=new List<string>();
            lock(directories)
            {
                for(;at!=null&&!string.Equals(at,root,OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal);at=Path.GetDirectoryName(at))
                {if(directories.Contains(at))break;pending.Add(at);}
            }
            // A path outside the root gets the full ancestor walk.
            if(at==null){if(leaf)NoLinks(full);else if(Path.GetDirectoryName(full) is {} parent)NoLinks(parent);return;}
            foreach(string directory in pending)NotLink(directory);
            lock(directories)foreach(string directory in pending)directories.Add(directory);
        }
        public void Recheck()
        {
            NoLinks(root);string[] known;lock(directories)known=directories.ToArray();
            foreach(string directory in known)NotLink(directory);
        }
    }
}

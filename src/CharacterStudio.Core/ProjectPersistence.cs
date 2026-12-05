using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.Core;

public enum ProjectSaveCheckpoint { Staging, Staged, Validated, BeforeBackupRename, AfterBackupRename, AfterPublication, BeforeJournalCleanup, BeforeBackupCleanup }

/// <summary>Outcome of <see cref="ProjectPersistence.Save"/>.</summary>
/// <param name="Changed">True once the new generation is published and verified at the active path (the save is committed).</param>
/// <param name="Revision">Revision of the active generation after the call.</param>
/// <param name="BackupDirectory">
/// The previous generation when it is still on disk after a committed save: retained because final cleanup was interrupted,
/// the generation changed after the save, or its removal could not complete. Null after a clean save, whose previous
/// generation is removed once the new generation is verified and the recovery journal is deleted.
/// </param>
/// <param name="Warning">Set when a committed save could not finish cleanup; it names what was retained.</param>
public sealed record ProjectSaveResult(bool Changed,string Revision,string? BackupDirectory,string? Warning);

/// <summary>
/// Recoverable same-volume directory publication. Each individual rename is atomic on ordinary
/// local filesystems; the two renames together are not a filesystem transaction. The journal and
/// retained previous generation cover process failure, not arbitrary power-loss metadata ordering.
/// A successful save removes its own previous generation and lock file; a failed or interrupted save keeps the
/// journal, previous generation and staging exactly as recovery needs them.
/// </summary>
public static class ProjectPersistence
{
    sealed record Journal(int Version,string Directory,string Transaction,string PreviousRevision,string NewRevision);
    const int MaxEntries=100_000;
    /// <summary>Diagnostics only (benchmark harness): called with a phase name as each Save phase ends.</summary>
    internal static Action<string>? PhaseEnded;
    static void Phase(string name)=>PhaseEnded?.Invoke(name);
    const long MaxTreeBytes=2L*1024*1024*1024;
    static StringComparison PathComparison=>OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;

    public static string JournalPath(string directory)
    {
        string root=Normalize(directory),parent=Path.GetDirectoryName(root)??throw new IOException("A project cannot be the filesystem root.");
        string identity=OperatingSystem.IsWindows()?root.ToUpperInvariant():root;
        string key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return Path.Combine(parent,".agentstudio-save-"+key+".json");
    }

    static string Normalize(string directory)=>Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));

    internal static IReadOnlyList<(string Relative,bool Directory)> Entries(string root,CancellationToken cancellation=default,ProjectPaths.LinkGuard? links=null)
    {
        links??=new(root);
        if(!Directory.Exists(root))throw new DirectoryNotFoundException("Project directory is missing: "+root);
        var entries=new List<(string,bool)>();var pending=new Stack<(string,int)>();pending.Push((root,0));
        while(pending.TryPop(out var item))
        {
            cancellation.ThrowIfCancellationRequested();
            if(item.Item2>64)throw new IOException("Project directory nesting exceeds the save policy.");
            links.Check(item.Item1);
            foreach(string path in Directory.EnumerateFileSystemEntries(item.Item1))
            {
                cancellation.ThrowIfCancellationRequested();
                // The entry's own attributes decide link refusal; its ancestors are the root (checked by the
                // guard) and directories already accepted by this walk.
                var attributes=File.GetAttributes(path);
                if((attributes&FileAttributes.ReparsePoint)!=0)throw ProjectPaths.LinkError();
                bool isDirectory=(attributes&FileAttributes.Directory)!=0;
                entries.Add((Path.GetRelativePath(root,path).Replace('\\','/'),isDirectory));
                if(entries.Count>MaxEntries)throw new IOException("Project tree exceeds the save entry limit.");
                if(isDirectory)pending.Push((path,item.Item2+1));
            }
        }
        return entries.OrderBy(e=>e.Item1,StringComparer.Ordinal).ToArray();
    }

    /// <summary>One bounded pass over a project tree: its revision, its entry list and, when requested, the exact bytes of the files that were hashed.</summary>
    internal sealed class TreeScan
    {
        internal required string Root { get; init; }
        internal required string Revision { get; init; }
        internal required IReadOnlyList<(string Relative,bool Directory)> Entries { get; init; }
        internal Dictionary<string,byte[]>? Files { get; init; }
        internal Dictionary<string,long>? Present { get; init; }

        /// <summary>Serves <see cref="ProjectDocument.OpenCore"/> from the scanned bytes, with the same outcomes as reading the files.</summary>
        internal byte[] Read(string relative,long maximum)
        {
            if(Files!.TryGetValue(relative,out var data))
            {
                if(data.LongLength>maximum)throw new AcsFormatException("project-limit","File exceeds project policy: "+Path.GetFileName(relative));
                return data;
            }
            if(Present!.TryGetValue(relative,out long length))
            {
                if(length<0)throw new UnauthorizedAccessException("Access to the path '"+Path.Combine(Root,relative)+"' is denied.");
                throw new AcsFormatException("project-limit","File exceeds project policy: "+Path.GetFileName(relative));
            }
            throw new FileNotFoundException("Could not find file '"+Path.Combine(Root,relative)+"'.");
        }
    }

    /// <summary>Full bounded regular tree identity, including unused/hidden entries and empty directories.</summary>
    public static string CaptureRevision(string directory,CancellationToken cancellation=default)=>Scan(directory,null,cancellation).Revision;

    /// <summary>
    /// Reads, hashes and validates a generation in one pass. The returned document was validated from
    /// exactly the bytes that produced the returned revision.
    /// </summary>
    internal static (ProjectDocument Document,TreeScan Scan) ReadVerified(string directory,ProjectLimits? policy,CancellationToken cancellation,string? expectedRevision=null,string? mismatch=null)
    {
        var limits=policy??new();
        var scan=Scan(directory,limits,cancellation);
        if(expectedRevision!=null&&scan.Revision!=expectedRevision)throw new IOException(mismatch);
        return (ProjectDocument.OpenCore(scan.Root,limits,cancellation,scan.Read),scan);
    }

    static StringComparer PathComparer=>OperatingSystem.IsWindows()?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal;

    static TreeScan Scan(string directory,ProjectLimits? keep,CancellationToken cancellation)
    {
        string root=Normalize(directory);long bytes=0;
        using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var links=new ProjectPaths.LinkGuard(root);
        // Hidden can be inferred from a dot-prefixed generation name on Unix, so it is not root identity.
        digest.AppendData(BitConverter.GetBytes((int)(File.GetAttributes(root)&~FileAttributes.Hidden)));
        if(OperatingSystem.IsWindows())digest.AppendData(BitConverter.GetBytes(Directory.GetCreationTimeUtc(root).Ticks));
        digest.AppendData(Encoding.UTF8.GetBytes(ProjectSaveMetadata.Identity(root)));
        var entries=Entries(root,cancellation,links);
        HashSet<string>? wanted=null;byte[]? manifest=null;long cap=0;
        if(keep!=null)
        {
            // Only manifest-referenced files are retained, within the same per-file bounds OpenCore applies.
            cap=Math.Max(keep.BlobBytes,keep.ManifestBytes);
            wanted=new(PathComparer){ProjectStore.ManifestName};
            if(entries.Any(e=>!e.Directory&&PathComparer.Equals(e.Relative,ProjectStore.ManifestName)))
            {
                manifest=ReadSmall(Path.Combine(root,ProjectStore.ManifestName),keep.ManifestBytes,links);
                if(manifest!=null)
                    try {foreach(var b in ProjectValidation.Blobs(JsonSerializer.Deserialize<CharacterProject>(manifest,ProjectStore.Json)!))wanted.Add(b.Path);}
                    catch(Exception ex)when(ex is JsonException or NullReferenceException or ArgumentNullException or NotSupportedException or InvalidOperationException){}
            }
        }
        var parts=new byte[entries.Count][];var kept=keep==null?null:new byte[]?[entries.Count];
        ProjectParallel.For(entries.Count,cancellation,i=>
        {
            var entry=entries[i];string path=Path.Combine(root,entry.Relative);
            using var part=new MemoryStream();
            byte[] name=Encoding.UTF8.GetBytes(entry.Relative);
            part.Write(BitConverter.GetBytes(name.Length));part.Write(name);
            part.WriteByte((byte)(entry.Directory?1:0));
            if(entry.Directory)
            {
                links.Check(path);
                part.Write(Encoding.UTF8.GetBytes(ProjectSaveMetadata.Identity(path)));
                part.Write(BitConverter.GetBytes((int)File.GetAttributes(path)));parts[i]=part.ToArray();return;
            }
            FileStream input;long length,write;FileAttributes attributes;
            if(OperatingSystem.IsWindows())
            {
                // Opened without following a link; the handle itself must not be a reparse point.
                links.CheckParents(path);input=ProjectFileHandles.OpenNoFollow(path);
                try
                {
                    (length,write,attributes)=ProjectFileHandles.Info(input);
                    if((attributes&FileAttributes.ReparsePoint)!=0)throw ProjectPaths.LinkError();
                    part.Write(Encoding.UTF8.GetBytes(ProjectFileHandles.Identity(input)));
                }
                catch{input.Dispose();throw;}
            }
            else
            {
                links.Check(path);part.Write(Encoding.UTF8.GetBytes(ProjectSaveMetadata.Identity(path)));
                input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,1,FileOptions.SequentialScan);
                var before=new FileInfo(path);length=input.Length;write=before.LastWriteTimeUtc.Ticks;attributes=before.Attributes;
            }
            using var _=input;
            if(Interlocked.Add(ref bytes,length)>MaxTreeBytes)throw new IOException("Project tree exceeds the save byte limit.");
            part.Write(BitConverter.GetBytes(length));part.Write(BitConverter.GetBytes(write));
            part.Write(BitConverter.GetBytes((int)attributes));
            byte[]? data=wanted!=null&&wanted.Contains(entry.Relative)&&length<=cap?new byte[length]:null;
            if(data!=null)
            {
                int at=0,read;
                while(at<data.Length&&(read=input.Read(data,at,Math.Min(data.Length-at,1<<20)))!=0){cancellation.ThrowIfCancellationRequested();at+=read;}
                if(at!=data.Length||input.ReadByte()!=-1)throw new IOException("Project changed while its revision was being read. Retry or use Save As.");
                part.Write(SHA256.HashData(data));
            }
            else
            {
                using var fileDigest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                byte[] buffer=new byte[64*1024];int read;long total=0;
                while((read=input.Read(buffer))!=0){cancellation.ThrowIfCancellationRequested();fileDigest.AppendData(buffer,0,read);total+=read;}
                if(total!=length)throw new IOException("Project changed while its revision was being read. Retry or use Save As.");
                part.Write(fileDigest.GetHashAndReset());
            }
            // Size and write time again after reading: an in-place write during the read is refused.
            var (afterLength,afterWrite)=OperatingSystem.IsWindows()?Pair(ProjectFileHandles.Info(input)):Pair(new FileInfo(path));
            if(afterLength!=length||afterWrite!=write)
                throw new IOException("Project changed while its revision was being read. Retry or use Save As.");
            parts[i]=part.ToArray();if(kept!=null)kept[i]=data;
        });
        foreach(byte[] part in parts)digest.AppendData(part);
        // A directory replaced by a link while the pass ran is refused, as the per-file ancestor walk did.
        links.Recheck();
        Dictionary<string,byte[]>? files=null;Dictionary<string,long>? present=null;
        if(kept!=null)
        {
            files=new(PathComparer);present=new(PathComparer);
            for(int i=0;i<entries.Count;i++)
            {
                present.TryAdd(entries[i].Relative,entries[i].Directory?-1:0);
                if(kept[i] is {} data)files.TryAdd(entries[i].Relative,data);
            }
            // The manifest that chose the retained files must be the manifest that was hashed.
            if(manifest!=null&&(!files.TryGetValue(ProjectStore.ManifestName,out var hashed)||!hashed.AsSpan().SequenceEqual(manifest)))
                throw new IOException("Project changed while its revision was being read. Retry or use Save As.");
        }
        return new(){Root=root,Revision=Convert.ToHexString(digest.GetHashAndReset()),Entries=entries,Files=files,Present=present};
    }

    static (long,long) Pair((long Length,long WriteTicks,FileAttributes) info)=>(info.Length,info.WriteTicks);
    static (long,long) Pair(FileInfo info)=>(info.Length,info.LastWriteTimeUtc.Ticks);

    static byte[]? ReadSmall(string path,long maximum,ProjectPaths.LinkGuard links)
    {
        links.Check(path);
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(input.Length>maximum)return null;
        var data=new byte[input.Length];input.ReadExactly(data);return data;
    }

    /// <summary>
    /// Exclusive (FileShare.None) writer lock beside the project. On Windows the lock file is created with
    /// delete-on-close, so the system removes it when the last handle closes, including on process exit or crash;
    /// sharing is mandatory there, so no second opener can hold a handle to a file that is about to be removed.
    /// A lock file left by an earlier version is opened and held as before and is not deleted. Elsewhere the lock
    /// stays an advisory lock on a persistent file: unlinking a held lock file there would let two savers lock two inodes.
    /// </summary>
    static FileStream AcquireLock(string root)
    {
        string file=JournalPath(root)+".lock";ProjectPaths.NoLinks(file);
        var options=OperatingSystem.IsWindows()?FileOptions.DeleteOnClose:FileOptions.None;
        try
        {
            for(int attempt=0;;attempt++)
            {
                // Exists (held by another saver, or left by an earlier version), delete-pending or not a file: fall through.
                try {return new(file,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,1,options);}
                catch(IOException){}
                // An existing lock that nobody holds is reused unchanged; a held one is a sharing violation.
                try {return new(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None);}
                catch(FileNotFoundException)when(attempt<2){} // released between the two opens: create it again
            }
        }
        // A delete-pending lock file (its holder is closing) is reported by Windows as access denied.
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException)
        {throw new IOException("Another project save or recovery may be active. Retry after it finishes.",ex);}
    }

    /// <summary>
    /// Removes this transaction's previous generation after a committed, verified save whose journal is deleted.
    /// The generation is first renamed aside, which Windows refuses while any file in it is open, so it is kept
    /// whole in that case. It is removed only if it is still exactly the generation this save moved aside (no links,
    /// same revision); otherwise it is kept and the returned warning names it. Never throws for filesystem failures.
    /// </summary>
    static (string? Retained,string? Warning) DiscardPreviousGeneration(string backup,string discard,string revision)
    {
        const string Saved="Project was saved and verified, ";
        if(!Directory.Exists(backup))return File.Exists(backup)?(backup,Saved+"but a file now occupies its previous-generation path and was left untouched: "+backup):(null,null);
        bool moved=false;
        try
        {
            ProjectPaths.NoLinks(backup);ProjectPaths.NoLinks(discard);
            if(Directory.Exists(discard)||File.Exists(discard))return (backup,Saved+"but its cleanup path is occupied. Previous generation retained: "+backup);
            Directory.Move(backup,discard);moved=true;
            if(CaptureRevision(discard)!=revision)
            {
                Directory.Move(discard,backup);moved=false;
                return (backup,Saved+"but its previous generation changed after the save. Previous generation retained for inspection: "+backup);
            }
            Directory.Delete(discard,true);
            return (null,null);
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or AcsFormatException)
        {
            string at=moved?discard:backup;
            if(!Directory.Exists(at))return (null,null);
            return (at,Saved+"but its previous generation could not be removed ("+ex.Message+"). "+
                (moved?"Remaining previous-generation entries retained: ":"Previous generation retained: ")+at);
        }
    }

    static string Generation(string root,string transaction,bool backup)=>Path.Combine(Path.GetDirectoryName(root)!,".agentstudio-save-"+(backup?"backup-":"stage-")+transaction);
    static string Discarded(string root,string transaction)=>Path.Combine(Path.GetDirectoryName(root)!,".agentstudio-save-discard-"+transaction);
    static bool IsRevision(string? revision)=>revision is {Length:64}&&revision.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    static Journal ReadJournal(string root)
    {
        string path=JournalPath(root);ProjectPaths.NoLinks(path);
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(file.Length>16*1024)throw new IOException("Save recovery journal exceeds its bounded format.");
        Journal? journal;
        try {journal=JsonSerializer.Deserialize<Journal>(file);}
        catch(JsonException ex){throw new IOException("Save recovery journal is malformed; no project data was changed.",ex);}
        if(journal==null||journal.Version!=1||!string.Equals(root,journal.Directory,PathComparison)||
            !Guid.TryParseExact(journal.Transaction,"N",out _)||!IsRevision(journal.PreviousRevision)||!IsRevision(journal.NewRevision))
            throw new IOException("Save recovery journal is foreign or invalid; no project data was changed.");
        return journal;
    }

    /// <summary>Full standalone validation of a generation that this process has not validated yet (recovery).</summary>
    static void CheckGeneration(string directory,string revision,CancellationToken cancellation=default)
    {
        _=ReadVerified(directory,null,cancellation,revision,"A save generation changed externally: "+directory);
        if(CaptureRevision(directory,cancellation)!=revision)throw new IOException("A save generation changed during validation: "+directory);
    }

    /// <summary>
    /// Confirms a generation is still byte-for-byte the tree that was validated earlier in the same save.
    /// The revision covers every name, kind, byte, length, write time, attribute and security descriptor,
    /// and validation reads only names and bytes, so an equal revision means re-validation would repeat an
    /// identical computation on identical input.
    /// </summary>
    static void CheckRevision(string directory,string revision,string message,CancellationToken cancellation=default)
    {
        if(CaptureRevision(directory,cancellation)!=revision)throw new IOException(message);
    }

    /// <summary>Restores a verified previous generation if publication was interrupted between renames.</summary>
    public static string? Recover(string directory)
    {
        string root=Normalize(directory);
        if(!File.Exists(JournalPath(root)))return null;
        // Read-only reference inputs must never acquire a save lock or be mutated by automatic recovery.
        ProjectPaths.Output(root);
        using var writerLock=AcquireLock(root);
        return RecoverCore(root);
    }

    static string? RecoverCore(string root)
    {
        string journalPath=JournalPath(root);
        if(!File.Exists(journalPath))return null;
        var journal=ReadJournal(root);string stage=Generation(root,journal.Transaction,false),backup=Generation(root,journal.Transaction,true);
        ProjectPaths.NoLinks(stage);ProjectPaths.NoLinks(backup);ProjectPaths.NoLinks(root);
        if(Directory.Exists(root))
        {
            string current=CaptureRevision(root);
            if(current!=journal.PreviousRevision&&current!=journal.NewRevision)
                throw new IOException("Project recovery conflict: active directory changed externally. Active data, backup and staging were preserved. Use Save As after inspecting "+backup);
            CheckGeneration(root,current);
            if(Directory.Exists(backup))CheckGeneration(backup,journal.PreviousRevision);
            // An unpublished stage is not authority over a valid active generation. Retain even
            // incomplete/corrupted staging for inspection rather than blocking the usable project.
            if(current==journal.NewRevision&&Directory.Exists(stage))CheckGeneration(stage,journal.NewRevision);
            File.Delete(journalPath);
            return current==journal.NewRevision?"Recovered a completed save. Previous generation retained: "+backup:
                "Recovered the previous project. Unpublished staging retained: "+stage;
        }
        if(File.Exists(root))throw new IOException("Project recovery conflict: a file occupies the active directory path. Backup and staging were preserved.");
        if(!Directory.Exists(backup))throw new IOException("Project recovery requires inspection: active and previous generation are missing. Staging retained: "+stage);
        CheckGeneration(backup,journal.PreviousRevision);
        Directory.Move(backup,root);
        File.Delete(journalPath);
        return "Restored the previous project after an interrupted save. Unpublished staging retained: "+stage;
    }

    static void RequireOwnedProjectEntries(ProjectDocument current,IReadOnlyList<(string Relative,bool Directory)> entries)
    {
        var files=ProjectValidation.Blobs(current.Model).Select(b=>b.Path).ToHashSet(StringComparer.Ordinal);
        files.Add(ProjectStore.ManifestName);files.Add("decompile-report.json");
        var directories=new HashSet<string>(StringComparer.Ordinal);
        foreach(string file in files)
        {
            string? folder=Path.GetDirectoryName(file.Replace('/',Path.DirectorySeparatorChar));
            while(!string.IsNullOrEmpty(folder)){directories.Add(folder.Replace('\\','/'));folder=Path.GetDirectoryName(folder);}
        }
        foreach(var entry in entries)
            if(!(entry.Directory?directories:files).Contains(entry.Relative))
                throw new IOException("Project contains an unrecognized file or directory ("+entry.Relative+"). Save As to a new folder instead; no existing files were replaced.");
    }

    /// <summary>
    /// Blobs whose path, size, hash and bytes are unchanged from the active generation that was just validated.
    /// They are staged as hard links to the active files instead of being rewritten. The staged generation is
    /// still read, hashed and validated in full before anything is renamed, so a link to a file that changed
    /// after this comparison is refused exactly like a wrong written file.
    /// </summary>
    static Dictionary<string,string> UnchangedBlobSources(ProjectDocument current,ProjectDocument snapshot,string root)
    {
        var previous=new Dictionary<string,ProjectBlob>(StringComparer.Ordinal);
        foreach(var b in ProjectValidation.Blobs(current.Model))previous.TryAdd(b.Path,b);
        var sources=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var b in ProjectValidation.Blobs(snapshot.Model))
            if(previous.TryGetValue(b.Path,out var old)&&old.Bytes==b.Bytes&&old.Sha256==b.Sha256&&
                current.TryBlob(b.Path,out var before)&&snapshot.TryBlob(b.Path,out var after)&&before.SequenceEqual(after))
                sources[b.Path]=Path.Combine(root,b.Path.Replace('/',Path.DirectorySeparatorChar));
        return sources;
    }

    static bool SameData(ProjectDocument a,ProjectDocument b)=>
        JsonSerializer.SerializeToUtf8Bytes(a.Model,ProjectStore.Json).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(b.Model,ProjectStore.Json));

    public static ProjectSaveResult Save(ProjectDocument snapshot,string directory,string expectedRevision,CancellationToken cancellation=default,Action<ProjectSaveCheckpoint>? checkpoint=null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        string root=ProjectPaths.Output(directory);
        if(!IsRevision(expectedRevision))throw new ArgumentException("A loaded project revision is required.",nameof(expectedRevision));
        using var writerLock=AcquireLock(root);_=RecoverCore(root);
        cancellation.ThrowIfCancellationRequested();
        // One pass hashes and validates the active generation: the validated bytes are the bytes whose revision matched.
        var (current,active)=ReadVerified(root,null,cancellation,expectedRevision,"Project changed outside CharacterStudio. Existing data and current edits were preserved. Reopen it or use Save As.");
        Phase("read-verified-active");RequireOwnedProjectEntries(current,active.Entries);snapshot.Validate(cancellation);Phase("snapshot-validate");
        var originalMetadata=ProjectSaveMetadata.Validate(root,active.Entries,cancellation);Phase("metadata-active");
        if(SameData(snapshot,current))
        {
            if(CaptureRevision(root,cancellation)!=expectedRevision)throw new IOException("Project changed outside CharacterStudio. Use Save As.");
            return new(false,expectedRevision,null,null);
        }
        string transaction=Guid.NewGuid().ToString("N"),stage=Generation(root,transaction,false),backup=Generation(root,transaction,true),journalPath=JournalPath(root);
        bool journalWritten=false,oldMoved=false,published=false;string? newRevision=null;
        try
        {
            checkpoint?.Invoke(ProjectSaveCheckpoint.Staging);cancellation.ThrowIfCancellationRequested();
            snapshot.Publish(stage,cancellation,UnchangedBlobSources(current,snapshot,root),validated:true);checkpoint?.Invoke(ProjectSaveCheckpoint.Staged);Phase("publish-stage");
            // Standalone validation of the staged generation, bound to the revision every later check compares against.
            var (_,staged)=ReadVerified(stage,null,cancellation);newRevision=staged.Revision;Phase("read-verified-stage");
            ProjectSaveMetadata.RequireEquivalent(originalMetadata,ProjectSaveMetadata.Validate(stage,staged.Entries,cancellation));
            Phase("metadata-stage");checkpoint?.Invoke(ProjectSaveCheckpoint.Validated);cancellation.ThrowIfCancellationRequested();
            if(CaptureRevision(root,cancellation)!=expectedRevision)throw new IOException("Project changed outside CharacterStudio during staging. Existing data and current edits were preserved. Use Save As.");
            if(Directory.Exists(backup)||File.Exists(backup))throw new IOException("Save backup path already exists; existing data was not replaced.");
            var journal=new Journal(1,root,transaction,expectedRevision,newRevision);
            ProjectPaths.NoLinks(journalPath);
            using(var file=new FileStream(journalPath,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {JsonSerializer.Serialize(file,journal);file.Flush(true);}
            journalWritten=true;Phase("revision-active+journal");
            checkpoint?.Invoke(ProjectSaveCheckpoint.BeforeBackupRename);cancellation.ThrowIfCancellationRequested();
            ProjectPaths.NoLinks(root);ProjectPaths.NoLinks(backup);ProjectPaths.NoLinks(stage);
            CheckRevision(stage,newRevision,"A save generation changed externally: "+stage,cancellation);
            _=ProjectSaveMetadata.Validate(root,Entries(root,cancellation),cancellation);
            ProjectSaveMetadata.RequireEquivalent(originalMetadata,ProjectSaveMetadata.Validate(stage,Entries(stage,cancellation),cancellation));
            if(CaptureRevision(root,cancellation)!=expectedRevision)
                throw new IOException("Project changed outside CharacterStudio before commit. Existing data and current edits were preserved. Use Save As.");
            Phase("pre-commit-checks");Directory.Move(root,backup);oldMoved=true;
            CheckRevision(backup,expectedRevision,"A save generation changed externally: "+backup);
            checkpoint?.Invoke(ProjectSaveCheckpoint.AfterBackupRename);cancellation.ThrowIfCancellationRequested();
            CheckRevision(stage,newRevision,"A save generation changed externally: "+stage,cancellation);
            _=ProjectSaveMetadata.Validate(backup,Entries(backup,cancellation),cancellation);
            ProjectSaveMetadata.RequireEquivalent(originalMetadata,ProjectSaveMetadata.Validate(stage,Entries(stage,cancellation),cancellation));
            Phase("post-backup-checks");Directory.Move(stage,root);published=true;
            checkpoint?.Invoke(ProjectSaveCheckpoint.AfterPublication);
            CheckRevision(root,newRevision,"A save generation changed externally: "+root);
            checkpoint?.Invoke(ProjectSaveCheckpoint.BeforeJournalCleanup);
            File.Delete(journalPath);Phase("post-publication-check");
            // The transaction is closed: recovery no longer needs the previous generation.
            checkpoint?.Invoke(ProjectSaveCheckpoint.BeforeBackupCleanup);
            var (retained,warning)=DiscardPreviousGeneration(backup,Discarded(root,transaction),expectedRevision);Phase("backup-cleanup");
            return new(true,newRevision,retained,warning);
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or OperationCanceledException or AcsFormatException or JsonException)
        {
            if(published)
            {
                // Publication is the point of no return. Never call a committed save "cancelled".
                try {CheckRevision(root,newRevision!,"A save generation changed externally: "+root);}
                catch(Exception validation)when(validation is IOException or UnauthorizedAccessException or AcsFormatException or JsonException)
                {throw new IOException("Save publication completed but its final state could not be verified. Current edits remain unsaved in memory; previous generation retained at "+backup,validation);}
                return new(true,newRevision!,backup,"Project was saved and verified, but final cleanup was interrupted: "+ex.Message+" Previous generation retained: "+backup);
            }
            if(oldMoved)
            {
                if(Directory.Exists(root)||File.Exists(root))
                    throw new IOException("Save did not publish: another entry now occupies the active path. It was not overwritten. Previous loadable project retained at "+backup+"; recovery journal retained.",ex);
                // Restore the exact moved tree even if a noncooperating writer changed it in the
                // final check/rename interval. Refusing restoration on a hash mismatch would leave
                // the active path absent and strand that writer's updates in our backup.
                try {ProjectPaths.NoLinks(backup);ProjectPaths.NoLinks(root);Directory.Move(backup,root);}
                catch(Exception rollback)when(rollback is IOException or UnauthorizedAccessException or AcsFormatException or JsonException)
                {throw new IOException("Save did not publish and automatic restoration could not complete. Previous project retained at "+backup+"; recovery journal retained.",rollback);}
            }
            if(journalWritten&&File.Exists(journalPath))File.Delete(journalPath);
            // Completed unpublished staging is deliberately retained for inspection, never recursively removed.
            throw;
        }
    }
}

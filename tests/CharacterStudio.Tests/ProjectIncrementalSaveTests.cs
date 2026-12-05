using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

/// <summary>Incremental same-folder Save: unchanged blobs are staged as hard links, changed ones are written.</summary>
public sealed class ProjectIncrementalSaveTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-incremental-links-"+Guid.NewGuid().ToString("N"));
    readonly string project;

    public ProjectIncrementalSaveTests()
    {
        Directory.CreateDirectory(root);string source=Path.Combine(root,"fixture.acs");File.WriteAllBytes(source,ProjectFixture.Create());
        project=Path.Combine(root,"project");ProjectStore.Decompile(source,project);
    }
    public void Dispose(){HardLinks.Disabled=false;Directory.Delete(root,true);}

    [StructLayout(LayoutKind.Sequential,Pack=4)]
    struct FileInformation{public uint Attributes;public long Created,Accessed,Written;public uint Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;}
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetFileInformationByHandle(SafeFileHandle file,out FileInformation information);
    static (uint Links,ulong Id) Identity(string path)
    {
        using var handle=File.OpenHandle(path);Assert.True(GetFileInformationByHandle(handle,out var info));
        return (info.Links,((ulong)info.IndexHigh<<32)|info.IndexLow);
    }

    static ProjectDocument EditDuration(string directory,ushort ticks)
    {
        var document=ProjectDocument.Open(directory);document.Model.Animations[0].Frames[1].DurationTicks=ticks;return document;
    }

    /// <summary>Replaces the first image's indices with different bytes (a real blob change).</summary>
    /// <summary>Replaces the first sound with new PCM bytes (a real blob change).</summary>
    static ProjectDocument EditSound(string directory)
    {
        var document=ProjectDocument.Open(directory);document.ReplaceSoundPcm(document.Model.Sounds[0].Id,AudioTests.Pcm(8000));return document;
    }

    static IEnumerable<ProjectBlob> Blobs(ProjectDocument d)=>d.Model.Images.SelectMany(i=>new[]{i.Original,i.Indices}).Concat(d.Model.Sounds.Select(s=>s.Original)).Concat(d.Model.Opaque.Select(o=>o.Data));

    /// <summary>
    /// Saves and runs <paramref name="inspect"/> on the previous generation at the last point it exists: a successful save
    /// removes it after commit (removing its links leaves the shared active files intact, which the callers assert).
    /// </summary>
    ProjectSaveResult SaveInspectingPrevious(ProjectDocument document,string revision,Action<string> inspect)
    {
        bool inspected=false;
        var result=ProjectPersistence.Save(document.Snapshot(),project,revision,checkpoint:point=>
        {
            if(point!=ProjectSaveCheckpoint.BeforeBackupCleanup)return;
            inspect(Assert.Single(Directory.GetDirectories(root,".agentstudio-save-backup-*")));inspected=true;
        });
        Assert.True(inspected);Assert.True(result.Changed);Assert.Null(result.Warning);Assert.Null(result.BackupDirectory);
        Assert.Empty(Directory.GetFileSystemEntries(root,".agentstudio-save-*"));
        Assert.Equal(result.Revision,ProjectPersistence.CaptureRevision(project));
        return result;
    }

    [Fact] public void UnchangedBlobsAreSharedChangedManifestIsNewAndBackupStaysExact()
    {
        if(!OperatingSystem.IsWindows())return;
        var before=ProjectDocument.Open(project);var document=EditDuration(project,42);
        var ids=new Dictionary<string,ulong>();
        SaveInspectingPrevious(document,document.OriginRevision,previous=>
        {
            var active=ProjectDocument.Open(project);var backup=ProjectDocument.Open(previous);
            Assert.Equal(42,active.Model.Animations[0].Frames[1].DurationTicks);Assert.Equal(5,backup.Model.Animations[0].Frames[1].DurationTicks);
            foreach(var blob in Blobs(active))
            {
                string a=Path.Combine(project,blob.Path),b=Path.Combine(previous,blob.Path);
                Assert.Equal(Identity(b).Id,Identity(a).Id);Assert.True(Identity(a).Links>=2);ids[a]=Identity(a).Id;
                Assert.Equal(before.ReadBlob(blob),File.ReadAllBytes(a));
            }
            string manifest=ProjectStore.ManifestName;
            Assert.NotEqual(Identity(Path.Combine(previous,manifest)).Id,Identity(Path.Combine(project,manifest)).Id);
            Assert.Equal(1u,Identity(Path.Combine(project,manifest)).Links);
        });
        // Removing the previous generation drops only its links: the shared active files keep their identity and bytes.
        foreach(var blob in Blobs(ProjectDocument.Open(project)))
        {
            string a=Path.Combine(project,blob.Path);
            Assert.Equal(ids[a],Identity(a).Id);Assert.Equal(1u,Identity(a).Links);Assert.Equal(before.ReadBlob(blob),File.ReadAllBytes(a));
        }
    }

    [Fact] public void ChangedBlobIsWrittenAsANewFileAndOldBytesStayInTheBackup()
    {
        if(!OperatingSystem.IsWindows())return;
        var original=ProjectDocument.Open(project);var document=EditSound(project);var changed=document.Model.Sounds[0].Original;
        string active=Path.Combine(project,changed.Path);
        SaveInspectingPrevious(document,document.OriginRevision,backup=>
        {
            string previous=Path.Combine(backup,original.Model.Sounds[0].Original.Path);
            Assert.NotEqual(Identity(previous).Id,Identity(active).Id);
            Assert.Equal(original.ReadBlob(original.Model.Sounds[0].Original),File.ReadAllBytes(previous));
            Assert.Equal(original.Model.Sounds[0].Original.Sha256,ProjectDocument.Open(backup).Model.Sounds[0].Original.Sha256);
        });
        Assert.Equal(document.ReadBlob(changed),File.ReadAllBytes(active));
        Assert.Equal(document.Model.Sounds[0].Original.Sha256,ProjectDocument.Open(project).Model.Sounds[0].Original.Sha256);
    }

    [Fact] public void RepeatedSavesKeepEveryGenerationLoadableWithItsOwnDataUntilCommitted()
    {
        int ticks=5;var document=ProjectDocument.Open(project);string revision=document.OriginRevision;
        for(int i=0;i<4;i++)
        {
            int expected=ticks;
            document.Model.Animations[0].Frames[1].DurationTicks=(ushort)(ticks=40+i);
            revision=SaveInspectingPrevious(document,revision,previous=>
            {
                var generation=ProjectDocument.Open(previous);var reference=ProjectDocument.Open(project);
                Assert.Equal(expected,generation.Model.Animations[0].Frames[1].DurationTicks);
                foreach(var blob in Blobs(generation))Assert.Equal(reference.ReadBlob(blob),generation.ReadBlob(blob));
            }).Revision;
        }
        Assert.Equal(43,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
    }

    [Fact] public void LinkFallbackWritesIndependentFilesWithTheSameResult()
    {
        HardLinks.Disabled=true;var document=EditDuration(project,42);
        SaveInspectingPrevious(document,document.OriginRevision,previous=>
        {
            if(OperatingSystem.IsWindows())
                foreach(var blob in Blobs(document))
                    Assert.NotEqual(Identity(Path.Combine(previous,blob.Path)).Id,Identity(Path.Combine(project,blob.Path)).Id);
        });
        Assert.Equal(42,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
    }

    [Fact] public void LinkSourcesThatAreNotOrdinaryFilesAreNeverLinked()
    {
        string target=Path.Combine(root,"link-target");
        Assert.False(HardLinks.TryCreate(target,Path.Combine(root,"missing.bin")));
        Assert.False(HardLinks.TryCreate(target,project));
        Assert.False(File.Exists(target));
    }

    [Theory] [InlineData(ProjectSaveCheckpoint.Staging)] [InlineData(ProjectSaveCheckpoint.Staged)] [InlineData(ProjectSaveCheckpoint.Validated)]
    public void InPlaceExternalBlobWriteDuringSaveIsRefusedAndPreserved(ProjectSaveCheckpoint when)
    {
        var document=EditDuration(project,42);string blob=Path.Combine(project,document.Model.Images[0].Original.Path);byte[]? external=null;
        byte[] manifest=File.ReadAllBytes(Path.Combine(project,ProjectStore.ManifestName));
        Assert.ThrowsAny<Exception>(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,checkpoint:point=>
        {
            if(point!=when)return;
            // An external tool rewriting an active blob in place also changes any staged link to it.
            using(var file=new FileStream(blob,FileMode.Open,FileAccess.ReadWrite)){file.Position=0;int b=file.ReadByte();file.Position=0;file.WriteByte((byte)(b^0xFF));}
            external=File.ReadAllBytes(blob);
        }));
        Assert.Equal(external,File.ReadAllBytes(blob));
        Assert.Equal(manifest,File.ReadAllBytes(Path.Combine(project,ProjectStore.ManifestName)));
        Assert.False(File.Exists(ProjectPersistence.JournalPath(project)));
        Assert.Empty(Directory.GetDirectories(root,".agentstudio-save-backup-*"));
    }

    [Fact] public void CrashAfterBackupRenameRecoversThePreviousGenerationWithLinkedBlobsIntact()
    {
        var original=ProjectDocument.Open(project);var document=EditDuration(project,42);
        Assert.Throws<InvalidProgramException>(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,
            checkpoint:point=>{if(point==ProjectSaveCheckpoint.AfterBackupRename)throw new InvalidProgramException("simulated crash");}));
        var recovered=ProjectDocument.Open(project);Assert.NotNull(recovered.RecoveryNotice);
        Assert.Equal(5,recovered.Model.Animations[0].Frames[1].DurationTicks);
        foreach(var blob in Blobs(recovered))Assert.Equal(original.ReadBlob(blob),recovered.ReadBlob(blob));
        // The retained unpublished stage shares those blobs and is still intact for inspection.
        string stage=Assert.Single(Directory.GetDirectories(root,".agentstudio-save-stage-*"));
        Assert.Equal(42,ProjectDocument.Open(stage).Model.Animations[0].Frames[1].DurationTicks);
    }
}

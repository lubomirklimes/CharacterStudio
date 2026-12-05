using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public sealed class ProjectPersistenceTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-persistence-"+Guid.NewGuid().ToString("N"));
    readonly string project;
    public ProjectPersistenceTests()
    {
        Directory.CreateDirectory(root);string source=Path.Combine(root,"fixture.acs");File.WriteAllBytes(source,ProjectFixture.Create());
        project=Path.Combine(root,"project");ProjectStore.Decompile(source,project);
    }
    public void Dispose()=>Directory.Delete(root,true);
    ProjectDocument Edited()
    {
        var document=ProjectDocument.Open(project);document.Model.Animations[0].Frames[1].DurationTicks=42;return document;
    }

    /// <summary>Save artifacts beside the project: journal, lock, staging, previous and discarded generations.</summary>
    string[] SaveArtifacts()=>Directory.GetFileSystemEntries(root,".agentstudio-save-*");

    /// <summary>
    /// Retention of the previous generation after a successful save is no longer a feature: it is moved aside while the
    /// transaction is open (and inspected here at the last checkpoint that still has it), then removed once committed.
    /// </summary>
    [Fact] public void SameFolderSavePublishesIndependentSnapshotAndRemovesPreviousGenerationAfterCommit()
    {
        var document=Edited();var snapshot=document.Snapshot();string? previous=null;int previousTicks=0;
        var saved=ProjectPersistence.Save(snapshot,project,document.OriginRevision,checkpoint:point=>
        {
            if(point!=ProjectSaveCheckpoint.BeforeBackupCleanup)return;
            previous=Assert.Single(Directory.GetDirectories(root,".agentstudio-save-backup-*"));
            previousTicks=ProjectDocument.Open(previous).Model.Animations[0].Frames[1].DurationTicks;
            Assert.False(File.Exists(ProjectPersistence.JournalPath(project)));
        });
        Assert.True(saved.Changed);Assert.Null(saved.Warning);Assert.Null(saved.BackupDirectory);
        Assert.Equal(5,previousTicks);Assert.False(Directory.Exists(previous));Assert.Empty(SaveArtifacts());
        Assert.Equal(42,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
        Assert.Equal(saved.Revision,ProjectPersistence.CaptureRevision(project));Assert.False(File.Exists(ProjectPersistence.JournalPath(project)));
        document.Model.Animations[0].Frames[1].DurationTicks=43;
        Assert.Equal(42,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
    }

    [Fact] public void UnchangedSaveDoesNotRewriteAnyProjectFiles()
    {
        var document=ProjectDocument.Open(project);string before=ProjectPersistence.CaptureRevision(project);
        var result=ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision);
        Assert.False(result.Changed);Assert.Null(result.BackupDirectory);Assert.Equal(before,result.Revision);
        Assert.Equal(before,ProjectPersistence.CaptureRevision(project));Assert.Empty(Directory.GetDirectories(root,".agentstudio-save-*"));
    }

    [Theory]
    [InlineData(ProjectSaveCheckpoint.Staging)] [InlineData(ProjectSaveCheckpoint.Staged)] [InlineData(ProjectSaveCheckpoint.Validated)]
    [InlineData(ProjectSaveCheckpoint.BeforeBackupRename)] [InlineData(ProjectSaveCheckpoint.AfterBackupRename)]
    public void RecoverableFailuresLeavePreviousProjectLoadableAndAppliedEditsIntact(ProjectSaveCheckpoint failing)
    {
        var document=Edited();string before=document.OriginRevision;
        Assert.Throws<IOException>(()=>ProjectPersistence.Save(document.Snapshot(),project,before,checkpoint:point=>
        {if(point==failing)throw new IOException("Injected "+point);}));
        Assert.Equal(5,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
        Assert.Equal(before,ProjectPersistence.CaptureRevision(project));Assert.Equal(42,document.Model.Animations[0].Frames[1].DurationTicks);
        Assert.False(File.Exists(ProjectPersistence.JournalPath(project)));
    }

    [Theory]
    [InlineData(ProjectSaveCheckpoint.Staging)] [InlineData(ProjectSaveCheckpoint.Staged)] [InlineData(ProjectSaveCheckpoint.Validated)]
    [InlineData(ProjectSaveCheckpoint.BeforeBackupRename)] [InlineData(ProjectSaveCheckpoint.AfterBackupRename)]
    public void CancellationBeforePublicationRestoresPreviousProject(ProjectSaveCheckpoint cancelling)
    {
        var document=Edited();using var cancellation=new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,cancellation.Token,
            point=>{if(point==cancelling)cancellation.Cancel();}));
        Assert.Equal(5,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
        Assert.Equal(document.OriginRevision,ProjectPersistence.CaptureRevision(project));
    }

    [Theory] [InlineData(ProjectSaveCheckpoint.AfterPublication)] [InlineData(ProjectSaveCheckpoint.BeforeJournalCleanup)]
    public void FailureAfterPublicationReturnsVerifiedCommittedResultWithWarning(ProjectSaveCheckpoint failing)
    {
        var document=Edited();var result=ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,checkpoint:point=>
        {if(point==failing)throw new IOException("Injected final failure");});
        Assert.True(result.Changed);Assert.Contains("saved and verified",result.Warning);
        var reopened=ProjectDocument.Open(project);Assert.Equal(42,reopened.Model.Animations[0].Frames[1].DurationTicks);
        Assert.Equal(result.Revision,reopened.OriginRevision);Assert.Contains("completed save",reopened.RecoveryNotice);
        Assert.Equal(5,ProjectDocument.Open(result.BackupDirectory!).Model.Animations[0].Frames[1].DurationTicks);
    }

    [Fact] public void CancellationAfterPublicationCannotTurnCommittedSaveIntoCancelledResult()
    {
        var document=Edited();using var cancellation=new CancellationTokenSource();
        var result=ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,cancellation.Token,
            point=>{if(point==ProjectSaveCheckpoint.AfterPublication)cancellation.Cancel();});
        Assert.True(result.Changed);Assert.True(cancellation.IsCancellationRequested);Assert.Null(result.Warning);
        Assert.Equal(42,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
    }

    sealed class SimulatedCrash : Exception;
    [Theory]
    [InlineData(ProjectSaveCheckpoint.BeforeBackupRename,5)] [InlineData(ProjectSaveCheckpoint.AfterBackupRename,5)]
    [InlineData(ProjectSaveCheckpoint.AfterPublication,42)]
    public void FreshOpenRecoversRecognizedInterruptedTransaction(ProjectSaveCheckpoint interruption,int expectedTicks)
    {
        var document=Edited();Assert.Throws<SimulatedCrash>(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,
            checkpoint:point=>{if(point==interruption)throw new SimulatedCrash();}));
        Assert.True(File.Exists(ProjectPersistence.JournalPath(project)));
        var reopened=ProjectDocument.Open(project);Assert.Equal(expectedTicks,reopened.Model.Animations[0].Frames[1].DurationTicks);
        Assert.NotNull(reopened.RecoveryNotice);Assert.False(File.Exists(ProjectPersistence.JournalPath(project)));
        Assert.Equal(reopened.OriginRevision,ProjectPersistence.CaptureRevision(project));
    }

    [Fact] public void TamperedStagedGenerationIsRejectedBeforeRenamingCurrentProject()
    {
        var document=Edited();Assert.ThrowsAny<Exception>(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,checkpoint:point=>
        {
            if(point!=ProjectSaveCheckpoint.Staged)return;
            string staged=Assert.Single(Directory.GetDirectories(root,".agentstudio-save-stage-*"));
            File.WriteAllText(Path.Combine(staged,ProjectStore.ManifestName),"{}");
        }));
        Assert.Equal(5,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
        Assert.Equal(document.OriginRevision,ProjectPersistence.CaptureRevision(project));
    }

    [Fact] public void ValidPreviousProjectCanOpenDespiteCorruptedUnpublishedStage()
    {
        var document=Edited();Assert.Throws<SimulatedCrash>(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,
            checkpoint:point=>{if(point==ProjectSaveCheckpoint.BeforeBackupRename)throw new SimulatedCrash();}));
        string stage=Assert.Single(Directory.GetDirectories(root,".agentstudio-save-stage-*"));
        File.WriteAllText(Path.Combine(stage,ProjectStore.ManifestName),"invalid staged data");
        var reopened=ProjectDocument.Open(project);
        Assert.Equal(5,reopened.Model.Animations[0].Frames[1].DurationTicks);Assert.NotNull(reopened.RecoveryNotice);
        Assert.True(Directory.Exists(stage));Assert.False(File.Exists(ProjectPersistence.JournalPath(project)));
    }

    string LockPath=>ProjectPersistence.JournalPath(project)+".lock";
    static void AssertLockReleased(string path)
    {
        // Windows removes the delete-on-close lock with its last handle; elsewhere the advisory lock file persists.
        if(OperatingSystem.IsWindows())Assert.False(File.Exists(path));
        using var probe=new FileStream(path,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose);
    }

    [Fact] public void RepeatedSuccessfulSavesLeaveNoSaveArtifacts()
    {
        var document=ProjectDocument.Open(project);string revision=document.OriginRevision;
        for(int i=0;i<3;i++)
        {
            document.Model.Animations[0].Frames[1].DurationTicks=(ushort)(40+i);
            var result=ProjectPersistence.Save(document.Snapshot(),project,revision);revision=result.Revision;
            Assert.True(result.Changed);Assert.Null(result.Warning);Assert.Null(result.BackupDirectory);
            Assert.Empty(SaveArtifacts());
            Assert.Equal(revision,ProjectPersistence.CaptureRevision(project));
        }
        var reopened=ProjectDocument.Open(project);Assert.Equal(42,reopened.Model.Animations[0].Frames[1].DurationTicks);
        Assert.Null(reopened.RecoveryNotice);Assert.Equal(revision,reopened.OriginRevision);
    }

    /// <summary>
    /// Recovery artifacts per interruption point are the same as before successful-save cleanup existed. Only the
    /// new <see cref="ProjectSaveCheckpoint.BeforeBackupCleanup"/> point (journal already deleted) keeps a previous generation
    /// without a journal. The lock is released and absent in every case.
    /// </summary>
    [Theory]
    [InlineData(ProjectSaveCheckpoint.Staging,false,false,false,5)]
    [InlineData(ProjectSaveCheckpoint.Staged,false,true,false,5)]
    [InlineData(ProjectSaveCheckpoint.Validated,false,true,false,5)]
    [InlineData(ProjectSaveCheckpoint.BeforeBackupRename,true,true,false,5)]
    [InlineData(ProjectSaveCheckpoint.AfterBackupRename,true,true,true,5)]
    [InlineData(ProjectSaveCheckpoint.AfterPublication,true,false,true,42)]
    [InlineData(ProjectSaveCheckpoint.BeforeJournalCleanup,true,false,true,42)]
    [InlineData(ProjectSaveCheckpoint.BeforeBackupCleanup,false,false,true,42)]
    public void CrashAtEachCheckpointKeepsRecoveryArtifactsAndRecovers(ProjectSaveCheckpoint interruption,bool journal,bool stage,bool backup,int ticks)
    {
        var document=Edited();
        Assert.Throws<SimulatedCrash>(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,
            checkpoint:point=>{if(point==interruption)throw new SimulatedCrash();}));
        Assert.Equal(journal,File.Exists(ProjectPersistence.JournalPath(project)));
        Assert.Equal(stage?1:0,Directory.GetDirectories(root,".agentstudio-save-stage-*").Length);
        Assert.Equal(backup?1:0,Directory.GetDirectories(root,".agentstudio-save-backup-*").Length);
        Assert.Empty(Directory.GetFileSystemEntries(root,".agentstudio-save-discard-*"));
        AssertLockReleased(LockPath);
        string? notice=ProjectPersistence.Recover(project);Assert.Equal(journal,notice!=null);
        Assert.False(File.Exists(ProjectPersistence.JournalPath(project)));
        var reopened=ProjectDocument.Open(project);Assert.Equal(ticks,reopened.Model.Animations[0].Frames[1].DurationTicks);
        Assert.Equal(reopened.OriginRevision,ProjectPersistence.CaptureRevision(project));
        // Recovery restores or keeps generations; it never deletes staging or a retained previous generation.
        Assert.Equal(stage?1:0,Directory.GetDirectories(root,".agentstudio-save-stage-*").Length);
        Assert.Equal(backup&&interruption!=ProjectSaveCheckpoint.AfterBackupRename?1:0,Directory.GetDirectories(root,".agentstudio-save-backup-*").Length);
        AssertLockReleased(LockPath);
    }

    [Theory]
    [InlineData(ProjectSaveCheckpoint.Staging,false,false,false)]
    [InlineData(ProjectSaveCheckpoint.Staged,false,true,false)]
    [InlineData(ProjectSaveCheckpoint.Validated,false,true,false)]
    [InlineData(ProjectSaveCheckpoint.BeforeBackupRename,false,true,false)]
    [InlineData(ProjectSaveCheckpoint.AfterBackupRename,false,true,false)]
    [InlineData(ProjectSaveCheckpoint.AfterPublication,true,false,true)]
    [InlineData(ProjectSaveCheckpoint.BeforeJournalCleanup,true,false,true)]
    [InlineData(ProjectSaveCheckpoint.BeforeBackupCleanup,false,false,true)]
    public void InjectedFailureAtEachCheckpointKeepsTheSameArtifactsAndReleasesTheLock(ProjectSaveCheckpoint failing,bool journal,bool stage,bool backup)
    {
        var document=Edited();bool committed=failing>=ProjectSaveCheckpoint.AfterPublication;ProjectSaveResult? result=null;
        var error=Record.Exception(()=>result=ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,
            checkpoint:point=>{if(point==failing)throw new IOException("Injected "+point);}));
        if(committed)
        {
            Assert.Null(error);Assert.True(result!.Changed);Assert.Contains("saved and verified",result.Warning);
            Assert.Equal(Assert.Single(Directory.GetDirectories(root,".agentstudio-save-backup-*")),result.BackupDirectory);
            Assert.Contains(result.BackupDirectory!,result.Warning);
            Assert.Equal(5,ProjectDocument.Open(result.BackupDirectory!).Model.Animations[0].Frames[1].DurationTicks);
        }
        else {Assert.IsType<IOException>(error);Assert.Equal(document.OriginRevision,ProjectPersistence.CaptureRevision(project));}
        Assert.Equal(journal,File.Exists(ProjectPersistence.JournalPath(project)));
        Assert.Equal(stage?1:0,Directory.GetDirectories(root,".agentstudio-save-stage-*").Length);
        Assert.Equal(backup?1:0,Directory.GetDirectories(root,".agentstudio-save-backup-*").Length);
        AssertLockReleased(LockPath);
        var reopened=ProjectDocument.Open(project);Assert.Equal(committed?42:5,reopened.Model.Animations[0].Frames[1].DurationTicks);
        // The next save after the failure works and cleans up only what it created itself.
        string[] before=SaveArtifacts();
        reopened.Model.Animations[0].Frames[1].DurationTicks=7;
        var next=ProjectPersistence.Save(reopened.Snapshot(),project,reopened.OriginRevision);
        Assert.True(next.Changed);Assert.Null(next.Warning);Assert.Null(next.BackupDirectory);
        Assert.Equal(before.Where(p=>!p.EndsWith(".json",StringComparison.Ordinal)).Order(),SaveArtifacts().Order());
    }

    [Fact] public void SecondSaveIsRefusedWhileTheFirstHoldsTheLock()
    {
        var document=Edited();var other=ProjectDocument.Open(project);other.Model.Animations[0].Frames[1].DurationTicks=9;
        Exception? sameThread=null,otherThread=null,rawOpen=null;bool lockPresent=false;
        var result=ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,checkpoint:point=>
        {
            if(point!=ProjectSaveCheckpoint.Validated)return;
            lockPresent=File.Exists(LockPath);
            sameThread=Record.Exception(()=>ProjectPersistence.Save(other.Snapshot(),project,other.OriginRevision));
            otherThread=Record.Exception(()=>Task.Run(()=>ProjectPersistence.Save(other.Snapshot(),project,other.OriginRevision)).GetAwaiter().GetResult());
            // Any other opener of the held lock (another process included: sharing is enforced by the system) is refused.
            rawOpen=Record.Exception(()=>new FileStream(LockPath,FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite|FileShare.Delete).Dispose());
        });
        Assert.True(lockPresent);
        foreach(var refused in new[]{sameThread,otherThread})
        {Assert.IsType<IOException>(refused);Assert.Contains("Another project save or recovery may be active",refused!.Message);}
        Assert.IsAssignableFrom<IOException>(rawOpen);
        Assert.True(result.Changed);Assert.Null(result.Warning);
        Assert.Equal(42,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
        Assert.Empty(SaveArtifacts());
    }

    [Fact] public void LockPathThatIsNotAFileRefusesSaveAsBusyAndIsLeftUntouched()
    {
        Directory.CreateDirectory(LockPath);File.WriteAllText(Path.Combine(LockPath,"keep.txt"),"Keep");
        var document=Edited();
        var error=Assert.Throws<IOException>(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision));
        Assert.Contains("Another project save or recovery may be active",error.Message);
        Assert.Equal("Keep",File.ReadAllText(Path.Combine(LockPath,"keep.txt")));
        Assert.Equal(document.OriginRevision,ProjectPersistence.CaptureRevision(project));
    }

    [Fact] public void LockFileLeftByAnEarlierVersionIsReusedExclusivelyAndNotDeleted()
    {
        File.WriteAllBytes(LockPath,[]);var stamp=File.GetLastWriteTimeUtc(LockPath);
        var document=Edited();Exception? concurrent=null;
        var result=ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,checkpoint:point=>
        {
            if(point==ProjectSaveCheckpoint.Validated)
                concurrent=Record.Exception(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision));
        });
        Assert.True(result.Changed);Assert.Null(result.Warning);
        Assert.IsType<IOException>(concurrent);Assert.Contains("Another project save or recovery may be active",concurrent!.Message);
        Assert.True(File.Exists(LockPath));Assert.Equal(0,new FileInfo(LockPath).Length);Assert.Equal(stamp,File.GetLastWriteTimeUtc(LockPath));
        Assert.Equal([LockPath],SaveArtifacts());
    }

    [Fact] public void ArtifactsLeftByEarlierVersionsAreNeverDeleted()
    {
        string old=Path.Combine(root,".agentstudio-save-backup-old"),nested=Path.Combine(old,"nested");
        Directory.CreateDirectory(nested);File.WriteAllText(Path.Combine(nested,"user.txt"),"Keep");
        string olderGeneration=Path.Combine(root,".agentstudio-save-backup-"+new string('3',32));
        Directory.CreateDirectory(olderGeneration);File.WriteAllText(Path.Combine(olderGeneration,ProjectStore.ManifestName),"older");
        string[] before=SaveArtifacts();
        var document=ProjectDocument.Open(project);string revision=document.OriginRevision;
        for(int i=0;i<3;i++)
        {
            document.Model.Animations[0].Frames[1].DurationTicks=(ushort)(40+i);
            var result=ProjectPersistence.Save(document.Snapshot(),project,revision);revision=result.Revision;
            Assert.Null(result.Warning);Assert.Null(result.BackupDirectory);
            Assert.Equal(before.Order(),SaveArtifacts().Order());
        }
        Assert.Equal("Keep",File.ReadAllText(Path.Combine(nested,"user.txt")));
        Assert.Equal("older",File.ReadAllText(Path.Combine(olderGeneration,ProjectStore.ManifestName)));
    }

    [Fact] public void PreviousGenerationChangedBeforeCleanupIsRetainedWithWarning()
    {
        var document=Edited();string? backup=null;
        var result=ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,checkpoint:point=>
        {
            if(point!=ProjectSaveCheckpoint.BeforeBackupCleanup)return;
            backup=Assert.Single(Directory.GetDirectories(root,".agentstudio-save-backup-*"));
            File.WriteAllText(Path.Combine(backup,"added-later.txt"),"External work must survive");
        });
        Assert.True(result.Changed);Assert.Equal(backup,result.BackupDirectory);
        Assert.Contains("changed after the save",result.Warning);Assert.Contains(backup!,result.Warning);
        Assert.Equal("External work must survive",File.ReadAllText(Path.Combine(backup!,"added-later.txt")));
        Assert.Equal(42,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
        Assert.Equal(result.Revision,ProjectPersistence.CaptureRevision(project));
        Assert.Empty(Directory.GetFileSystemEntries(root,".agentstudio-save-discard-*"));
        AssertLockReleased(LockPath);
    }

    [Fact] public void PreviousGenerationInUseIsRetainedWholeAndTheCommittedSaveStillSucceeds()
    {
        if(!OperatingSystem.IsWindows())return;
        var document=Edited();FileStream? held=null;string? backup=null;
        try
        {
            var result=ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,checkpoint:point=>
            {
                if(point!=ProjectSaveCheckpoint.BeforeBackupCleanup)return;
                backup=Assert.Single(Directory.GetDirectories(root,".agentstudio-save-backup-*"));
                held=new FileStream(Path.Combine(backup,ProjectStore.ManifestName),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            });
            Assert.True(result.Changed);Assert.Equal(backup,result.BackupDirectory);
            Assert.Contains("could not be removed",result.Warning);Assert.Contains("Previous generation retained: "+backup,result.Warning);
        }
        finally {held?.Dispose();}
        Assert.Equal(5,ProjectDocument.Open(backup!).Model.Animations[0].Frames[1].DurationTicks);
        Assert.Equal(42,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
        Assert.Empty(Directory.GetFileSystemEntries(root,".agentstudio-save-discard-*"));
    }
}

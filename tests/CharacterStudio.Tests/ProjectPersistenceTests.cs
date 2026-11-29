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

    [Fact] public void SameFolderSavePublishesIndependentSnapshotAndRetainsPreviousGeneration()
    {
        var document=Edited();var snapshot=document.Snapshot();var saved=ProjectPersistence.Save(snapshot,project,document.OriginRevision);
        Assert.True(saved.Changed);Assert.Null(saved.Warning);Assert.NotNull(saved.BackupDirectory);
        Assert.Equal(42,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
        Assert.Equal(5,ProjectDocument.Open(saved.BackupDirectory!).Model.Animations[0].Frames[1].DurationTicks);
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

}

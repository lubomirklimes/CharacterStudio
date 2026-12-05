using System.Text.Json;
using System.Security.AccessControl;
using System.Security.Principal;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public sealed class ProjectPersistenceAdversarialTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-save-adversarial-"+Guid.NewGuid().ToString("N"));
    readonly string project;

    public ProjectPersistenceAdversarialTests()
    {
        Directory.CreateDirectory(root);
        string source=Path.Combine(root,"synthetic.acs");
        File.WriteAllBytes(source,ProjectFixture.Create());
        project=Path.Combine(root,"project");
        ProjectStore.Decompile(source,project);
    }

    public void Dispose()=>Directory.Delete(root,true);

    ProjectDocument Edited()
    {
        var document=ProjectDocument.Open(project);
        document.Model.Animations[0].Frames[1].DurationTicks=42;
        return document;
    }

    [Theory]
    [InlineData("manifest")]
    [InlineData("blob")]
    [InlineData("extra-file")]
    [InlineData("empty-directory")]
    [InlineData("hidden-file")]
    public void ExternalTreeChangesRejectStaleSaveAndPreserveExternalBytes(string change)
    {
        var document=Edited();
        string manifest=Path.Combine(project,ProjectStore.ManifestName);
        switch(change)
        {
            case "manifest":File.AppendAllText(manifest,"\n ");break;
            case "blob":
                string blob=Path.Combine(project,document.Model.Images[0].Indices.Path);
                byte[] bytes=File.ReadAllBytes(blob);bytes[0]^=1;File.WriteAllBytes(blob,bytes);break;
            case "empty-directory":Directory.CreateDirectory(Path.Combine(project,"external-empty"));break;
            default:
                string extra=Path.Combine(project,change+".txt");File.WriteAllText(extra,"External work must survive");
                if(change=="hidden-file"&&OperatingSystem.IsWindows())File.SetAttributes(extra,FileAttributes.Hidden);
                break;
        }
        string externalRevision=ProjectPersistence.CaptureRevision(project);
        Assert.NotEqual(document.OriginRevision,externalRevision);
        Assert.Throws<IOException>(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision));
        Assert.Equal(externalRevision,ProjectPersistence.CaptureRevision(project));
        Assert.DoesNotContain(Directory.GetDirectories(root),p=>Path.GetFileName(p).StartsWith(".agentstudio-save-backup-",StringComparison.Ordinal));
    }

    [Fact]
    public void UnknownUserFilePresentAtOpenIsRefusedRatherThanDroppedByDirectorySwap()
    {
        string notes=Path.Combine(project,"my-notes.txt");File.WriteAllText(notes,"Keep this independent user file");
        var document=Edited();
        var error=Record.Exception(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision));
        Assert.NotNull(error);
        Assert.Equal("Keep this independent user file",File.ReadAllText(notes));
        Assert.Equal(5,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
    }

    [Fact]
    public void CooperativeWriterLockPreventsConcurrentSaveWithoutChangingProject()
    {
        var document=Edited();
        using(var ownedLock=new FileStream(ProjectPersistence.JournalPath(project)+".lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
        {
            Assert.Throws<IOException>(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision));
            Assert.Equal(document.OriginRevision,ProjectPersistence.CaptureRevision(project));
        }
        Assert.Equal(5,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
    }

    [Fact]
    public void ExistingUnrelatedBackupIsNeverReusedOrDeleted()
    {
        string unrelated=Path.Combine(root,".agentstudio-save-backup-"+new string('1',32));
        Directory.CreateDirectory(unrelated);File.WriteAllText(Path.Combine(unrelated,"other-owner.txt"),"Keep");
        var document=Edited();string? own=null;
        var result=ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,checkpoint:point=>
        {
            if(point!=ProjectSaveCheckpoint.BeforeBackupCleanup)return;
            own=Assert.Single(Directory.GetDirectories(root,".agentstudio-save-backup-*"),p=>p!=unrelated);
            Assert.Equal(5,ProjectDocument.Open(own).Model.Animations[0].Frames[1].DurationTicks);
        });
        // Only this save's own previous generation is removed after commit.
        Assert.True(result.Changed);Assert.Null(result.BackupDirectory);Assert.Null(result.Warning);
        Assert.NotEqual(unrelated,own);Assert.False(Directory.Exists(own));
        Assert.Equal("Keep",File.ReadAllText(Path.Combine(unrelated,"other-owner.txt")));
        Assert.Equal([unrelated],Directory.GetFileSystemEntries(root,".agentstudio-save-*"));
        Assert.Equal(42,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
    }

    [Theory]
    [InlineData("directory")]
    [InlineData("transaction")]
    [InlineData("version")]
    public void TamperedJournalCannotAuthorizeOutsideRenames(string field)
    {
        string outside=Path.Combine(root,"outside");Directory.CreateDirectory(outside);
        string marker=Path.Combine(outside,"other-owner.txt");File.WriteAllText(marker,"Untouched");
        var document=ProjectDocument.Open(project);
        var journal=new Dictionary<string,object>
        {
            ["Version"]=field=="version"?2:1,
            ["Directory"]=field=="directory"?outside:project,
            ["Transaction"]=field=="transaction"?"../outside":new string('2',32),
            ["PreviousRevision"]=document.OriginRevision,
            ["NewRevision"]=document.OriginRevision
        };
        string path=ProjectPersistence.JournalPath(project);File.WriteAllText(path,JsonSerializer.Serialize(journal));
        var error=Record.Exception(()=>ProjectPersistence.Recover(project));
        Assert.NotNull(error);Assert.Equal("Untouched",File.ReadAllText(marker));
        Assert.True(File.Exists(Path.Combine(project,ProjectStore.ManifestName)));
        Assert.Equal(document.OriginRevision,ProjectPersistence.CaptureRevision(project));
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void ForeignTargetCreatedAfterBackupRenameIsPreservedAlongsideLoadableBackup()
    {
        var document=Edited();
        var error=Record.Exception(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,checkpoint:point=>
        {
            if(point!=ProjectSaveCheckpoint.AfterBackupRename)return;
            Directory.CreateDirectory(project);File.WriteAllText(Path.Combine(project,"foreign.txt"),"Racing writer");
            throw new IOException("Injected publication interruption after external target recreation.");
        }));
        Assert.NotNull(error);Assert.Equal("Racing writer",File.ReadAllText(Path.Combine(project,"foreign.txt")));
        string backup=Assert.Single(Directory.GetDirectories(root,".agentstudio-save-backup-*"));
        Assert.Equal(5,ProjectDocument.Open(backup).Model.Animations[0].Frames[1].DurationTicks);
        Assert.NotNull(Record.Exception(()=>ProjectPersistence.Recover(project)));
        Assert.Equal("Racing writer",File.ReadAllText(Path.Combine(project,"foreign.txt")));
        Assert.True(Directory.Exists(backup));
    }

    [Theory]
    [InlineData(ProjectSaveCheckpoint.BeforeBackupRename)]
    [InlineData(ProjectSaveCheckpoint.AfterBackupRename)]
    public void ChangedValidatedStagingMustNotBecomeTheActiveProject(ProjectSaveCheckpoint when)
    {
        var document=Edited();
        byte[] previous=File.ReadAllBytes(Path.Combine(project,ProjectStore.ManifestName));
        Assert.Throws<IOException>(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,checkpoint:point=>
        {
            if(point!=when)return;
            string stage=Assert.Single(Directory.GetDirectories(root,".agentstudio-save-stage-*"));
            File.AppendAllText(Path.Combine(stage,ProjectStore.ManifestName),"\nExternal staging change");
        }));
        Assert.Equal(previous,File.ReadAllBytes(Path.Combine(project,ProjectStore.ManifestName)));
        Assert.Equal(5,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
    }

    [Fact]
    public void ExternalManifestChangeAtTheFinalPreRenameCheckpointStaysAtItsActivePath()
    {
        var document=Edited();string manifest=Path.Combine(project,ProjectStore.ManifestName);
        byte[]? external=null;
        Assert.Throws<IOException>(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,checkpoint:point=>
        {
            if(point!=ProjectSaveCheckpoint.BeforeBackupRename)return;
            File.AppendAllText(manifest,"\n ");external=File.ReadAllBytes(manifest);
        }));
        Assert.NotNull(external);Assert.Equal(external,File.ReadAllBytes(manifest));
        Assert.Equal(5,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
    }

    [Fact]
    public void WindowsNamedStreamPresentOnOpenIsNeverSilentlyDroppedBySave()
    {
        if(!OperatingSystem.IsWindows())return;
        string manifest=Path.Combine(project,ProjectStore.ManifestName),stream=manifest+":independent-review";
        File.WriteAllText(stream,"Preserve this named user stream");
        var document=Edited();byte[] previous=File.ReadAllBytes(manifest);
        var error=Assert.Throws<IOException>(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision));
        Assert.Contains("stream",error.Message,StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Preserve this named user stream",File.ReadAllText(stream));
        Assert.Equal(previous,File.ReadAllBytes(manifest));
        Assert.Equal(5,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WindowsExplicitAllowPermissionsAreRefusedRatherThanReplaced(bool directory)
    {
        if(!OperatingSystem.IsWindows())return;
        string manifest=Path.Combine(project,ProjectStore.ManifestName),path=directory?project:manifest;
        var file=new FileInfo(path);var folder=new DirectoryInfo(path);
        FileSystemSecurity original=directory?folder.GetAccessControl(AccessControlSections.Access):file.GetAccessControl(AccessControlSections.Access);
        FileSystemSecurity changed=directory?folder.GetAccessControl(AccessControlSections.Access):file.GetAccessControl(AccessControlSections.Access);
        using var identity=WindowsIdentity.GetCurrent();
        var rule=new FileSystemAccessRule(identity.User!,FileSystemRights.Read,AccessControlType.Allow);
        if(changed is DirectorySecurity changedDirectory){changedDirectory.AddAccessRule(rule);folder.SetAccessControl(changedDirectory);}
        else {var changedFile=(FileSecurity)changed;changedFile.AddAccessRule(rule);file.SetAccessControl(changedFile);}
        try
        {
            var document=Edited();byte[] previous=File.ReadAllBytes(manifest);
            var error=Assert.Throws<IOException>(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision));
            Assert.Contains("permissions",error.Message,StringComparison.OrdinalIgnoreCase);
            Assert.Equal(previous,File.ReadAllBytes(manifest));
            FileSystemSecurity retained=directory?folder.GetAccessControl(AccessControlSections.Access):file.GetAccessControl(AccessControlSections.Access);
            Assert.NotEmpty(retained.GetAccessRules(true,false,typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>());
        }
        finally
        {
            if(original is DirectorySecurity originalDirectory)folder.SetAccessControl(originalDirectory);
            else file.SetAccessControl((FileSecurity)original);
        }
        Assert.Equal(5,ProjectDocument.Open(project).Model.Animations[0].Frames[1].DurationTicks);
    }

    [Fact]
    public void ReferenceRootsAndUnusedDirectoryLinksAreRejected()
    {
        var document=Edited();
        if(OperatingSystem.IsWindows())
            Assert.Throws<ArgumentException>(()=>ProjectPersistence.Save(document.Snapshot(),ProtectedTestRoot.Inside("forbidden-project"),document.OriginRevision));
        string outside=Path.Combine(root,"outside");Directory.CreateDirectory(outside);
        string link=Path.Combine(project,"unused-link");
        if(OperatingSystem.IsWindows())
        {
            using var process=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
            {Arguments=$"/c mklink /J \"{link}\" \"{outside}\"",UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true})!;
            process.WaitForExit();Assert.Equal(0,process.ExitCode);
        }
        else Directory.CreateSymbolicLink(link,outside);
        try {Assert.Throws<AcsFormatException>(()=>ProjectPersistence.CaptureRevision(project));}
        finally {Directory.Delete(link);}
        Assert.Empty(Directory.EnumerateFileSystemEntries(outside));
    }
}

using System.Security.Cryptography;
using System.Text;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

/// <summary>
/// The faster persistence passes must keep the exact revision identity (recovery journals written
/// by earlier builds compare against it), the same link refusals and the same failure outcomes.
/// </summary>
public sealed class ProjectPersistencePerformanceTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-persistence-perf-"+Guid.NewGuid().ToString("N"));
    readonly string project;

    public ProjectPersistencePerformanceTests()
    {
        Directory.CreateDirectory(root);string source=Path.Combine(root,"fixture.acs");File.WriteAllBytes(source,ProjectFixture.Create());
        project=Path.Combine(root,"project");ProjectStore.Decompile(source,project);
    }
    public void Dispose()
    {
        foreach(var link in Directory.EnumerateDirectories(root,"*",SearchOption.AllDirectories).Where(d=>(File.GetAttributes(d)&FileAttributes.ReparsePoint)!=0).ToArray())Directory.Delete(link);
        Directory.Delete(root,true);
    }

    /// <summary>The original revision algorithm, copied verbatim in behavior, as the compatibility oracle.</summary>
    static string ReferenceRevision(string directory)
    {
        string rootPath=Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        using var digest=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        digest.AppendData(BitConverter.GetBytes((int)(File.GetAttributes(rootPath)&~FileAttributes.Hidden)));
        if(OperatingSystem.IsWindows())digest.AppendData(BitConverter.GetBytes(Directory.GetCreationTimeUtc(rootPath).Ticks));
        digest.AppendData(Encoding.UTF8.GetBytes(ProjectSaveMetadata.Identity(rootPath)));
        var entries=Directory.EnumerateFileSystemEntries(rootPath,"*",SearchOption.AllDirectories)
            .Select(p=>(Relative:Path.GetRelativePath(rootPath,p).Replace('\\','/'),Directory:(File.GetAttributes(p)&FileAttributes.Directory)!=0))
            .OrderBy(e=>e.Relative,StringComparer.Ordinal);
        foreach(var entry in entries)
        {
            string path=Path.Combine(rootPath,entry.Relative);byte[] name=Encoding.UTF8.GetBytes(entry.Relative);
            digest.AppendData(BitConverter.GetBytes(name.Length));digest.AppendData(name);digest.AppendData([(byte)(entry.Directory?1:0)]);
            digest.AppendData(Encoding.UTF8.GetBytes(ProjectSaveMetadata.Identity(path)));
            if(entry.Directory){digest.AppendData(BitConverter.GetBytes((int)File.GetAttributes(path)));continue;}
            var info=new FileInfo(path);
            digest.AppendData(BitConverter.GetBytes(info.Length));digest.AppendData(BitConverter.GetBytes(info.LastWriteTimeUtc.Ticks));
            digest.AppendData(BitConverter.GetBytes((int)info.Attributes));digest.AppendData(SHA256.HashData(File.ReadAllBytes(path)));
        }
        return Convert.ToHexString(digest.GetHashAndReset());
    }

    void AddIrregularEntries()
    {
        Directory.CreateDirectory(Path.Combine(project,"empty","nested"));
        string hidden=Path.Combine(project,"notes.txt");File.WriteAllText(hidden,"user notes");
        if(OperatingSystem.IsWindows())File.SetAttributes(hidden,FileAttributes.Hidden);
        // Enough extra files to take the parallel path in every pass.
        for(int i=0;i<80;i++)File.WriteAllBytes(Path.Combine(project,"empty",$"extra-{i:D3}.bin"),[(byte)i,(byte)(i>>8)]);
    }

    [Fact] public void RevisionIsIdenticalToTheEarlierAlgorithm()
    {
        Assert.Equal(ReferenceRevision(project),ProjectPersistence.CaptureRevision(project));
        AddIrregularEntries();
        Assert.Equal(ReferenceRevision(project),ProjectPersistence.CaptureRevision(project));
        var document=ProjectDocument.Open(project);Assert.Equal(ReferenceRevision(project),document.OriginRevision);
    }

    [Fact] public void SavedRevisionMatchesTheEarlierAlgorithmForActiveAndBackupGenerations()
    {
        var document=ProjectDocument.Open(project);document.Model.Animations[0].Frames[1].DurationTicks=42;
        string? backupRevision=null;
        var result=ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision,checkpoint:point=>
        {
            // The previous generation exists until the committed save removes it.
            if(point==ProjectSaveCheckpoint.BeforeBackupCleanup)
                backupRevision=ReferenceRevision(Assert.Single(Directory.GetDirectories(root,".agentstudio-save-backup-*")));
        });
        Assert.Equal(ReferenceRevision(project),result.Revision);
        Assert.Equal(document.OriginRevision,backupRevision);
    }

    [Fact] public void ParallelPassesReportTheFirstFailureInOrder()
    {
        int old=ProjectParallel.Degree;
        try
        {
            foreach(int degree in new[]{1,8})
            {
                ProjectParallel.Degree=degree;var seen=new System.Collections.Concurrent.ConcurrentBag<int>();
                var error=Assert.Throws<InvalidOperationException>(()=>ProjectParallel.For(500,default,i=>
                {
                    seen.Add(i);if(i==437)throw new IOException("late");if(i==123)throw new InvalidOperationException("first");
                }));
                Assert.Equal("first",error.Message);
                Assert.True(Enumerable.Range(0,124).All(seen.Contains));
            }
        }
        finally {ProjectParallel.Degree=old;}
    }

    [Fact] public void CancellationDuringAParallelPassIsReportedAsCancellation()
    {
        AddIrregularEntries();using var cancellation=new CancellationTokenSource();cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(()=>ProjectPersistence.CaptureRevision(project,cancellation.Token));
    }

    static void Junction(string link,string target)
    {
        if(!OperatingSystem.IsWindows()){Directory.CreateSymbolicLink(link,target);return;}
        using var process=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {Arguments=$"/c mklink /J \"{link}\" \"{target}\"",UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true})!;
        process.WaitForExit();Assert.Equal(0,process.ExitCode);
    }

    [Fact] public void AssetDirectoryReplacedByJunctionIsRefusedByOpenAndSave()
    {
        var document=ProjectDocument.Open(project);document.Model.Animations[0].Frames[1].DurationTicks=42;
        string images=Path.Combine(project,"images"),moved=Path.Combine(root,"images-real");
        Directory.Move(images,moved);Junction(images,moved);
        Assert.Throws<AcsFormatException>(()=>ProjectDocument.Open(project));
        Assert.Throws<AcsFormatException>(()=>ProjectPersistence.Save(document.Snapshot(),project,document.OriginRevision));
        Assert.True(Directory.Exists(moved));Assert.Empty(Directory.GetDirectories(root,".agentstudio-save-*"));
    }

    [Fact] public void LinkedAncestorOfTheProjectIsRefused()
    {
        string real=Path.Combine(root,"real-parent"),linked=Path.Combine(root,"linked-parent");
        Directory.CreateDirectory(real);Directory.Move(project,Path.Combine(real,"project"));Junction(linked,real);
        Assert.Throws<AcsFormatException>(()=>ProjectDocument.Open(Path.Combine(linked,"project")));
        Assert.Throws<AcsFormatException>(()=>ProjectPersistence.CaptureRevision(Path.Combine(linked,"project")));
    }

    [Theory] [InlineData("missing")] [InlineData("directory")] [InlineData("oversize")]
    public void ManifestReferenceProblemsFailOpenAsBefore(string problem)
    {
        var document=ProjectDocument.Open(project);string blob=Path.Combine(project,document.Model.Images[0].Indices.Path);
        File.Delete(blob);
        if(problem=="directory")Directory.CreateDirectory(blob);
        if(problem=="oversize")File.WriteAllBytes(blob,new byte[document.Model.Images[0].Indices.Bytes+1]);
        var error=Record.Exception(()=>ProjectDocument.Open(project));
        switch(problem)
        {
            case "missing":Assert.IsType<FileNotFoundException>(error);break;
            case "directory":Assert.IsType<UnauthorizedAccessException>(error);break;
            default:Assert.Equal("project-limit",Assert.IsType<AcsFormatException>(error).Code);break;
        }
    }

    [Fact] public void LargeUnreferencedFileIsHashedButNotRetainedAndStillBlocksSameFolderSave()
    {
        var document=ProjectDocument.Open(project);document.Model.Animations[0].Frames[1].DurationTicks=42;
        string large=Path.Combine(project,"large-user-file.bin");
        using(var file=new FileStream(large,FileMode.CreateNew)){file.SetLength(40L*1024*1024);}
        var reopened=ProjectDocument.Open(project);Assert.Equal(ReferenceRevision(project),reopened.OriginRevision);
        Assert.Throws<IOException>(()=>ProjectPersistence.Save(document.Snapshot(),project,reopened.OriginRevision));
        Assert.True(File.Exists(large));
    }

    [Fact] public void SaveAsPublishesAnExactIndependentCopyWithParallelWrites()
    {
        AddIrregularEntries();var document=ProjectDocument.Open(project);document.Model.Animations[0].Frames[1].DurationTicks=42;
        string copy=Path.Combine(root,"copy");document.Snapshot().Save(copy);
        var reopened=ProjectDocument.Open(copy);Assert.Equal(42,reopened.Model.Animations[0].Frames[1].DurationTicks);
        foreach(var blob in reopened.Model.Images.SelectMany(i=>new[]{i.Original,i.Indices}).Concat(reopened.Model.Sounds.Select(s=>s.Original)).Concat(reopened.Model.Opaque.Select(o=>o.Data)))
            Assert.Equal(document.ReadBlob(blob),File.ReadAllBytes(Path.Combine(copy,blob.Path)));
        Assert.False(Directory.Exists(Path.Combine(copy,"empty")));Assert.Empty(Directory.GetDirectories(root,".agentstudio-project-*"));
    }
}

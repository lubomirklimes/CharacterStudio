using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;
public sealed class ProjectExportTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-d-tests-"+Guid.NewGuid().ToString("N"));
    public ProjectExportTests()=>Directory.CreateDirectory(root);
    public void Dispose()=>Directory.Delete(root,true);
    [Fact] public void MinimalExportIsDeterministicAndRefusesExistingDestination()
    {
        string src=Path.Combine(root,"in.acs");File.WriteAllBytes(src,ReaderTests.Minimal());
        string a=Path.Combine(root,"a"),b=Path.Combine(root,"b");ProjectStore.Decompile(src,a);ProjectStore.Decompile(src,b);
        foreach(string f in Directory.GetFiles(a,"*",SearchOption.AllDirectories)) Assert.Equal(File.ReadAllBytes(f),File.ReadAllBytes(Path.Combine(b,Path.GetRelativePath(a,f))));
        Assert.Throws<IOException>(()=>ProjectStore.Decompile(src,a));Assert.Equal(ReaderTests.Minimal(),File.ReadAllBytes(src));
    }
    [Fact] public void CancelledOrCorruptExportLeavesNoPublishedOrStagedProject()
    {
        string src=Path.Combine(root,"in.acs"),dest=Path.Combine(root,"out");File.WriteAllBytes(src,ReaderTests.Minimal());
        using var c=new CancellationTokenSource();c.Cancel();Assert.Throws<OperationCanceledException>(()=>ProjectStore.Decompile(src,dest,c.Token));
        File.WriteAllBytes(src,[1,2,3]);Assert.Throws<AcsFormatException>(()=>ProjectStore.Decompile(src,dest));
        Assert.False(Directory.Exists(dest));Assert.Empty(Directory.GetDirectories(root));
    }
    [Theory] [InlineData("C:/Agent/Libraries/generated-d")] [InlineData("C:/Agent/Src/generated-d")] [InlineData("C:/Agent/Apps/generated-d")]
    public void ProtectedOutputRejected(string dest)
    {
        if(!OperatingSystem.IsWindows())return;
        string src=Path.Combine(root,"in.acs");File.WriteAllBytes(src,ReaderTests.Minimal());Assert.Throws<ArgumentException>(()=>ProjectStore.Decompile(src,dest));
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public sealed class ProjectSecurityTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-security-"+Guid.NewGuid().ToString("N"));
    readonly string project;
    public ProjectSecurityTests()
    {
        Directory.CreateDirectory(root);string src=Path.Combine(root,"source.acs");File.WriteAllBytes(src,ProjectFixture.Create());
        project=Path.Combine(root,"project");ProjectStore.Decompile(src,project);
    }
    public void Dispose()=>Directory.Delete(root,true);
    void Mutate(Action<JsonObject> edit)
    {
        string file=Path.Combine(project,ProjectStore.ManifestName);var node=JsonNode.Parse(File.ReadAllText(file))!.AsObject();edit(node);File.WriteAllText(file,node.ToJsonString());
    }
    [Theory]
    [InlineData("../outside.bin")] [InlineData("/absolute.bin")] [InlineData("C:/absolute.bin")] [InlineData("images\\other.bin")]
    [InlineData("images/./bad.bin")] [InlineData("images//bad.bin")] [InlineData("images/CON.bin")] [InlineData("images/bad:stream")]
    [InlineData("images/bad. ")] [InlineData("images/.. /bad")]
    public void RejectsUnsafeAssetPaths(string path)
    {
        Mutate(m=>m["images"]![0]!["original"]!["path"]=path);
        Assert.Throws<AcsFormatException>(()=>ProjectDocument.Open(project));
    }
    [Theory]
    [InlineData("duplicate-id")] [InlineData("duplicate-path")] [InlineData("layer")] [InlineData("sound")]
    [InlineData("mouth")] [InlineData("dimensions")] [InlineData("null")]
    public void RejectsBrokenIdentityReferencesAndStructures(string type)
    {
        Mutate(m=>
        {
            switch(type)
            {
                case "duplicate-id":m["images"]![1]!["id"]=m["images"]![0]!["id"]!.GetValue<string>();break;
                case "duplicate-path":m["images"]![1]!["original"]!["path"]=m["images"]![0]!["original"]!["path"]!.GetValue<string>();break;
                case "layer":m["animations"]![0]!["frames"]![0]!["layers"]![0]!["imageId"]="missing";break;
                case "sound":m["animations"]![0]!["frames"]![0]!["soundId"]="missing";break;
                case "mouth":var raw=new byte[14];raw[2]=255;raw[3]=255;m["animations"]![0]!["frames"]![0]!["mouthRecords"]=Convert.ToBase64String(raw);break;
                case "dimensions":m["metadata"]!["width"]=65535;break;
                case "null":m["images"]![0]=null;break;
            }
        });
        Assert.Throws<AcsFormatException>(()=>ProjectDocument.Open(project));
    }
    [Theory] [InlineData("missing")] [InlineData("unknown")] [InlineData("duplicate")] [InlineData("version")] [InlineData("range")]
    public void RejectsAmbiguousOrUnsupportedJson(string type)
    {
        string path=Path.Combine(project,ProjectStore.ManifestName);
        if(type=="duplicate") { string json=File.ReadAllText(path);File.WriteAllText(path,json.Insert(json.IndexOf('{')+1,"\"schemaVersion\":1,"));Assert.Throws<AcsFormatException>(()=>ProjectDocument.Open(project));return; }
        Mutate(m=> { if(type=="missing")m.Remove("sourceSha256");if(type=="unknown")m["typo"]=1;if(type=="version")m["schemaVersion"]=2;if(type=="range")m["animations"]![0]!["frames"]![0]!["durationTicks"]=65536; });
        if(type=="version")Assert.Throws<AcsFormatException>(()=>ProjectDocument.Open(project));
        else Assert.Throws<JsonException>(()=>ProjectDocument.Open(project));
    }
    [Fact] public void RejectsMissingChangedAndOversizedBlobsBeforeUse()
    {
        var p=ProjectDocument.Open(project);var descriptor=p.Model.Images[0].Original;string path=Path.Combine(project,descriptor.Path);
        byte[] original=File.ReadAllBytes(path);File.Delete(path);Assert.Throws<FileNotFoundException>(()=>ProjectDocument.Open(project));
        File.WriteAllBytes(path,[..original,1]);Assert.Throws<AcsFormatException>(()=>ProjectDocument.Open(project));
        File.WriteAllBytes(path,original);original[10]^=1;File.WriteAllBytes(path,original);Assert.Throws<AcsFormatException>(()=>ProjectDocument.Open(project));
    }
    [Theory] [InlineData("manifest")] [InlineData("blob")] [InlineData("total")] [InlineData("indices")] [InlineData("records")] [InlineData("layers")]
    public void BudgetsRejectPathologicalAllocations(string type)
    {
        ProjectLimits policy=type switch { "manifest"=>new(ManifestBytes:1),"blob"=>new(BlobBytes:1),"total"=>new(TotalBlobBytes:1),"indices"=>new(TotalIndexBytes:1),"records"=>new(MaxRecords:1),_=>new(MaxLayers:1) };
        Assert.Throws<AcsFormatException>(()=>ProjectDocument.Open(project,policy));
    }
    [Fact] public void OddBranchReturnStateAndNegativeSoundRemainExplicitlyPreserved()
    {
        Mutate(m=> { m["animations"]![0]!["returnType"]=9;m["animations"]![0]!["frames"]![0]!["exitFrame"]=-7;
            m["animations"]![0]!["frames"]![0]!["branches"]![0]=uint.MaxValue;m["states"]![0]!["animations"]![0]="unknown"; });
        var p=ProjectDocument.Open(project);Assert.Equal(uint.MaxValue,p.Model.Animations[0].Frames[0].Branches[0]);
        Assert.Contains(p.Warnings,w=>w.Contains("weights"));Assert.Contains(p.Warnings,w=>w.Contains("unresolved"));
    }
    [Fact] public void PartialPublishFailureRemovesOwnedFilesAndLeavesNoDestination()
    {
        // A valid relative file path that is also another file's parent fails after the first staged write.
        var p=ProjectDocument.Open(project);var all=ProjectValidation.Blobs(p.Model).ToDictionary(b=>b.Path,b=>p.ReadBlob(b));
        var descriptor=p.Model.Images[0].Indices;byte[] data=all[descriptor.Path];all.Remove(descriptor.Path);
        descriptor.Path=p.Model.Images[0].Original.Path+"/nested.indices";all.Add(descriptor.Path,data);
        string destination=Path.Combine(root,"failed");
        Assert.Throws<IOException>(()=>ProjectStore.Publish(p.Model,all,destination,new(),default));
        Assert.False(Directory.Exists(destination));Assert.Empty(Directory.GetDirectories(root,".agentstudio-project-*"));
    }
    [Fact] public void CancellationDuringStagingRemovesOwnedDirectory()
    {
        var p=ProjectDocument.Open(project);var all=ProjectValidation.Blobs(p.Model).ToDictionary(b=>b.Path,b=>p.ReadBlob(b));
        using var c=new CancellationTokenSource();
        var cancelling=new CancelAfterEnumeration(all,c);
        string destination=Path.Combine(root,"cancelled");Assert.Throws<OperationCanceledException>(()=>ProjectStore.Publish(p.Model,cancelling,destination,new(),c.Token));
        Assert.False(Directory.Exists(destination));Assert.Empty(Directory.GetDirectories(root,".agentstudio-project-*"));
    }
    sealed class CancelAfterEnumeration(Dictionary<string,byte[]> data,CancellationTokenSource cancellation) : IReadOnlyDictionary<string,byte[]>
    {
        public byte[] this[string key]=>data[key];public IEnumerable<string> Keys=>data.Keys;public IEnumerable<byte[]> Values=>data.Values;public int Count=>data.Count;
        public bool ContainsKey(string key)=>data.ContainsKey(key);public bool TryGetValue(string key,out byte[] value)=>data.TryGetValue(key,out value!);
        public IEnumerator<KeyValuePair<string,byte[]>> GetEnumerator() { foreach(var item in data)yield return item;cancellation.Cancel(); }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()=>GetEnumerator();
    }
    [Fact] public void DirectoryLinksAreRejectedWithoutFollowingThem()
    {
        if(!OperatingSystem.IsWindows())
        {
            string link=Path.Combine(root,"link");Directory.CreateSymbolicLink(link,project);
            try { Assert.Throws<AcsFormatException>(()=>ProjectDocument.Open(link)); } finally { Directory.Delete(link); }
            return;
        }
        // Junctions require no Windows developer-mode symbolic-link privilege.
        string junction=Path.Combine(root,"junction");
        using var process=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
        { Arguments=$"/c mklink /J \"{junction}\" \"{project}\"",UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true })!;
        process.WaitForExit();Assert.Equal(0,process.ExitCode);
        try { Assert.Throws<AcsFormatException>(()=>ProjectDocument.Open(junction)); } finally { Directory.Delete(junction); }
    }
    [Fact] public void UnsupportedImageIsPreservedVerbatimAndInvalidUtf16IsRejectedWithoutPublishing()
    {
        // Gate L: an image block the renderer cannot decode is kept byte-exact behind a transparent placeholder.
        byte[] bytes=ProjectFixture.Create();var c=AcsReader.Read(bytes);bytes[(int)c.Images[0].Block.Offset]=2;
        string input=Path.Combine(root,"unsupported.acs"),output=Path.Combine(root,"unsupported");File.WriteAllBytes(input,bytes);
        var model=ProjectStore.Decompile(input,output);Assert.StartsWith("unsupported-image",model.Images[0].Undecodable);
        var p=ProjectDocument.Open(output);var block=c.Images[0].Block;Assert.Equal(bytes.AsSpan((int)block.Offset,(int)block.Size).ToArray(),p.ReadBlob(p.Model.Images[0].Original));
        Assert.Throws<NotSupportedException>(()=>p.ValidatePixelEditing(p.Model.Images[0].Id));
        output=Path.Combine(root,"unsupported-utf16");
        bytes=ProjectFixture.Create();int names=System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(40));
        bytes[names+8]=0;bytes[names+9]=0xd8;File.WriteAllBytes(input,bytes);
        Assert.Equal("unsupported-string",Assert.Throws<AcsFormatException>(()=>ProjectStore.Decompile(input,output)).Code);Assert.False(Directory.Exists(output));
    }
}

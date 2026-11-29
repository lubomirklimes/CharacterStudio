using System.Text.Json;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.Core;

public sealed record SemanticDifference(string Path,string Detail);
public sealed record ProjectComparisonResult(bool Equal,int DifferenceCount,IReadOnlyList<SemanticDifference> Differences,
    int ImageCount,int SoundCount,int AnimationCount,int ComparedFrames,int ComparedMouths,int TraceCount,string SourceSha256);

public static class ProjectComparison
{
    public static ProjectComparisonResult Compare(string source,string directory,CancellationToken cancellation=default)
    {
        // Load first, exclusively from project storage. Source is only an explicit verification oracle.
        var loaded=ProjectDocument.Open(directory,cancellation:cancellation);
        using var stream=File.OpenRead(source);
        if(stream.Length>AcsReader.MaxFileBytes)throw new AcsFormatException("limit","Comparison source exceeds 256 MiB.");
        byte[] bytes=new byte[(int)stream.Length];stream.ReadExactly(bytes);
        // An ACS 1.5 source is compared through the import that produced the project (phase L4); ACS 2.x is unchanged.
        bool legacy=Acs15Reader.IsCandidate(bytes);
        var legacyDocument=legacy?Acs15Document.Open(bytes,source,cancellation:cancellation):null;
        var original=legacyDocument?.Character??AcsReader.Read(bytes);
        var (expected,blobs)=legacy?LegacyImport.Extract(bytes,new(),cancellation):ProjectStore.Extract(bytes,new(),cancellation);
        var diff=new List<SemanticDifference>();int differences=0,frames=0,mouths=0,traces=0;
        void Fail(string path,string message) { differences++;if(diff.Count<128)diff.Add(new(path,message)); }
        void CompareJson(JsonElement a,JsonElement b,string path)
        {
            if(a.ValueKind!=b.ValueKind) { Fail(path,"Different value type.");return; }
            if(a.ValueKind==JsonValueKind.Object)
            {
                foreach(var p in a.EnumerateObject()) { if(b.TryGetProperty(p.Name,out var v))CompareJson(p.Value,v,path+"."+p.Name);else Fail(path+"."+p.Name,"Missing field."); }
            }
            else if(a.ValueKind==JsonValueKind.Array)
            {
                if(a.GetArrayLength()!=b.GetArrayLength())Fail(path,"Different array length/order.");
                for(int i=0;i<Math.Min(a.GetArrayLength(),b.GetArrayLength());i++)CompareJson(a[i],b[i],path+"["+i+"]");
            }
            else if(a.GetRawText()!=b.GetRawText())Fail(path,"Different value.");
        }
        CompareJson(JsonSerializer.SerializeToElement(expected,ProjectStore.Json),JsonSerializer.SerializeToElement(loaded.Model,ProjectStore.Json),"project");
        foreach(var b in ProjectValidation.Blobs(expected))
        {
            try { if(!blobs[b.Path].AsSpan().SequenceEqual(loaded.ReadBlob(b)))Fail(b.Path,"Different binary bytes (including padding/source tails)."); }
            catch(AcsFormatException) { Fail(b.Path,"Missing expected source asset path."); }
        }
        IAcsDocument acs=legacyDocument??(IAcsDocument)AcsDocument.Open(source);
        for(int a=0;a<Math.Min(original.Animations.Length,loaded.Model.Animations.Count);a++)
        {
            cancellation.ThrowIfCancellationRequested();
            var left=acs.DecodeAnimation(a,cancellation);var right=loaded.DecodeAnimation(a,cancellation);
            for(int f=0;f<Math.Min(left.Frames.Count,right.Frames.Count);f++)
            {
                frames++;
                if(!left.Frames[f].ToArray().AsSpan().SequenceEqual(right.Frames[f].ToArray())||left.DurationsMs[f]!=right.DurationsMs[f])Fail($"render[{a}][{f}]","RGBA/timing mismatch.");
            }
        }
        // RestPose all-seven shapes is a supported subset; no replacement frame is fabricated.
        int rest=Array.FindIndex(original.Animations,a=>a.Name.Equals("RestPose",StringComparison.OrdinalIgnoreCase));
        if(rest>=0&&original.Animations[rest].Frames.Length>0&&original.Animations[rest].Frames[0].MouthOverlayBytes.Length>0)
            // ACS 1.5 RestPose frames may carry fewer than seven shapes (no shape is fabricated); ACS 2.x keeps the all-seven check.
            foreach(var shape in legacy?MouthOverlayRecords.Read(original.Animations[rest].Frames[0].MouthOverlayBytes).Select(r=>(MouthShape)r.Type).Distinct():Enum.GetValues<MouthShape>())
            {
                var left=acs.DecodeMouthFrame(rest,0,shape);var right=loaded.DecodeMouthFrame(rest,0,shape);mouths++;
                if(!left.Bitmap.ToArray().AsSpan().SequenceEqual(right.Bitmap.ToArray()))Fail("mouth."+shape,"RGBA mismatch.");
            }
        string[] names=new[]{"Greet","MoveRight","GestureLeft","RestPose"}.Select(n=>original.Animations.FirstOrDefault(a=>a.Name.Equals(n,StringComparison.OrdinalIgnoreCase))?.Name)
            .OfType<string>().Concat(original.Animations.Take(3).Select(a=>a.Name)).Distinct(StringComparer.Ordinal).ToArray();
        foreach(string name in names)
        {
            var left=AcsScheduler.Create(original,17);var right=AcsScheduler.Create(loaded.ToPlaybackCharacter(),17);
            left.Request(name,0);right.Request(name,0);
            left.Request(name,0);right.Request(name,0);
            for(int ms=0;ms<=3000;ms+=10)
            {
                left.Update(ms);right.Update(ms);
                if(ms==100) { left.Request(name,ms,true);right.Request(name,ms,true); }
                if(JsonSerializer.Serialize(left.DrainEvents())!=JsonSerializer.Serialize(right.DrainEvents()))Fail("requests."+name,"Seeded request/interruption event mismatch.");
            }
            traces++;
        }
        return new(differences==0,differences,diff,expected.Images.Count,expected.Sounds.Count,expected.Animations.Count,frames,mouths,traces,expected.SourceSha256);
    }
}

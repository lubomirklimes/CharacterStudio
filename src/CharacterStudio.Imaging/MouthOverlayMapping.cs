using System.Text.Json;
using CharacterRuntime.Acs;

namespace CharacterStudio.Imaging;

/// <summary>Where a mouth-shape suggestion came from. Suggestions are always shown for review; none is applied without confirmation.</summary>
public enum MouthMappingSource { None, Metadata, FileName }

public sealed record MouthMappingSuggestion(MouthShape? Shape,MouthMappingSource Source,string Reason,int PlacementX=0,int PlacementY=0,bool? Replace=null);

/// <summary>Suggests which of the seven ACS mouth shapes (types 0..6: Closed, Wide1..Wide4, Medium, Narrow) a PNG represents,
/// from production metadata when present and otherwise from unambiguous file names.</summary>
public static class MouthOverlayMapping
{
    static readonly (string Token,MouthShape Shape)[] Names=
    [
        ("closed",MouthShape.Closed),("wide1",MouthShape.Wide1),("wide2",MouthShape.Wide2),("wide3",MouthShape.Wide3),("wide4",MouthShape.Wide4),
        ("medium",MouthShape.Medium),("narrow",MouthShape.Narrow),
    ];

    /// <summary>Exact shape names anywhere in the file stem (case/separators ignored), e.g. "Closed", "mouth_wide2", "Genie-Narrow".
    /// A bare "mouth3" or "mouth_3" maps by ACS type number. Two different names in one stem are ambiguous and give no suggestion.</summary>
    public static MouthMappingSuggestion FromFileName(string fileName)
    {
        string stem=Path.GetFileNameWithoutExtension(fileName);
        string compact=new string(stem.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        var found=Names.Where(n=>compact.Contains(n.Token,StringComparison.Ordinal)).Select(n=>n.Shape).Distinct().ToArray();
        // "wide" followed by a digit outside 1..4 is not a known shape.
        if(found.Length==1)return new(found[0],MouthMappingSource.FileName,$"File name contains '{found[0]}'.");
        if(found.Length>1)return new(null,MouthMappingSource.None,"File name mentions several shapes; choose one.");
        int at=compact.LastIndexOf("mouth",StringComparison.Ordinal);
        if(at>=0&&compact.Length==at+6&&compact[^1] is >='0' and <='6')
        {
            var shape=(MouthShape)(compact[^1]-'0');return new(shape,MouthMappingSource.FileName,$"File name ends with ACS mouth type {(int)shape} ({shape}).");
        }
        return new(null,MouthMappingSource.None,"No shape name in the file name; choose one.");
    }

    /// <summary>Production metadata: a JSON file named MouthOverlays.json in the PNG's folder or up to three parent folders, with a
    /// "positions" array whose entries name the shape ("position"/"shape"/"name" or numeric "acs_overlay_type"), the image path
    /// ("canonical_full_rgba", "file", "path", "image" or "source"), optional "placement": [x, y] and "replace_flag".
    /// Paths are matched by their trailing path components, so the metadata may use its own root.</summary>
    public static MouthMappingSuggestion? FromMetadata(string pngPath,out string? metadataPath)
    {
        metadataPath=null;
        var directory=new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(pngPath))!);
        for(int level=0;level<4&&directory!=null;level++,directory=directory.Parent)
        {
            string candidate=Path.Combine(directory.FullName,"MouthOverlays.json");
            if(!File.Exists(candidate))continue;
            try
            {
                var info=new FileInfo(candidate);if(info.Length>1024*1024)continue;
                using var json=JsonDocument.Parse(File.ReadAllBytes(candidate));
                if(!json.RootElement.TryGetProperty("positions",out var positions)||positions.ValueKind!=JsonValueKind.Array)continue;
                string target=Normalize(Path.GetFullPath(pngPath));
                foreach(var entry in positions.EnumerateArray())
                {
                    if(entry.ValueKind!=JsonValueKind.Object)continue;
                    bool matches=false;
                    foreach(string key in (string[])["canonical_full_rgba","file","path","image","source"])
                        if(entry.TryGetProperty(key,out var value)&&value.ValueKind==JsonValueKind.String&&value.GetString() is {Length:>0} relative)
                        {
                            string suffix=Normalize(relative).TrimStart('/');
                            if(target.EndsWith("/"+suffix,StringComparison.OrdinalIgnoreCase)){matches=true;break;}
                        }
                    if(!matches)continue;
                    MouthShape? shape=null;
                    if(entry.TryGetProperty("acs_overlay_type",out var type)&&type.ValueKind==JsonValueKind.Number&&type.TryGetInt32(out int number)&&number is >=0 and <=6)shape=(MouthShape)number;
                    foreach(string key in (string[])["position","shape","name"])
                        if(shape==null&&entry.TryGetProperty(key,out var name)&&name.ValueKind==JsonValueKind.String&&Enum.TryParse<MouthShape>(name.GetString(),true,out var parsed)&&Enum.IsDefined(parsed))shape=parsed;
                    int px=0,py=0;
                    if(entry.TryGetProperty("placement",out var placement)&&placement.ValueKind==JsonValueKind.Array&&placement.GetArrayLength()==2
                        &&placement[0].TryGetInt32(out int x)&&placement[1].TryGetInt32(out int y)){px=x;py=y;}
                    bool? replace=entry.TryGetProperty("replace_flag",out var flag)&&flag.ValueKind==JsonValueKind.Number&&flag.TryGetInt32(out int f)?f!=0:null;
                    metadataPath=candidate;
                    return shape==null?new(null,MouthMappingSource.None,$"{Path.GetFileName(candidate)} lists this file without a valid shape.",px,py,replace)
                        :new(shape,MouthMappingSource.Metadata,$"{Path.GetFileName(candidate)}: {shape} (ACS type {(int)shape}), placement ({px}, {py}).",px,py,replace);
                }
            }
            catch(Exception ex)when(ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException){}
        }
        return null;
    }
    static string Normalize(string path)=>path.Replace('\\','/');

    public static MouthMappingSuggestion Suggest(string pngPath)=>FromMetadata(pngPath,out _) is {Shape:not null} metadata?metadata:FromFileName(pngPath);
}

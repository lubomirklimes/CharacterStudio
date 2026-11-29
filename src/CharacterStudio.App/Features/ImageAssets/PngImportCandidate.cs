using System.IO;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.App;

/// <summary>One PNG file reviewed for import: decoded once, re-mapped whenever palette options change. The source file is only read.
/// Trimming removes fully transparent margins (after alpha handling) and records where the kept rectangle was; nothing is resampled.</summary>
public sealed class PngImportCandidate
{
    public string Path {get;}
    public string FileName=>System.IO.Path.GetFileName(Path);
    public string Name=>System.IO.Path.GetFileNameWithoutExtension(Path);
    public PngImportSource? Source {get;}
    public string LoadError {get;}
    public PngImportPreview? Preview {get;private set;}
    public bool Trim {get;private set;}
    /// <summary>Kept rectangle in source pixels (whole image when not trimming).</summary>
    public PixelBounds Crop {get;private set;}
    public int SourceWidth=>Source?.Rgba.Width??0;
    public int SourceHeight=>Source?.Rgba.Height??0;
    PngImportCandidate(string path,PngImportSource? source,string error){Path=path;Source=source;LoadError=error;}

    public static PngImportCandidate Load(string path)
    {
        try
        {
            using var file=File.OpenRead(path);
            if(file.Length>PngImport.MaxFileBytes)throw new NotSupportedException($"PNG is {file.Length/1048576.0:0.#} MiB; the import limit is 4 MiB.");
            var bytes=new byte[checked((int)file.Length)];file.ReadExactly(bytes);
            return new(path,PngImportDecoder.DecodeSource(bytes),"");
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or OverflowException)
        {return new(path,null,ex.Message);}
    }

    public void Map(uint[] palette,byte key,PngMappingOptions options,bool trim)
    {
        Trim=trim;Preview=null;Crop=default;
        if(Source==null)return;
        Preview=PngImport.Map(Source,palette,key,options);
        Crop=trim?Preview.OpaqueBounds:new(0,0,Preview.Width,Preview.Height);
    }
    public bool IsEmpty=>Preview!=null&&Preview.OpaqueBounds.IsEmpty;
    public bool CanApply=>Preview is {CanApply:true}&&!Crop.IsEmpty&&Crop.Width<=PngImport.MaxDimension&&Crop.Height<=PngImport.MaxDimension;
    /// <summary>Visible indices of the kept rectangle.</summary>
    public byte[] Visible=>Preview!.Crop(Crop);
    /// <summary>The converted (indexed) result of the kept rectangle for previews.</summary>
    public RgbaBitmap? ConvertedCrop
    {
        get
        {
            if(Preview==null||Crop.IsEmpty)return null;
            var full=Preview.ConvertedRGBA.ToArray();var result=new byte[Crop.Width*Crop.Height*4];
            for(int y=0;y<Crop.Height;y++)full.AsSpan(((Crop.Y+y)*Preview.Width+Crop.X)*4,Crop.Width*4).CopyTo(result.AsSpan(y*Crop.Width*4));
            return new(Crop.Width,Crop.Height,result);
        }
    }
    /// <summary>One-line state for lists and validation columns.</summary>
    public string Status=>LoadError.Length>0?LoadError:Preview==null?"Not mapped.":!Preview.CanApply?Preview.RefusalReason:
        IsEmpty?"Image is fully transparent after alpha handling; nothing to import.":"Ready.";
    public string Detail
    {
        get
        {
            if(Source==null)return LoadError;
            string size=$"{SourceWidth} × {SourceHeight}"+(Trim&&!Crop.IsEmpty&&(Crop.Width!=SourceWidth||Crop.Height!=SourceHeight)?$" → trimmed {Crop.Width} × {Crop.Height} at ({Crop.X}, {Crop.Y})":"");
            string encoding=Source.Info?.Encoding??"";
            return $"{size} · {encoding}"+(Preview!=null?$"\n{Preview.Summary} · {Preview.UsedColors} palette colors used":"")+
                (Source.Info is {Notices.Count:>0} info?"\n"+string.Join(" ",info.Notices):"");
        }
    }
}

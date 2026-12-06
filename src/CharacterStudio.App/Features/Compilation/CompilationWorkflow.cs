using System.IO;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

public sealed partial class CharacterEditorViewModel
{
    public event Action? CompileRequested;
    public RelayCommand CompileCommand { get;private set; }=null!;
    /// <summary>Why <paramref name="destination"/> cannot receive a compiled character (not an .acs name, or a file or folder already exists
    /// there), or null when it can. The Compile dialog asks for another name instead of starting a compilation that would be refused.</summary>
    public static string? CompileDestinationProblem(string destination)
    {
        string full;
        try{full=Path.GetFullPath(destination);}
        catch(Exception ex)when(ex is ArgumentException or NotSupportedException or PathTooLongException){return "Choose a valid .acs file name.";}
        if(!Path.GetExtension(full).Equals(".acs",StringComparison.OrdinalIgnoreCase))return "Choose a file name ending in .acs.";
        if(File.Exists(full)||Directory.Exists(full))
            return $"{Path.GetFileName(full)} already exists. Compile never replaces an existing file; choose a new file name.";
        return null;
    }
    static bool DestinationExists(string destination){try{string full=Path.GetFullPath(destination);return File.Exists(full)||Directory.Exists(full);}catch(Exception ex)when(ex is ArgumentException or NotSupportedException or PathTooLongException){return false;}}
    /// <summary>A free file name next to <paramref name="destination"/>: name-2.acs, name-3.acs, ... (the name itself when it is free).</summary>
    public static string SuggestFreeCompileName(string destination)
    {
        string folder=Path.GetDirectoryName(Path.GetFullPath(destination))??"",stem=Path.GetFileNameWithoutExtension(destination);
        string candidate=Path.Combine(folder,stem+".acs");
        for(int n=2;(File.Exists(candidate)||Directory.Exists(candidate))&&n<10000;n++)candidate=Path.Combine(folder,$"{stem}-{n}.acs");
        return candidate;
    }
    public async Task<bool> CompileAsync(string destination)
    {
        var source=document;
        if(!CompileCommand.CanExecute(null)||source?.Project==null)return false;
        // Compilation never replaces a file: an existing destination is refused before anything starts.
        if(Path.GetExtension(destination).Equals(".acs",StringComparison.OrdinalIgnoreCase)&&DestinationExists(destination)&&CompileDestinationProblem(destination) is {} problem){FileStatus="Compile not started: "+problem;return false;}
        var token=BeginFileOperation($"Compiling current project edits → {destination}. Cancel is available.");
        try
        {
            var result=await Task.Run(()=>
            {
                token.ThrowIfCancellationRequested();var snapshot=source.Project.Snapshot();
                token.ThrowIfCancellationRequested();return AcsCompiler.Compile(snapshot,destination,token);
            },token);
            if(token.IsCancellationRequested||!ReferenceEquals(source,document))return false;
            FileStatus="Compiled and ACS-reader validated: "+Path.GetFullPath(destination)+". Project edits and save state retained.";
            return true;
        }
        catch(OperationCanceledException) {if(token==fileWork.Token)FileStatus="Compile cancelled; any completed publication is retained.";return false;}
        catch(Exception ex)when(IsExpected(ex)) {if(!token.IsCancellationRequested)FileStatus="Compile failed: "+ex.Message;return false;}
        finally {EndFileOperation(token);}
    }
}

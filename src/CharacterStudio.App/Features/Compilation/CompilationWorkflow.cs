using System.IO;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

public sealed partial class CharacterEditorViewModel
{
    public event Action? CompileRequested;
    public RelayCommand CompileCommand { get;private set; }=null!;
    public async Task<bool> CompileAsync(string destination)
    {
        var source=document;
        if(!CompileCommand.CanExecute(null)||source?.Project==null)return false;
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

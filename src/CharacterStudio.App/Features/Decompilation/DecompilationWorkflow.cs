using System.IO;
using CharacterStudio.Core;

namespace CharacterStudio.App;

public sealed partial class MainWindowViewModel
{
    Func<string,string,CancellationToken,Task> decompile=null!;
    public event Action? DecompileRequested;
    public RelayCommand DecompileCommand { get;private set; }=null!;
    public async Task DecompileAsync(string source,string destination)
    {
        if(disposed||changingHistory)return;
        long intent=++navigationIntent;
        if(!await ConfirmLeaveAsync()||intent!=navigationIntent||disposed)return;
        var token=BeginFileOperation($"Decompiling {source} → {destination}. Cancel is available; publication is all-or-nothing.");
        try
        {
            // ACS 1.5: a partial character needs an explicit decision before damaged animations are omitted (phase L6).
            var (proceed,partial)=await ConfirmLegacyImportAsync(source,token);
            if(!proceed){FileStatus="Partial ACS 1.5 import declined; nothing was written. The original file is unchanged.";return;}
            await (partial?decompilePartial:decompile)(source,destination,token);
            var project=await loadProject(destination,token);
            if(token.IsCancellationRequested)return;
            await InstallSourceAsync(new(new ProjectCharacterSource(project,Path.GetFullPath(destination))));
            if(!token.IsCancellationRequested)FileStatus="Decompiled and independently loaded: "+Path.GetFullPath(destination);
        }
        catch(OperationCanceledException) { if(token==fileWork.Token)FileStatus="Decompile cancelled. Any unpublished staging is cleaned; current session retained. A completed published project is never deleted."; }
        catch(Exception ex)when(IsExpected(ex)) { if(!token.IsCancellationRequested)Status=FileStatus="Decompile failed: "+ex.Message; }
        finally { EndFileOperation(token); }
    }
}

using System.IO;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>Phase 6C: File › Export › ACD… — writes the current project (applied edits included) as a Microsoft Agent Character
/// Description into a NEW folder, like Compile ACS works on a snapshot. The export report is kept in <see cref="LastAcdExport"/>.</summary>
public sealed partial class MainWindowViewModel
{
    public event Action? ExportAcdRequested;
    public RelayCommand ExportAcdCommand { get;private set; }=null!;
    /// <summary>The report of the last successful ACD export of this session (null before one).</summary>
    public AcdExportReport? LastAcdExport { get;private set; }
    /// <summary>Folder name suggested for a new ACD export.</summary>
    public string SuggestedAcdFolderName=>Path.GetFileName(ProjectDirectory??"character")+"-acd";
    void InitializeAcdExport()=>ExportAcdCommand=new(()=>ExportAcdRequested?.Invoke(),()=>!disposed&&!IsFileBusy&&!changingHistory&&IsProject&&!HasPendingEdits);
    public async Task<bool> ExportAcdAsync(string destination)
    {
        var source=document;string? original=ProjectDirectory;
        if(!ExportAcdCommand.CanExecute(null)||source?.Project==null)return false;
        var token=BeginFileOperation($"Exporting ACD → {destination}. Cancel is available.");
        try
        {
            var report=await Task.Run(()=>
            {
                token.ThrowIfCancellationRequested();var snapshot=source.Project.Snapshot();
                return AcdExporter.Export(snapshot,destination,null,original,token);
            },token);
            if(token.IsCancellationRequested||!ReferenceEquals(source,document))return false;
            LastAcdExport=report;
            int lossy=report.Lossy.Count;
            FileStatus=$"Exported ACD: {report.Acd} ({report.Animations} animations, {report.Images} images, {report.Sounds} sounds). "+
                (lossy==0?"Everything is represented.":$"{lossy} kind(s) of data not represented losslessly — see export-report.json.")+" Project edits and save state retained.";
            return true;
        }
        catch(OperationCanceledException) {if(token==fileWork.Token)FileStatus="ACD export cancelled; nothing was published.";return false;}
        catch(Exception ex)when(IsExpected(ex)) {if(!token.IsCancellationRequested)FileStatus="ACD export failed: "+ex.Message;return false;}
        finally {EndFileOperation(token);}
    }
}

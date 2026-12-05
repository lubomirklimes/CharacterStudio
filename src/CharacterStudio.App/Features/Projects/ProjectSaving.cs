using System.Globalization;
using System.IO;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

public sealed partial class CharacterEditorViewModel
{
    string projectRevision="";
    public Task SaveTask { get; private set; }=Task.CompletedTask;
    public bool HasPendingDurationEdit => IsProject && selectedFrame>=0 && selectedFrame<FrameRows.Length &&
        (!ushort.TryParse(DurationTicksText,NumberStyles.None,CultureInfo.InvariantCulture,out var ticks) || ticks!=FrameRows[selectedFrame].Ticks);
    public bool HasPendingEdits=>HasPendingDurationEdit||HasPendingLayerEdit||HasPendingControlEdit||HasPendingMouthEdit;
    public string PendingEditNotice => HasPendingMouthEdit ? "Mouth draft - Apply or revert before saving." : HasPendingControlEdit ? "Control draft - Apply or revert before saving." : HasPendingLayerEdit ? "Layer draft - Apply or reselect the layer before saving." : HasPendingDurationEdit ? "Duration draft — Apply or revert before saving." : "";
    bool CanSaveProject => !disposed&&!IsFileBusy&&!exporting&&!changingHistory&&IsProject&&IsDirty&&!HasPendingEdits;

    public async Task<bool> SaveAsync()
    {
        if(HasPendingEdits){FileStatus=PendingEditNotice;return false;}
        var source=document;var editHistory=history;string? directory=ProjectDirectory;
        if(disposed||IsFileBusy||exporting||changingHistory||source?.Project==null||editHistory==null||directory==null)return false;
        if(!IsDirty){FileStatus="Project is already saved.";return true;}
        long revision=editHistory.Revision;bool committed=false;
        var token=BeginFileOperation("Saving applied project edits…");
        try
        {
            var result=await Task.Run(()=>ProjectPersistence.Save(source.Project.Snapshot(),directory,projectRevision,token),token);
            committed=true;
            if(!ReferenceEquals(source,document)||!ReferenceEquals(editHistory,history))return false;
            projectRevision=result.Revision;
            if(editHistory.Revision==revision){editHistory.MarkSaved();IsDirty=editHistory.IsDirty;}
            FileStatus="Saved project: "+directory+(HasPendingDurationEdit?". Pending draft was not saved.":"")+
                (result.Warning==null?"":". "+result.Warning);
            RefreshProjectCommands();ReportDocumentLocation();return true;
        }
        catch(OperationCanceledException){if(token==fileWork.Token)FileStatus="Save cancelled before publication; project and applied edits retained.";return false;}
        catch(Exception ex)when(IsExpected(ex)){if(token==fileWork.Token)FileStatus="Save failed: "+ex.Message+" Use Save As for a separate copy.";return false;}
        finally{EndFileOperation(token,committed);}
    }
    public async Task<bool> SaveAsAsync(string destination)
    {
        var source=document;var editHistory=history;
        if(HasPendingEdits){FileStatus=PendingEditNotice;return false;}
        if(disposed||IsFileBusy||exporting||changingHistory||source?.Project==null||editHistory==null)return false;
        bool publishedCopy=false;
        var token=BeginFileOperation("Saving a complete project snapshot → "+destination+". The current project directory will remain unchanged.");
        try
        {
            await Task.Run(()=>
            {
                token.ThrowIfCancellationRequested();var snapshot=source.Project.Snapshot();token.ThrowIfCancellationRequested();snapshot.Save(destination,token);
            },token);
            publishedCopy=true;
            // Success requires standalone validation after publication, never just a completed write.
            var published=await loadProject(destination,token);
            if(token.IsCancellationRequested||!ReferenceEquals(source,document))return false;
            ProjectDirectory=Path.GetFullPath(destination);source.RelocateProject(ProjectDirectory);Changed(nameof(ProjectDirectory));
            projectRevision=published.OriginRevision;editHistory.MarkSaved();IsDirty=editHistory.IsDirty;
            var c=source.Character;Details=$"{c.Names.FirstOrDefault()?.Name??Path.GetFileName(ProjectDirectory)} · {c.Width}×{c.Height} px · {c.Animations.Length} animations\n{source.Source}";
            FileStatus="Saved and standalone-validated: "+ProjectDirectory+". Previous project directory preserved.";
            ReportDocumentLocation();
            return true;
        }
        catch(OperationCanceledException) { if(token==fileWork.Token)FileStatus=publishedCopy?"Save As cancelled after publishing a new copy at "+destination+". The current project and edits are retained.":"Save cancelled before publication; current project and edits retained.";return false; }
        catch(Exception ex)when(IsExpected(ex)) {if(!token.IsCancellationRequested)FileStatus="Save failed; current edits and prior project retained: "+ex.Message;return false;}
        finally {EndFileOperation(token);}
    }
}

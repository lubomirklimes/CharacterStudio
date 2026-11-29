using System.IO;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

public enum UnsavedChoice { SaveAs,Discard,Cancel,Save }

public sealed partial class MainWindowViewModel
{
    Func<string,CancellationToken,Task<ProjectDocument>> loadProject=null!;
    CancellationTokenSource fileWork=new();
    bool fileBusy;
    string fileStatus="",mode="Original ACS viewer";
    long navigationIntent;
    public Func<Task<UnsavedChoice>>? UnsavedChangesPrompt {get;set;}
    public Func<Task<string?>>? SaveAsPathPrompt {get;set;}
    public bool IsProject=>document?.Project!=null;
    public bool IsFileBusy { get=>fileBusy;private set { if(Set(ref fileBusy,value))RefreshCommands(); } }
    public string FileStatus { get=>fileStatus;private set=>Set(ref fileStatus,value); }
    public string ModeText { get=>mode;private set=>Set(ref mode,value); }
    public string? ProjectDirectory { get;private set; }
    public event Action? SaveAsRequested;
    public RelayCommand CancelFileCommand { get;private set; }=null!;
    public RelayCommand SaveProjectCommand { get;private set; }=null!;
    public RelayCommand SaveAsCommand { get;private set; }=null!;
    void InitializeProjectWorkflow(Func<string,CancellationToken,Task<ProjectDocument>>? projectLoader,Func<string,string,CancellationToken,Task>? decompiler)
    {
        loadProject=projectLoader??((path,token)=>Task.Run(()=>ProjectDocument.Open(path,cancellation:token),token));
        decompile=decompiler??((source,destination,token)=>Task.Run(()=>ProjectStore.Decompile(source,destination,token),token));
        DecompileCommand=new(()=>DecompileRequested?.Invoke(),()=>!disposed&&!IsFileBusy);
        SaveProjectCommand=new(()=>SaveTask=SaveAsync(),()=>CanSaveProject);
        SaveAsCommand=new(()=>SaveAsRequested?.Invoke(),()=>!disposed&&!IsFileBusy&&!exporting&&!changingHistory&&IsProject&&!HasPendingEdits);
        CompileCommand=new(()=>CompileRequested?.Invoke(),()=>!disposed&&!IsFileBusy&&!changingHistory&&IsProject&&!HasPendingEdits&&string.IsNullOrEmpty(DurationError));
        CancelFileCommand=new(()=>fileWork.Cancel(),()=>!disposed&&IsFileBusy);
        InitializeAcdExport();
    }
    void RefreshProjectCommands()
    { DecompileCommand?.Refresh();CancelFileCommand?.Refresh();SaveProjectCommand?.Refresh();SaveAsCommand?.Refresh();CompileCommand?.Refresh();ExportAcdCommand?.Refresh();RefreshDurationCommands(); }
    CancellationToken BeginFileOperation(string message)
    {
        fileWork.Cancel();fileWork.Dispose();fileWork=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        FileStatus=message;IsFileBusy=true;return fileWork.Token;
    }
    void EndFileOperation(CancellationToken token,bool committed=false)
    {
        if(token!=fileWork.Token)return;
        // A loader may complete normally after cancellation rather than throw.
        if(!committed&&token.IsCancellationRequested&&!FileStatus.Contains("cancelled",StringComparison.OrdinalIgnoreCase))
            FileStatus="Operation cancelled; current session retained. Any completed publication is retained.";
        IsFileBusy=false;
    }
    string CaptureEditorDrafts()=>System.Text.Json.JsonSerializer.Serialize(new {DurationTicksText,LayerXText,LayerYText,LayerImageId,SelectedFrameSound,ControlExitTarget,Branches=BranchDrafts.Select(b=>new{b.Enabled,b.Target,b.Probability}),AnimationReturnMode,AnimationReturnName,SelectedEditableStateIndex,StateNameText,StateAnimationsText,MouthEditorShape,MouthEditorImageId,MouthEditorX,MouthEditorY,MouthEditorReplace});
    async Task<bool> ConfirmLeaveAsync()
    {
        if(!IsDirty&&!HasPendingEdits)return true;
        var current=document;long revision=history?.Revision??0;string draft=CaptureEditorDrafts();
        var choice=UnsavedChangesPrompt==null?UnsavedChoice.Cancel:await UnsavedChangesPrompt();
        if(!ReferenceEquals(current,document)||revision!=(history?.Revision??0)||draft!=CaptureEditorDrafts())return false;
        if(choice==UnsavedChoice.Cancel)return false;
        if(choice==UnsavedChoice.Discard)return true;
        if(choice==UnsavedChoice.Save)return await SaveAsync()&&!IsDirty&&!HasPendingEdits;
        string? destination=SaveAsPathPrompt==null?null:await SaveAsPathPrompt();
        if(destination==null||!ReferenceEquals(current,document)||revision!=(history?.Revision??0)||draft!=CaptureEditorDrafts())return false;
        return await SaveAsAsync(destination)&&!IsDirty;
    }
    public async Task<bool> RequestCloseAsync()
    {
        if(IsFileBusy) {fileWork.Cancel();FileStatus="Cancelling the file operation. Close again after it finishes; current project is retained.";return false;}
        if(changingHistory)return false;
        long intent=++navigationIntent;return await ConfirmLeaveAsync()&&intent==navigationIntent;
    }
    public Task OpenProjectAsync(string path)=>OpenSourceAsync(path,true);
    async Task OpenSourceAsync(string path,bool project,bool leaveConfirmed=false)
    {
        if(disposed||changingHistory)return;
        long intent=++navigationIntent;
        if(!leaveConfirmed&&!await ConfirmLeaveAsync()||intent!=navigationIntent||disposed)return;
        var token=BeginFileOperation("Opening "+path);
        try
        {
            string directory=project&&Path.GetFileName(path).Equals(ProjectStore.ManifestName,StringComparison.OrdinalIgnoreCase)?Path.GetDirectoryName(path)!:path;
            var source=project?new PreviewSource(new ProjectCharacterSource(await loadProject(directory,token),Path.GetFullPath(directory))):await OpenCharacterFileAsync(path,token);
            if(token.IsCancellationRequested)return;
            await InstallSourceAsync(source);
            if(!token.IsCancellationRequested)FileStatus=project?"Standalone project opened: "+ProjectDirectory+(source.Project?.RecoveryNotice==null?"":". "+source.Project.RecoveryNotice)
                :source.Legacy is {} legacy?$"Original ACS {legacy.Header.Version} opened (read-only): {SourcePath}"+(legacy.IsPartial?$" · {legacy.Unavailable.Count} damaged animation(s) unavailable":""):"Original ACS opened: "+SourcePath;
        }
        catch(OperationCanceledException) { if(token==fileWork.Token)FileStatus="Operation cancelled; current session retained."; }
        catch(Exception ex)when(IsExpected(ex)) { if(!token.IsCancellationRequested)Status=FileStatus="Cannot open "+path+": "+ex.Message; }
        finally { EndFileOperation(token); }
    }
    async Task InstallSourceAsync(PreviewSource source)
    {
        // The previous character's resources and presented frames are released (phase 4); its pending work is cancelled first.
        ReplaceWork();ClearPreview();var replaced=document;document=source;if(!ReferenceEquals(replaced,source))replaced?.Dispose();selectedIndex=-1;Changed(nameof(SelectedAnimationIndex));
        SourcePath=source.Project==null?source.Source:null;ProjectDirectory=source.Project==null?null:Path.GetDirectoryName(source.Source);
        Changed(nameof(SourcePath));Changed(nameof(ProjectDirectory));Changed(nameof(IsProject));ModeText=IsProject?"Editable ACS project":"Original ACS viewer";
        projectRevision=source.Project?.OriginRevision??"";NotifyLegacy();
        ResetEditorSession();
        var c=source.Character;
        Details=$"{c.Names.FirstOrDefault()?.Name??Path.GetFileName(source.Source)} · {c.Width}×{c.Height} px · {c.Animations.Length} animations\n{source.Source}";
        AnimationNames=c.Animations.Select(a=>a.Name).ToArray();RequestAnimationIndex=0;LoadStates(c);
        Changed(nameof(PreviewWidth));Changed(nameof(PreviewHeight));RefreshCommands();
        if(names.Length==0) {Status="This character has no animations.";return;}
        SelectedAnimationIndex=Math.Max(0,Array.FindIndex(c.Animations,a=>a.Name.Equals("Greet",StringComparison.OrdinalIgnoreCase)));
        await SelectionTask;
        DocumentInstalled?.Invoke();ReportDocumentLocation();
    }
    /// <summary>Raised after a character or project becomes the current document (open, decompile).</summary>
    public event Action? DocumentInstalled;
    /// <summary>Raised with (path, isProject, character name) whenever a document location was opened or saved successfully.</summary>
    public event Action<string,bool,string>? DocumentLocationUsed;
    void ReportDocumentLocation()
    {
        if(document==null)return;
        string name=document.Character.Names.FirstOrDefault()?.Name??"";
        DocumentLocationUsed?.Invoke(document.Source,IsProject,name);
    }
}

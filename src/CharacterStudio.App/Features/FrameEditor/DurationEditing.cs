using System.ComponentModel;
using System.Globalization;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.App;

public sealed record EditorFrameRow(int Index,ushort Ticks,int Layers,string Controls, double StartMs=0, Func<System.Windows.Media.Imaging.BitmapSource?>? ThumbnailSource=null)
{
    /// <summary>The frame as the raw preview shows it (hold rule applied), produced on demand by the document's shared presenter:
    /// the virtualized timeline only asks for the items it realizes, so a long animation does not keep a bitmap per frame.</summary>
    public System.Windows.Media.Imaging.BitmapSource? Thumbnail=>ThumbnailSource?.Invoke();
    public string TimeLabel=>$"{StartMs:0} ms + {Milliseconds} ms";
    public int Milliseconds=>Ticks*10;
    public double TimelineWidth=>Math.Clamp(64+Ticks*2,88,320);
    /// <summary>One-based frame number for display; <see cref="Index"/> stays the zero-based source index.</summary>
    public int Number=>Index+1;
    public string Label=>$"Frame {Number}   {Ticks} ticks / {Milliseconds} ms   · {Layers} {(Layers==1?"layer":"layers")}";
    /// <summary>Display text for a raw exit value: -2 continues, -1 ends, otherwise a zero-based target shown one-based.</summary>
    public static string ExitText(int exit)=>exit switch {-2=>"continue",-1=>"end",>=0=>$"frame {exit+1}",_=>$"end ({exit})"};
    /// <summary>Mouth, sound, branch and exit-route indicators shown on the timeline thumbnail.</summary>
    public FrameMarkers Markers { get; init; }=FrameMarkers.None;
    /// <summary>Comparison and repair review state (reference frame, analysis result, repair status); updated in place.</summary>
    public FrameReview Review { get; } = new();
    /// <summary>Item text used by UI Automation for the timeline entry; the same "Frame N" name the item template exposes.
    /// (The compiler-generated record text listed every member, including the thumbnail, on each automation query.)</summary>
    public override string ToString()=>$"Frame {Number}";
    public string ToolTip=>$"Frame {Number} · {Milliseconds} ms"+(Markers.Any?Environment.NewLine+string.Join(Environment.NewLine,new[]{Markers.Mouth,Markers.Sound,Markers.Branch,Markers.Exit}.Where(m=>m!=null)):"");
}

public sealed partial class CharacterEditorViewModel : IDataErrorInfo
{
    EditorFrameRow[] frameRows=[];
    int selectedFrame=-1;
    bool refreshingFrames,dirty;
    bool changingHistory;
    ProjectEditHistory? history;
    string durationText="",editStatus="";
    public EditorFrameRow[] FrameRows { get=>frameRows;private set=>Set(ref frameRows,value); }
    public int SelectedFrameIndex
    {
        get=>selectedFrame;
        set
        {
            if(refreshingFrames||value<0&&FrameRows.Length>0)return;
            using var _=Notifications();
            if(changingHistory&&value>=0)frameChosenDuringRefresh=value;
            if(Set(ref selectedFrame,value)) {
                if(!timelineSelection.Contains(value)){timelineSelection=value>=0?[value]:[];Changed(nameof(TimelineSelection));Changed(nameof(TimelineSelectionText));}
                ReloadSelectedFrameEditors();if(CanSeekFrame)SeekSelectedFrame();}
        }
    }
    public EditorFrameRow? SelectedFrameRow
    {
        get=>FrameRows.ElementAtOrDefault(selectedFrame);
        set
        {
            if(refreshingFrames)return;
            if(value==null){if(FrameRows.Length==0)SelectedFrameIndex=-1;return;}
            if(value.Index>=0&&value.Index<FrameRows.Length&&FrameRows[value.Index]==value)SelectedFrameIndex=value.Index;
        }
    }
    /// <summary>The timeline selection drives the preview in both read-only ACS and editable project sessions.</summary>
    public bool CanSeekFrame=>!disposed&&!IsFileBusy&&!changingHistory&&decoded!=null&&timeline!=null&&selectedFrame>=0&&selectedFrame<FrameRows.Length;
    public string SelectedFrameSummary=>SelectedFrameRow is {} row?$"Frame {row.Number} of {FrameRows.Length}  ·  {row.Ticks} ticks ({row.Milliseconds} ms)  ·  {row.Layers} {(row.Layers==1?"layer":"layers")}":"No frame selected";
    public bool CanEditDuration=>!disposed&&!IsFileBusy&&!changingHistory&&IsProject&&decoded!=null&&selectedFrame>=0&&selectedFrame<FrameRows.Length;
    public bool IsDirty {get=>dirty;private set {if(Set(ref dirty,value)){ModeText=IsProject?(value?"Editable ACS project * (unsaved)":"Editable ACS project"):"Original ACS viewer";SaveProjectCommand?.Refresh();}} }
    public string DurationTicksText {get=>durationText;set {if(Set(ref durationText,value))RefreshDurationCommands();} }
    public string DurationError=>!IsProject||selectedFrame<0||ushort.TryParse(durationText,NumberStyles.None,CultureInfo.InvariantCulture,out _)?"":"Enter a whole number from 0 to 65535 ticks (1 tick = 10 ms).";
    public string DurationMilliseconds=>selectedFrame<0?"Select a source frame.":ushort.TryParse(durationText,NumberStyles.None,CultureInfo.InvariantCulture,out var ticks)?$"{ticks*10} ms · exact source ticks":"Invalid tick duration";
    /// <summary>Compact unit text beside the header duration field: "ticks · 80 ms".</summary>
    public string DurationUnitText=>ushort.TryParse(durationText,NumberStyles.None,CultureInfo.InvariantCulture,out var t)?$"ticks · {t*10} ms":"ticks";
    public string EditStatus {get=>editStatus;private set=>Set(ref editStatus,value);}
    public string Error=>DurationError;
    public string this[string columnName]=>columnName==nameof(DurationTicksText)?DurationError:"";
    public RelayCommand ApplyDurationCommand {get;private set;}=null!;
    public RelayCommand ShowFrameCommand {get;private set;}=null!;
    public RelayCommand UndoCommand {get;private set;}=null!;
    public RelayCommand RedoCommand {get;private set;}=null!;
    public Task EditorTask {get;private set;}=Task.CompletedTask;
    void InitializeDurationEditing()
    {
        ApplyDurationCommand=new(ApplyDuration,()=>CanEditDuration&&!HasPendingLayerEdit&&!HasPendingControlEdit&&!HasPendingMouthEdit&&DurationError.Length==0);
        ShowFrameCommand=new(SeekSelectedFrame,()=>CanEditDuration);
        UndoCommand=new(()=>EditorTask=NavigateHistoryAsync(false),()=>!disposed&&!IsFileBusy&&!changingHistory&&!refreshingStructure&&!HasPendingEdits&&history?.CanUndo==true);
        RedoCommand=new(()=>EditorTask=NavigateHistoryAsync(true),()=>!disposed&&!IsFileBusy&&!changingHistory&&!refreshingStructure&&!HasPendingEdits&&history?.CanRedo==true);
    }
    void RefreshDurationCommands()
    {
        Changed(nameof(CanEditDuration));Changed(nameof(CanSeekFrame));Changed(nameof(SelectedFrameSummary));Changed(nameof(DurationError));Changed(nameof(DurationMilliseconds));Changed(nameof(DurationUnitText));
        ApplyDurationCommand?.Refresh();ShowFrameCommand?.Refresh();UndoCommand?.Refresh();RedoCommand?.Refresh();
        CompileCommand?.Refresh();ExportAcdCommand?.Refresh();SaveProjectCommand?.Refresh();SaveAsCommand?.Refresh();
        Changed(nameof(HasPendingDurationEdit));Changed(nameof(PendingEditNotice));RefreshLayerCommands();RefreshControlCommands();
    }
    void ResetEditorSession()
    { history=document?.Project==null?null:new(document.Project.Model);IsDirty=false;selectedFrame=-1;FrameRows=[];Changed(nameof(SelectedFrameIndex));Changed(nameof(SelectedFrameRow));LoadDurationText(); }
    void LoadFrameRows(int preferred=0)
    {
        using var _=Notifications();
        var frames=document?.Character.Animations.ElementAtOrDefault(selectedIndex)?.Frames??[];
        refreshingFrames=true;double start=0;
        FrameRows=frames.Select((f,i)=>{double at=start;start+=Math.Max(1,f.DurationTicks*10);return new EditorFrameRow(i,f.DurationTicks,f.Layers.Length,
            $"exit {EditorFrameRow.ExitText(f.ExitFrame)} · sound {f.Sound} · {f.Branches.Length} branches · {f.MouthOverlayBytes.Length/14} mouths",at,PreviewThumbnail(i)){Markers=FrameMarkers.From(f,i,frames.Length)};}).ToArray();
        selectedFrame=frames.Length==0?-1:Math.Clamp(preferred,0,frames.Length-1);
        timelineSelection=selectedFrame>=0?[selectedFrame]:[];Changed(nameof(TimelineSelection));Changed(nameof(TimelineSelectionText));
        Changed(nameof(SelectedFrameIndex));Changed(nameof(SelectedFrameRow));refreshingFrames=false;LoadDurationText();LoadLayerRows();LoadControlDrafts();RefreshDurationCommands();
    }
    /// <summary>A lazy thumbnail of raw-preview frame <paramref name="frame"/> as prepared now (null when no preview of that frame exists,
    /// as before); it is composed through the shared presenter only when the timeline realizes the item.</summary>
    Func<System.Windows.Media.Imaging.BitmapSource?>? PreviewThumbnail(int frame)
    {
        var doc=document;int animation=previewAnimation;
        if(doc==null||animation<0||frame>=previewFrames)return null;
        return ()=>
        {
            try{return doc.Frames.Frame(animation,doc.Resources.SequentialSource(animation,frame));}
            catch(Exception ex)when(IsExpected(ex)||ex is InvalidOperationException or IndexOutOfRangeException){return null;}
        };
    }
    void LoadDurationText()
    {
        DurationTicksText=selectedFrame>=0&&selectedFrame<FrameRows.Length?FrameRows[selectedFrame].Ticks.ToString(CultureInfo.InvariantCulture):"";
        EditStatus="";
        RefreshDurationCommands();
    }
    /// <summary>Commits the duration draft through the existing Apply command (Enter or focus loss). Invalid drafts stay with their error.</summary>
    public bool CommitDurationDraft(){if(!HasPendingDurationEdit||!ApplyDurationCommand.CanExecute(null))return false;ApplyDurationCommand.Execute(null);return true;}
    /// <summary>Discards the duration draft (Esc).</summary>
    public void RevertDurationDraft()=>LoadDurationText();
    void ReloadSelectedFrameEditors()
    {
        Changed(nameof(SelectedFrameRow));LoadDurationText();LoadLayerRows();LoadControlDrafts();RefreshDurationCommands();
    }
    /// <summary>Moves the shared frame selection to the frame the preview came to rest on, without seeking or
    /// cancelling playback. Pending drafts keep their frame, so the selection follows only when nothing is unapplied.</summary>
    void FollowPreviewFrame(int frame)
    {
        if(frame==selectedFrame||frame<0||frame>=FrameRows.Length||refreshingFrames||changingHistory||refreshingStructure||HasPendingEdits)return;
        using var _=Notifications();
        selectedFrame=frame;timelineSelection=[frame];Changed(nameof(TimelineSelection));Changed(nameof(TimelineSelectionText));Changed(nameof(SelectedFrameIndex));ReloadSelectedFrameEditors();
    }
    void SeekSelectedFrame()
    {
        if(!CanSeekFrame)return;
        using var _=Notifications();
        // Choosing a frame moves the raw preview only; an active runtime session keeps running and stays on screen.
        // Edits that change the project reset the session before they get here.
        if(!RequestSessionActive){ResetRequests();ClearVisemes();}
        branchTimeline?.Cancel();semanticPreview=false;Changed(nameof(SemanticPreview));
        double start=decoded!.DurationsMs.Take(selectedFrame).Sum(d=>Math.Max(1,d));
        timeline!.Restart(0);timeline.Pause(start);drawn=-1;Render();RefreshCommands();
    }
    void ApplyDuration()
    {
        if(!CanEditDuration||!ushort.TryParse(durationText,NumberStyles.None,CultureInfo.InvariantCulture,out var ticks))return;
        var frame=document!.Project!.Model.Animations[selectedIndex].Frames[selectedFrame];
        if(frame.DurationTicks==ticks) {EditStatus="No change; duration is already "+ticks+" ticks.";return;}
        history!.SetDuration(selectedIndex,selectedFrame,ticks);IsDirty=history.IsDirty;RefreshEditedTiming(selectedIndex,selectedFrame);
        EditStatus=$"Changed frame {selectedFrame+1} to {ticks} ticks / {ticks*10} ms.";
    }
    async Task NavigateHistoryAsync(bool redo)
    {
        var doc=document;if(doc?.Project==null||history==null)return;
        if(HasPendingEdits){EditStatus="Apply or revert pending drafts before navigating history.";return;}
        bool structural=false;changingHistory=true;RefreshDurationCommands();
        try
        {
            await QuiesceStructureReadersAsync();
            if(!ReferenceEquals(document,doc)||disposed)return;
            var edit=redo?history.Redo():history.Undo();if(edit==null)return;
            IsDirty=history.IsDirty;structural=edit.StructureChanged;AssetEditStatus="";   // the last asset action's text no longer describes the project
            if(structural)
            {
                await RefreshStructureAsync((redo?edit.AfterSelection:edit.BeforeSelection)??CurrentStructureSelection());
                StructureStatus=$"{(redo?"Redo":"Undo")}: {edit.Description}.";
            }
            else
            {
                doc.RefreshCharacter();LoadStates(doc.Character);Changed(nameof(LoadedCharacter));
                if(edit.Animation>=0&&selectedIndex!=edit.Animation){SelectedAnimationIndex=edit.Animation;await SelectionTask;}
                if(!ReferenceEquals(document,doc)||disposed)return;
                changingHistory=false;
                int restoreFrame=Math.Max(0,edit.Frame<0?selectedFrame:edit.Frame);
                if(edit.PixelsChanged||decoded==null)await RefreshEditedVisualsAsync(restoreFrame,Math.Max(0,selectedLayer));
                else RefreshEditedTiming(edit.Animation<0?selectedIndex:edit.Animation,restoreFrame);
                if((redo?edit.AfterSelection:edit.BeforeSelection) is {} restored)SetTimelineSelection(restored.Frames??[restored.Frame],restored.Frame);
            }
            EditStatus=$"{(redo?"Redo":"Undo")}: {edit.Description}.";
        }
        catch(Exception ex)when(IsExpected(ex)||ex is InvalidOperationException){EditStatus=StructureStatus=ex.Message;}
        finally
        {
            changingHistory=false;refreshingStructure=false;Changed(nameof(SelectedAnimationIndex));RefreshDurationCommands();
            if(structural&&ReferenceEquals(document,doc)&&!disposed)
            {
                // Seeking re-renders the preview (its playback state also reaches the status bar); report the Undo/Redo last.
                SeekSelectedFrame();if(StructureStatus.Length>0)StructureStatus=StructureStatus;
            }
        }
    }
    void RefreshEditedTiming(int animation,int frame)
    {
        var selectedGroup=TimelineSelection;
        // A timing edit changes the character the runtime session was built from: end the session (explicit, not via selection).
        ResetRequests();ClearVisemes();
        document!.RefreshCharacter();
        if(animation!=selectedIndex)return;
        // Pixels are immutable and unchanged by a duration edit; rebuild deadlines without re-decoding them.
        decoded=decoded! with { DurationsMs=document.Character.Animations[animation].Frames.Select(f=>f.DurationTicks*10).ToArray() };
        timeline=new(decoded.DurationsMs){Loop=Loop};LoadFrameRows(frame);SetTimelineSelection(selectedGroup.Contains(frame)?selectedGroup:[frame],frame);SeekSelectedFrame();
    }
}

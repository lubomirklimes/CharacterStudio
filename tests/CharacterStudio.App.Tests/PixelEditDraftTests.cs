using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.App.Tests;

public sealed class PixelEditDraftTests
{
    sealed class Fixture
    {
        public byte[] Data=[0,1,2,3,4,5,6,7,8,9,10,11];
        public int Calls;
        public bool Accept=true;
        public TaskCompletionSource<bool>? Completion;
        readonly Stack<byte[]> undo=[],redo=[];
        public PixelEditorSession Session {get;}
        public Fixture()
        {
            Session=new("shared",4,3,Enumerable.Range(0,16).Select(i=>(uint)i).ToArray(),15,()=>Data.ToArray(),async pixels=>
            {
                Calls++;
                if(Completion!=null)await Completion.Task;
                if(!Accept)return false;
                undo.Push(Data.ToArray());Data=pixels.ToArray();redo.Clear();return true;
            },forward=>
            {
                var source=forward?redo:undo;var target=forward?undo:redo;
                if(source.Count>0){target.Push(Data.ToArray());Data=source.Pop();}
                return Task.CompletedTask;
            },forward=>(forward?redo:undo).Count>0,()=>"status");
        }
    }

    [UiFact] public async Task MoveIsOneClippedOpaqueOverwriteWithExactUndoRedo()
    {
        var f=new Fixture();var draft=new PixelEditDraft(f.Session);var original=f.Data.ToArray();
        draft.Select(new(0,0,3,2));Assert.True(draft.BeginMove());
        draft.PlacePending(2,1);
        Assert.Equal(original,f.Data);Assert.Equal(new byte[]{15,15,15,3,15,15,0,1,8,9,4,5},draft.Pixels);
        Assert.True(await draft.CommitPendingAsync());Assert.Equal(1,f.Calls);Assert.False(draft.HasPending);
        Assert.Equal(new PixelRect(2,1,2,2),draft.Selection);
        Assert.True(await draft.NavigateAsync(false));Assert.Equal(original,f.Data);
        Assert.True(await draft.NavigateAsync(true));Assert.Equal(new byte[]{15,15,15,3,15,15,0,1,8,9,4,5},f.Data);
    }
    [UiFact] public async Task CancelAndNoOpNeverCallHistoryAndPreviewIsDetached()
    {
        var f=new Fixture();var draft=new PixelEditDraft(f.Session);var original=f.Data.ToArray();
        draft.Select(new(1,0,2,2));draft.Copy();Assert.True(draft.BeginPaste());draft.PlacePending(-1,1);
        Assert.Throws<InvalidOperationException>(()=>draft.Copy());
        Assert.Throws<InvalidOperationException>(()=>draft.Select(null));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>draft.ApplyAsync(original));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>draft.NavigateAsync(false));
        var display=draft.Pixels;display[0]=14;draft.CancelPending();
        Assert.Equal(new PixelRect(1,0,2,2),draft.Selection);Assert.Equal(original,draft.Pixels);Assert.Equal(0,f.Calls);
        draft.BeginPaste();Assert.False(await draft.CommitPendingAsync());Assert.Equal(0,f.Calls);
        Assert.False(await draft.ApplyAsync(original));Assert.Equal(0,f.Calls);
    }
    [UiFact] public async Task CutAndPasteRetainIndexZeroAndActualTransparentKey()
    {
        var f=new Fixture();f.Data=[0,15,2,3,4,5,6,7,8,9,10,11];var draft=new PixelEditDraft(f.Session);
        draft.Select(new(0,0,2,1));Assert.True(await draft.CutAsync());Assert.Equal(1,f.Calls);
        Assert.Equal(new byte[]{15,15,2,3,4,5,6,7,8,9,10,11},f.Data);
        draft.BeginPaste();draft.PlacePending(2,2);Assert.True(await draft.CommitPendingAsync());
        Assert.Equal(new byte[]{15,15,2,3,4,5,6,7,8,9,0,15},f.Data);Assert.Equal(2,f.Calls);
        draft.Select(new(0,0,2,1));Assert.False(await draft.ClearAsync());Assert.Equal(2,f.Calls);
    }
    [UiFact] public async Task ClipboardIsPrivateToSessionAndInvalidInputCannotMutate()
    {
        var first=new Fixture();var a=new PixelEditDraft(first.Session);a.Select(new(0,0,1,1));a.Copy();
        var second=new Fixture();var b=new PixelEditDraft(second.Session);
        Assert.False(b.HasClipboard);Assert.False(b.BeginPaste());Assert.False(await b.CutAsync());
        Assert.Throws<ArgumentOutOfRangeException>(()=>b.Select(new(0,0,int.MaxValue,1)));
        await Assert.ThrowsAsync<ArgumentException>(()=>b.ApplyAsync([0]));
        var invalid=second.Data.ToArray();invalid[0]=16;
        await Assert.ThrowsAsync<ArgumentException>(()=>b.ApplyAsync(invalid));
        Assert.Equal(0,second.Calls);
        first.Session.Palette[0]=0x12345678;
        Assert.Throws<InvalidOperationException>(()=>a.BeginPaste());Assert.Equal(0,first.Calls);
    }
    [UiFact] public async Task StalePreviewRefusesCommitWithoutOverwritingExternalEdit()
    {
        var f=new Fixture();var draft=new PixelEditDraft(f.Session);draft.Select(new(0,0,2,1));draft.BeginMove();draft.PlacePending(1,1);
        f.Data[11]=14;
        await Assert.ThrowsAsync<InvalidOperationException>(()=>draft.CommitPendingAsync());
        Assert.True(draft.HasPending);Assert.Equal(14,f.Data[11]);Assert.Equal(0,f.Calls);
        draft.CancelPending();draft.Reload();Assert.Equal(f.Data,draft.Pixels);
    }
    [UiFact] public async Task BusyCommitCannotBeDuplicatedAndRejectedCommitKeepsProjectExact()
    {
        var f=new Fixture();var draft=new PixelEditDraft(f.Session);var original=f.Data.ToArray();
        var changed=original.ToArray();changed[0]=14;f.Completion=new();
        var apply=draft.ApplyAsync(changed);Assert.True(draft.IsBusy);
        Assert.Throws<InvalidOperationException>(()=>draft.Copy());
        await Assert.ThrowsAsync<InvalidOperationException>(()=>draft.ApplyAsync(changed));
        f.Completion.SetResult(true);Assert.True(await apply);Assert.False(draft.IsBusy);Assert.Equal(1,f.Calls);
        f.Accept=false;Assert.False(await draft.ApplyAsync(original));Assert.Equal(changed,f.Data);Assert.Equal(changed,draft.Pixels);
    }
    [UiFact] public async Task EntirelyClippedPasteIsNoOpAndMoveCanEraseToOutside()
    {
        var f=new Fixture();var draft=new PixelEditDraft(f.Session);draft.Select(new(0,0,1,1));draft.Copy();
        draft.BeginPaste();draft.PlacePending(int.MaxValue,int.MinValue);
        Assert.False(await draft.CommitPendingAsync());Assert.Equal(0,f.Calls);Assert.Null(draft.Selection);
        draft.Select(new(0,0,1,1));draft.BeginMove();draft.PlacePending(-1,-1);
        Assert.True(await draft.CommitPendingAsync());Assert.Equal(15,f.Data[0]);Assert.Null(draft.Selection);Assert.Equal(1,f.Calls);
    }
    [UiFact] public async Task TransparentKeyOutsidePaletteRemainsAnExactIndex()
    {
        byte[] current=[0,1,254];int calls=0;
        var session=new PixelEditorSession("odd",3,1,[0xff112233,0x80112233],254,()=>current.ToArray(),data=>
        {
            calls++;current=data.ToArray();return Task.FromResult(true);
        },_=>Task.CompletedTask,_=>false,()=>"status");
        var draft=new PixelEditDraft(session);draft.Select(new(0,0,2,1));
        Assert.True(await draft.ClearAsync());Assert.Equal(new byte[]{254,254,254},current);Assert.Equal(1,calls);
        Assert.Equal(new uint[]{0xff112233,0x80112233},session.Palette);
    }
    [UiTheory][InlineData(0,3)][InlineData(2049,1)][InlineData(1,2049)]
    public void OversizedOrEmptySessionRefusesBeforeReading(int width,int height)
    {
        bool read=false;
        var session=new PixelEditorSession("oversized",width,height,[0],0,()=>{read=true;return [];},_=>Task.FromResult(false),_=>Task.CompletedTask,_=>false,()=>"");
        Assert.Throws<ArgumentException>(()=>new PixelEditDraft(session));Assert.False(read);
    }
}

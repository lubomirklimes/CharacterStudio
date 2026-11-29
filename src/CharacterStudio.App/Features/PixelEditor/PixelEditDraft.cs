using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;

namespace CharacterStudio.App;

/// <summary>
/// One pixel-window session. Clipboard and previews never enter the project until a single
/// successful commit. All arrays use visible top-down indices; persistence owns row padding.
/// </summary>
public sealed class PixelEditDraft
{
    readonly PixelEditorSession session;
    readonly uint[] palette;
    readonly string imageId;
    readonly int width,height;
    readonly byte transparent;
    byte[] committed;
    byte[]? clipboard,pendingSource,pendingBase,preview;
    int clipboardWidth,clipboardHeight,pendingWidth,pendingHeight;
    PixelRect? selectionBeforePending;

    public PixelEditDraft(PixelEditorSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        this.session=session;imageId=session.ImageId;width=session.Width;height=session.Height;
        transparent=session.TransparentIndex;palette=session.Palette.ToArray();
        if(width is <1 or >IndexedPixelOperations.MaxDimension||height is <1 or >IndexedPixelOperations.MaxDimension||palette.Length is <1 or >256)
            throw new ArgumentException($"Pixel sessions require dimensions 1..{IndexedPixelOperations.MaxDimension} and 1..256 palette entries.",nameof(session));
        committed=Read();
    }

    /// <summary>A detached display buffer, including the current pending preview when present.</summary>
    public byte[] Pixels=>(preview??committed).ToArray();
    public PixelRect? Selection {get;private set;}
    public PixelRect? PendingBounds {get;private set;}
    public bool HasPending=>pendingSource!=null;
    public bool HasClipboard=>clipboard!=null;
    public bool IsBusy {get;private set;}

    void RequireIdle(bool allowPending=false)
    {
        if(IsBusy)throw new InvalidOperationException("Wait for the current pixel operation to finish.");
        if(HasPending&&!allowPending)throw new InvalidOperationException("Apply or cancel the pending paste/move first.");
        if(session.ImageId!=imageId||session.Width!=width||session.Height!=height||session.TransparentIndex!=transparent||!session.Palette.AsSpan().SequenceEqual(palette))
            throw new InvalidOperationException("The indexed image or palette changed. Close and reopen this pixel editor.");
    }
    byte[] Read()
    {
        var data=session.ReadPixels();Validate(data);return data.ToArray();
    }
    void Validate(byte[] pixels)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        if(pixels.Length!=width*height)throw new ArgumentException("Supply exactly width × height visible indices.",nameof(pixels));
        foreach(byte index in pixels)
            if(index>=palette.Length&&index!=transparent)throw new ArgumentException("Pixel references an unavailable palette index.",nameof(pixels));
    }
    void Validate(PixelRect rect)
    {
        if(rect.Width<1||rect.Height<1||rect.X<0||rect.Y<0||(long)rect.X+rect.Width>width||(long)rect.Y+rect.Height>height)
            throw new ArgumentOutOfRangeException(nameof(rect),"Selection must be a nonempty rectangle inside this image.");
    }
    public void Select(PixelRect? rect)
    {
        RequireIdle();if(rect is {} value)Validate(value);Selection=rect;
    }
    public void Reload()
    {
        RequireIdle();committed=Read();
    }
    void RequireCurrent()
    {
        if(!Read().AsSpan().SequenceEqual(committed))
            throw new InvalidOperationException("The shared image changed while this draft was open. Cancel the draft and reload before editing.");
    }
    public bool Copy()
    {
        RequireIdle();RequireCurrent();if(Selection is not {} rect)return false;
        clipboard=IndexedPixelOperations.Copy(committed,width,height,rect);
        clipboardWidth=rect.Width;clipboardHeight=rect.Height;return true;
    }
    public async Task<bool> CutAsync()
    {
        RequireIdle();if(!Copy())return false;
        return await ClearAsync();
    }
    public Task<bool> ClearAsync()
    {
        RequireIdle();if(Selection is not {} rect)return Task.FromResult(false);
        return ApplyAsync(IndexedPixelOperations.Clear(committed,width,height,rect,transparent));
    }
    public bool BeginPaste()
    {
        RequireIdle();RequireCurrent();if(clipboard==null)return false;
        BeginPending(clipboard,clipboardWidth,clipboardHeight,false);
        PlacePending(Selection?.X??0,Selection?.Y??0);return true;
    }
    public bool BeginMove()
    {
        RequireIdle();RequireCurrent();if(Selection is not {} rect)return false;
        BeginPending(IndexedPixelOperations.Copy(committed,width,height,rect),rect.Width,rect.Height,true);
        PlacePending(rect.X,rect.Y);return true;
    }
    void BeginPending(byte[] source,int sourceWidth,int sourceHeight,bool move)
    {
        // Only this instance can create a clipboard, so image identity, dimensions, palette,
        // transparent key and ownership cannot be confused with another open document.
        pendingSource=source.ToArray();pendingWidth=sourceWidth;pendingHeight=sourceHeight;
        selectionBeforePending=Selection;
        pendingBase=move?IndexedPixelOperations.Clear(committed,width,height,Selection!.Value,transparent):committed.ToArray();
    }
    public void PlacePending(int x,int y)
    {
        RequireIdle(true);if(pendingSource==null||pendingBase==null)throw new InvalidOperationException("There is no pending paste/move.");
        preview=IndexedPixelOperations.Paste(pendingBase,width,height,pendingSource,pendingWidth,pendingHeight,x,y);
        PendingBounds=new(x,y,pendingWidth,pendingHeight);
    }
    public void CancelPending()
    {
        RequireIdle(true);if(!HasPending)return;
        Selection=selectionBeforePending;ClearPending();
    }
    void ClearPending()
    {
        pendingSource=null;pendingBase=null;preview=null;PendingBounds=null;selectionBeforePending=null;
    }
    public async Task<bool> CommitPendingAsync()
    {
        RequireIdle(true);if(!HasPending||preview==null||PendingBounds is not {} bounds)return false;
        bool changed=await CommitAsync(preview);
        long left=Math.Max(0L,bounds.X),top=Math.Max(0L,bounds.Y);
        long right=Math.Min((long)width,(long)bounds.X+bounds.Width),bottom=Math.Min((long)height,(long)bounds.Y+bounds.Height);
        Selection=right>left&&bottom>top?new PixelRect((int)left,(int)top,(int)(right-left),(int)(bottom-top)):null;
        ClearPending();return changed;
    }
    public Task<bool> ApplyAsync(byte[] pixels)
    {
        RequireIdle();return CommitAsync(pixels);
    }
    async Task<bool> CommitAsync(byte[] pixels)
    {
        RequireCurrent();Validate(pixels);var candidate=pixels.ToArray();
        if(candidate.AsSpan().SequenceEqual(committed))return false;
        IsBusy=true;
        try
        {
            bool changed=await session.ApplyStroke(candidate);
            committed=Read();return changed;
        }
        finally{IsBusy=false;}
    }
    public async Task<bool> NavigateAsync(bool redo)
    {
        RequireIdle();RequireCurrent();if(!session.CanNavigateHistory(redo))return false;
        IsBusy=true;
        try
        {
            var before=committed;
            await session.NavigateHistory(redo);committed=Read();return !committed.AsSpan().SequenceEqual(before);
        }
        finally{IsBusy=false;}
    }
}

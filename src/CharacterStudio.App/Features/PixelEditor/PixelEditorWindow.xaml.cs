using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Automation;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using ShapeRectangle=System.Windows.Shapes.Rectangle;

namespace CharacterStudio.App;

public partial class PixelEditorWindow : Window
{
    readonly PixelEditorSession session;
    readonly PixelEditDraft draft;
    byte[] pixels,strokeBase=[];
    byte selectedIndex;
    bool drawing,busy,ready,panning;
    string tool="Pencil";
    int startX,startY,previousX,previousY,moveOffsetX,moveOffsetY;
    Point panStart;
    double panHorizontal,panVertical;
    readonly List<Button> swatches=[];
    WriteableBitmap? surface;
    /// <summary>Largest zoomed surface side in device-independent pixels; larger images offer fewer zoom levels so the
    /// drawing surface stays within what WPF composes responsively.</summary>
    public const int MaxSurfaceSide=16384;
    public PixelEditorWindow(PixelEditorSession session)
    {
        this.session=session;draft=new(session);pixels=draft.Pixels;
        InitializeComponent();
        AssetTitle.Text=$"{session.ImageId} · {session.Width} × {session.Height} indices";
        int side=Math.Max(session.Width,session.Height);
        ZoomPicker.ItemsSource=new[]{1,2,3,4,6,8,12,16,24,32}.Where(z=>z==1||side*z<=MaxSurfaceSide).ToArray();
        ZoomPicker.SelectedItem=session.Width<=16&&session.Height<=16?16:session.Width<=128&&session.Height<=128?3:1;
        TransparentText.Text=$"Transparent key {session.TransparentIndex} · original palette";
        for(int i=0;i<session.Palette.Length;i++)
        {
            int index=i;uint color=session.Palette[i];
            var button=new Button{Width=36,Height=32,Padding=new Thickness(0),Margin=new Thickness(1),Background=new SolidColorBrush(Color.FromRgb((byte)(color>>16),(byte)(color>>8),(byte)color)),ToolTip=$"Index {index} · #{color&0xffffff:X6}"+(i==session.TransparentIndex?" · transparent key":"")};
            AutomationProperties.SetName(button,$"Palette index {index}"+(i==session.TransparentIndex?" transparent":""));
            button.Content=new TextBlock{Text=index.ToString(),Foreground=((color>>16&255)*299+(color>>8&255)*587+(color&255)*114)>128000?Brushes.Black:Brushes.White,FontSize=11};
            button.Click+=(_,_)=>{selectedIndex=(byte)index;RefreshPalette();Status($"Selected palette index {index}.");};
            swatches.Add(button);PalettePanel.Children.Add(button);
        }
        ready=true;RefreshPalette();DrawImage();RefreshControls();Status("Pencil · drag to draw. ? shows shortcuts. Coordinates start at top left.");
    }
    int Zoom=>(int?)ZoomPicker.SelectedItem??1;
    bool Idle=>!drawing&&!busy&&!draft.IsBusy;
    void Status(string message)=>PixelStatus.Text=message;
    void RefreshPalette()
    {
        ActiveIndexText.Text=$"Active index {selectedIndex}"+(selectedIndex==session.TransparentIndex?" · transparent":"");
        for(int i=0;i<swatches.Count;i++)
        {
            swatches[i].BorderThickness=new Thickness(i==selectedIndex?3:1);
            swatches[i].BorderBrush=i==selectedIndex?Brushes.DarkOrange:Brushes.Gray;
        }
    }
    void ZoomChanged(object sender,SelectionChangedEventArgs e){if(ready)DrawImage();}
    void GridChanged(object sender,RoutedEventArgs e){if(ready)DrawOverlay();}
    /// <summary>Repaints the whole image (zoom change, applied edits, Undo/Redo) into one reusable bitmap.</summary>
    void DrawImage()
    {
        if(surface==null){surface=new WriteableBitmap(session.Width,session.Height,96,96,PixelFormats.Bgra32,null);PixelImage.Source=surface;}
        WriteRegion(0,0,session.Width,session.Height);
        DrawingSurface.Width=session.Width*Zoom;DrawingSurface.Height=session.Height*Zoom;
        DrawOverlay();
    }
    /// <summary>Repaints only the pixels between the inclusive corners (clipped), for strokes and transform previews on large images.</summary>
    void DrawRegion(int x0,int y0,int x1,int y1)
    {
        if(surface==null){DrawImage();return;}
        int left=Math.Max(0,Math.Min(x0,x1)),top=Math.Max(0,Math.Min(y0,y1)),right=Math.Min(session.Width-1,Math.Max(x0,x1)),bottom=Math.Min(session.Height-1,Math.Max(y0,y1));
        if(right>=left&&bottom>=top)WriteRegion(left,top,right-left+1,bottom-top+1);
        DrawOverlay();
    }
    void WriteRegion(int x,int y,int width,int height)
    {
        var bgra=new byte[width*height*4];byte key=session.TransparentIndex;var palette=session.Palette;
        for(int row=0;row<height;row++)
        {
            int source=(y+row)*session.Width+x,target=row*width*4;
            for(int column=0;column<width;column++,target+=4)
            {
                byte index=pixels[source+column];if(index==key)continue;
                uint color=palette[index];bgra[target]=(byte)color;bgra[target+1]=(byte)(color>>8);bgra[target+2]=(byte)(color>>16);bgra[target+3]=255;
            }
        }
        surface!.WritePixels(new Int32Rect(x,y,width,height),bgra,width*4,0);
    }
    /// <summary>The pixel grid as one tiled rectangle (constant element count at any image size), drawn at 8× and above.</summary>
    ShapeRectangle GridRectangle()
    {
        var cell=new GeometryDrawing(null,new Pen(Brushes.Black,1),new RectangleGeometry(new Rect(0,0,Zoom,Zoom)));
        var brush=new DrawingBrush(cell){TileMode=TileMode.Tile,Viewport=new Rect(0,0,Zoom,Zoom),ViewportUnits=BrushMappingMode.Absolute,
            Viewbox=new Rect(0,0,Zoom,Zoom),ViewboxUnits=BrushMappingMode.Absolute,Stretch=Stretch.None};
        brush.Freeze();
        return new ShapeRectangle{Width=session.Width*Zoom,Height=session.Height*Zoom,Fill=brush,Opacity=.18,IsHitTestVisible=false};
    }
    void DrawOverlay()
    {
        Overlay.Children.Clear();
        if(GridToggle.IsChecked==true&&Zoom>=8)Overlay.Children.Add(GridRectangle());
        var bounds=draft.PendingBounds??draft.Selection;
        if(bounds is not {} r)return;
        // Clip the marquee to exactly the pixels that will be written.
        int left=Math.Max(0,r.X),top=Math.Max(0,r.Y),right=(int)Math.Min(session.Width,(long)r.X+r.Width),bottom=(int)Math.Min(session.Height,(long)r.Y+r.Height);
        if(right<=left||bottom<=top)return;
        var outer=new ShapeRectangle{Width=(right-left)*Zoom,Height=(bottom-top)*Zoom,Stroke=Brushes.Black,StrokeThickness=3};
        Canvas.SetLeft(outer,left*Zoom);Canvas.SetTop(outer,top*Zoom);Overlay.Children.Add(outer);
        var marquee=new ShapeRectangle{Width=(right-left)*Zoom,Height=(bottom-top)*Zoom,Stroke=draft.HasPending?Brushes.Orange:Brushes.White,StrokeThickness=1,StrokeDashArray=new DoubleCollection{4,3}};
        Canvas.SetLeft(marquee,left*Zoom);Canvas.SetTop(marquee,top*Zoom);Overlay.Children.Add(marquee);
    }
    (int X,int Y,bool Inside) Position(MouseEventArgs e)
    {
        var p=e.GetPosition(DrawingSurface);int x=(int)Math.Floor(p.X/Zoom),y=(int)Math.Floor(p.Y/Zoom);
        return(x,y,x>=0&&y>=0&&x<session.Width&&y<session.Height);
    }
    void ToolChanged(object sender,RoutedEventArgs e)
    {
        if(!ready)return;
        tool=(string)((RadioButton)sender).Tag;
        if(tool=="Move"&&!draft.HasPending)
        {
            try{if(!draft.BeginMove())Status("Select a rectangle before moving.");else{pixels=draft.Pixels;Status("Move preview · drag or use arrows, Enter applies, Escape cancels.");}}
            catch(Exception ex){Status(ex.Message);}
        }
        DrawingSurface.Cursor=tool=="Move"?Cursors.SizeAll:Cursors.Cross;DrawImage();RefreshControls();
    }
    void SetTool(string name)
    {
        foreach(var radio in ToolsPanel.Children.OfType<RadioButton>())if((string)radio.Tag==name){radio.IsChecked=true;break;}
    }
    async void PixelDown(object sender,MouseButtonEventArgs e)
    {
        if(!Idle||panning)return;var p=Position(e);if(!p.Inside)return;
        e.Handled=true;Keyboard.Focus(DrawingSurface);
        if(tool=="Move"&&!draft.HasPending)
        {
            try{draft.BeginMove();}catch(Exception ex){Status(ex.Message);return;}
        }
        if(draft.HasPending)
        {
            var r=draft.PendingBounds!.Value;moveOffsetX=p.X-r.X;moveOffsetY=p.Y-r.Y;drawing=true;DrawingSurface.CaptureMouse();RefreshControls();return;
        }
        if(tool=="Move"){Status("Select a rectangle, then choose Move.");return;}
        if(tool=="Fill"){await RunAsync(()=>draft.ApplyAsync(IndexedPixelOperations.FloodFill(draft.Pixels,session.Width,session.Height,p.X,p.Y,selectedIndex)),"Fill applied.");return;}
        drawing=true;startX=previousX=p.X;startY=previousY=p.Y;strokeBase=draft.Pixels;pixels=strokeBase.ToArray();
        DrawingSurface.CaptureMouse();UpdateDrag(p.X,p.Y);RefreshControls();
    }
    void PixelMove(object sender,MouseEventArgs e)
    {
        if(busy||panning)return;var p=Position(e);
        if(drawing)
        {
            if(e.LeftButton!=MouseButtonState.Pressed){CancelDrag();return;}
            if(draft.HasPending)
            {
                PlacePending(p.X-moveOffsetX,p.Y-moveOffsetY);
            }
            else if(p.Inside)UpdateDrag(p.X,p.Y);
        }
        else if(p.Inside)Status($"{tool} · X {p.X}, Y {p.Y} · pixel index {pixels[p.Y*session.Width+p.X]} · active {selectedIndex}");
    }
    void UpdateDrag(int x,int y)
    {
        byte index=tool=="Eraser"?session.TransparentIndex:selectedIndex;
        // Only the changed area is repainted: the stroke segment, or the previous and the new shape extent.
        if(tool is "Pencil" or "Eraser"){pixels=IndexedPixelOperations.Line(pixels,session.Width,session.Height,previousX,previousY,x,y,index);DrawRegion(previousX,previousY,x,y);}
        else if(tool is "Line" or "Rectangle" or "Filled")
        {
            pixels=tool=="Line"?IndexedPixelOperations.Line(strokeBase,session.Width,session.Height,startX,startY,x,y,index)
                :IndexedPixelOperations.Rectangle(strokeBase,session.Width,session.Height,startX,startY,x,y,index,tool=="Filled");
            DrawRegion(Math.Min(startX,Math.Min(previousX,x)),Math.Min(startY,Math.Min(previousY,y)),Math.Max(startX,Math.Max(previousX,x)),Math.Max(startY,Math.Max(previousY,y)));
        }
        else if(tool=="Select"){draft.Select(PixelRect.FromCorners(startX,startY,x,y));DrawOverlay();}
        previousX=x;previousY=y;Status($"{tool} · X {x}, Y {y} · release to finish; Escape cancels.");
    }
    /// <summary>Moves the pending paste/move preview (bounded to one canvas beyond each edge), repainting the old and new extent only.</summary>
    void PlacePending(int x,int y)
    {
        var before=draft.PendingBounds!.Value;
        draft.PlacePending(Math.Clamp(x,-session.Width,session.Width),Math.Clamp(y,-session.Height,session.Height));pixels=draft.Pixels;
        var after=draft.PendingBounds!.Value;
        DrawRegion(Math.Min(before.X,after.X),Math.Min(before.Y,after.Y),Math.Max(before.X+before.Width,after.X+after.Width)-1,Math.Max(before.Y+before.Height,after.Y+after.Height)-1);
    }
    async void PixelUp(object sender,MouseButtonEventArgs e)
    {
        if(!drawing)return;
        var p=Position(e);
        if(!draft.HasPending&&!p.Inside){CancelDrag();Status("Outside-canvas drag canceled.");return;}
        if(!draft.HasPending)UpdateDrag(p.X,p.Y);
        drawing=false;DrawingSurface.ReleaseMouseCapture();e.Handled=true;
        if(draft.HasPending){RefreshControls();Status("Transform preview · Enter applies, Escape cancels.");return;}
        if(tool=="Select"){RefreshControls();Status("Selection ready · Copy, Cut, Move or Delete. Ctrl+A selects all.");return;}
        await RunAsync(()=>draft.ApplyAsync(pixels),$"{tool} applied (unsaved).");
    }
    void PixelCaptureLost(object sender,MouseEventArgs e){if(drawing)CancelDrag();}
    void CancelDrag()
    {
        if(!drawing)return;drawing=false;DrawingSurface.ReleaseMouseCapture();
        if(draft.HasPending)draft.CancelPending();
        else if(tool=="Select")draft.Select(null);
        pixels=draft.Pixels;DrawImage();RefreshControls();Status("Drag canceled; no edit applied.");
    }
    async Task RunAsync(Func<Task<bool>> action,string success)
    {
        if(busy)return;busy=true;RefreshControls();
        try{bool changed=await action();pixels=draft.Pixels;DrawImage();Status(changed?success:session.ReadStatus()+" No pixel change.");}
        catch(PixelEditorAssetUnavailableException){busy=false;Close();return;}
        catch(Exception ex){Status(ex.Message);pixels=draft.Pixels;DrawImage();}
        finally{busy=false;RefreshControls();}
    }
    void RefreshControls()
    {
        bool idle=Idle,ordinary=idle&&!draft.HasPending;
        UndoButton.IsEnabled=ordinary&&session.CanNavigateHistory(false);RedoButton.IsEnabled=ordinary&&session.CanNavigateHistory(true);
        CopyButton.IsEnabled=CutButton.IsEnabled=ordinary&&draft.Selection!=null;PasteButton.IsEnabled=ordinary&&draft.HasClipboard;
        ToolsPanel.IsEnabled=ordinary;ZoomPicker.IsEnabled=idle;PalettePanel.IsEnabled=idle;
        PendingActions.IsEnabled=idle&&draft.HasPending;
        PendingBar.Background=new SolidColorBrush(draft.HasPending?Color.FromRgb(255,241,206):Color.FromRgb(229,234,241));
        PendingText.Text=draft.HasPending?"Transform preview · drag or use arrows. Transparent pixels overwrite; edges clip.":"Select a rectangle to copy, cut or move. Ctrl+A selects all.";
    }
    async void UndoClick(object sender,RoutedEventArgs e)=>await RunAsync(()=>draft.NavigateAsync(false),"Global edit undone.");
    async void RedoClick(object sender,RoutedEventArgs e)=>await RunAsync(()=>draft.NavigateAsync(true),"Global edit redone.");
    void CopyClick(object sender,RoutedEventArgs e){try{Status(draft.Copy()?"Selection copied within this image.":"Select a rectangle first.");}catch(Exception ex){Status(ex.Message);}RefreshControls();}
    async void CutClick(object sender,RoutedEventArgs e)=>await RunAsync(draft.CutAsync,"Selection cut (unsaved).");
    void PasteClick(object sender,RoutedEventArgs e)
    {
        try{if(draft.BeginPaste()){SetTool("Move");pixels=draft.Pixels;DrawImage();Status("Paste preview · drag or use arrows; Enter applies, Escape cancels. Transparent pixels overwrite.");}}
        catch(Exception ex){Status(ex.Message);}RefreshControls();
    }
    async void ApplyClick(object sender,RoutedEventArgs e)=>await RunAsync(draft.CommitPendingAsync,"Transform applied (unsaved).");
    void CancelClick(object sender,RoutedEventArgs e){if(!Idle)return;draft.CancelPending();pixels=draft.Pixels;DrawImage();RefreshControls();Status("Preview canceled; no edit applied.");}
    void HelpClick(object sender,RoutedEventArgs e)=>MessageBox.Show(this,EditingShortcuts.PixelEditorHelp,"Pixel editor shortcuts");
    async void EditorKeyDown(object sender,KeyEventArgs e)
    {
        if(e.OriginalSource is TextBoxBase||busy)return;
        bool ctrl=(Keyboard.Modifiers&ModifierKeys.Control)!=0;
        if(e.Key==Key.Escape){e.Handled=true;if(drawing)CancelDrag();else if(draft.HasPending)CancelClick(sender,e);else{draft.Select(null);DrawOverlay();RefreshControls();}return;}
        if(!Idle)return;
        if(draft.HasPending)
        {
            if(e.Key==Key.Enter){e.Handled=true;await RunAsync(draft.CommitPendingAsync,"Transform applied (unsaved).");}
            else if(e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
            {
                e.Handled=true;var r=draft.PendingBounds!.Value;PlacePending(r.X+(e.Key==Key.Left?-1:e.Key==Key.Right?1:0),r.Y+(e.Key==Key.Up?-1:e.Key==Key.Down?1:0));
            }
            return;
        }
        var modifiers=Keyboard.Modifiers;
        if(EditingShortcuts.IsUndo(e.Key,modifiers)){e.Handled=true;await RunAsync(()=>draft.NavigateAsync(false),"Global edit undone.");return;}
        if(EditingShortcuts.IsRedo(e.Key,modifiers)){e.Handled=true;await RunAsync(()=>draft.NavigateAsync(true),"Global edit redone.");return;}
        if(modifiers==(ModifierKeys.Control|ModifierKeys.Shift)&&e.Key==Key.A){e.Handled=true;draft.Select(null);DrawOverlay();RefreshControls();Status("Selection cleared.");return;}
        if(ctrl)
        {
            if(modifiers!=ModifierKeys.Control)return;
            e.Handled=true;
            switch(e.Key)
            {
                case Key.A:draft.Select(new(0,0,session.Width,session.Height));DrawOverlay();RefreshControls();break;
                case Key.C:CopyClick(sender,e);break;
                case Key.X:await RunAsync(draft.CutAsync,"Selection cut (unsaved).");break;
                case Key.V:PasteClick(sender,e);break;
                default:e.Handled=false;break;
            }
            return;
        }
        if(e.Key==Key.Delete&&modifiers==ModifierKeys.None){e.Handled=true;await RunAsync(draft.ClearAsync,"Selection cleared (unsaved).");return;}
        // Tool letters (shared with the canvas Edit tools) never steal keys from a focused combo box or Alt access keys.
        if(e.OriginalSource is ComboBox or ComboBoxItem||Keyboard.FocusedElement is ComboBox or ComboBoxItem)return;
        if(EditingShortcuts.PixelToolFor(e.Key,modifiers) is {} chosen){e.Handled=true;SetTool(chosen);}
    }
    void PanDown(object sender,MouseButtonEventArgs e)
    {
        if(e.ChangedButton!=MouseButton.Middle||!Idle)return;
        panning=true;panStart=e.GetPosition(CanvasScroll);panHorizontal=CanvasScroll.HorizontalOffset;panVertical=CanvasScroll.VerticalOffset;CanvasScroll.CaptureMouse();e.Handled=true;
    }
    void PanMove(object sender,MouseEventArgs e)
    {
        if(!panning)return;
        if(e.MiddleButton!=MouseButtonState.Pressed){panning=false;CanvasScroll.ReleaseMouseCapture();return;}
        var p=e.GetPosition(CanvasScroll);CanvasScroll.ScrollToHorizontalOffset(panHorizontal+panStart.X-p.X);CanvasScroll.ScrollToVerticalOffset(panVertical+panStart.Y-p.Y);e.Handled=true;
    }
    void PanUp(object sender,MouseButtonEventArgs e){if(panning&&e.ChangedButton==MouseButton.Middle){panning=false;CanvasScroll.ReleaseMouseCapture();e.Handled=true;}}
    void WindowClosing(object? sender,CancelEventArgs e)
    {
        if(busy||draft.IsBusy){e.Cancel=true;return;}
        CancelDrag();draft.CancelPending();
    }
}

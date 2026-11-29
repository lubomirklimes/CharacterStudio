using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CharacterStudio.App;

public partial class MainWindow
{
    bool syncingTimeline,layerDragging,mouthDragging;
    Point mouthDown;(int X,int Y) mouthStart,mouthDraft;
    Point timelineDown,layerDown;
    EditorFrameRow? dragFrame;
    ListBoxItem? dropTarget;
    bool dropAfter;
    PreviewLayer[] gestureLayers=[];
    int durationFrame=-1,durationStart;
    double durationDelta;
    MainWindowViewModel? ActiveEditor=>DataContext as MainWindowViewModel;

    void InitializeDirectManipulation()
    {
        SourceTimeline.PreviewMouseLeftButtonDown+=TimelineMouseDown;
        SourceTimeline.PreviewMouseMove+=TimelineMouseMove;
        SourceTimeline.PreviewMouseLeftButtonUp+=(_,e)=>
        {
            if(dragFrame!=null&&Keyboard.Modifiers==ModifierKeys.None&&SourceTimeline.SelectedItems.Count>1)
            {SourceTimeline.SelectedItems.Clear();SourceTimeline.SelectedItems.Add(dragFrame);}
            dragFrame=null;
        };
        SourceTimeline.DragOver+=TimelineDragOver;SourceTimeline.Drop+=TimelineDrop;
        SourceTimeline.DragLeave+=(_,_)=>ClearDropTarget();
        SourceTimeline.PreviewMouseRightButtonDown+=(_,e)=>
        {
            if(ItemsControl.ContainerFromElement(SourceTimeline,e.OriginalSource as DependencyObject) is ListBoxItem item&&!item.IsSelected)
            {SourceTimeline.SelectedItems.Clear();item.IsSelected=true;}
        };
        LayerCanvas.MouseLeftButtonDown+=LayerMouseDown;LayerCanvas.MouseMove+=LayerMouseMove;LayerCanvas.MouseLeftButtonUp+=LayerMouseUp;
        LayerCanvas.LostMouseCapture+=(_,_)=>{if(layerDragging)CancelPlacement();};
        LayerCanvas.PreviewKeyDown+=LayerKeyDown;
        DataContextChanged+=(_,e)=>
        {
            if(e.OldValue is MainWindowViewModel old)old.PropertyChanged-=OnDirectPropertyChanged;
            if(e.NewValue is MainWindowViewModel next)next.PropertyChanged+=OnDirectPropertyChanged;
            DrawLayerAdorners();
        };
        if(ActiveEditor is {} vm)vm.PropertyChanged+=OnDirectPropertyChanged;
    }
    void OnDirectPropertyChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName is nameof(MainWindowViewModel.CanDirectEdit) or nameof(MainWindowViewModel.SelectedLayerIndex) or nameof(MainWindowViewModel.LayerRows)
            or nameof(MainWindowViewModel.Zoom) or nameof(MainWindowViewModel.SnapToGrid) or nameof(MainWindowViewModel.GridSize) or nameof(MainWindowViewModel.CurrentImage)
            or nameof(MainWindowViewModel.MouthPlacementGhost) or nameof(MainWindowViewModel.CanPlaceMouthOnPreview))
        {
            if(mouthDragging&&ActiveEditor?.CanPlaceMouthOnPreview!=true)CancelMouthPlacement();
            if(layerDragging&&ActiveEditor?.CanDirectEdit!=true)CancelPlacement();
            if(!layerDragging)DrawLayerAdorners();
        }
    }
    void PreviewModeChecked(object sender,RoutedEventArgs e){if(ActiveEditor is {} vm)vm.EditMode=false;}
    void BatchDurationClick(object sender,RoutedEventArgs e)=>ActiveEditor?.ApplyBatchDuration();
    void TimelineSelectionChanged(object sender,SelectionChangedEventArgs e)
    {
        if(syncingTimeline||ActiveEditor is not {} vm||vm.FrameRows.Length!=SourceTimeline.Items.Count)return;
        if(SourceTimeline.SelectedItems.Count==0)return;
        int lead=e.AddedItems.OfType<EditorFrameRow>().LastOrDefault()?.Index??SourceTimeline.SelectedItems.OfType<EditorFrameRow>().Last().Index;
        vm.SetTimelineSelection(SourceTimeline.SelectedItems.OfType<EditorFrameRow>().Select(f=>f.Index),lead);
    }
    void TimelineMouseDown(object sender,MouseButtonEventArgs e)
    {
        dragFrame=null;
        if(FindParent<Thumb>(e.OriginalSource as DependencyObject)!=null)return;
        if(ItemsControl.ContainerFromElement(SourceTimeline,e.OriginalSource as DependencyObject) is not ListBoxItem item||item.DataContext is not EditorFrameRow row)return;
        timelineDown=e.GetPosition(SourceTimeline);dragFrame=row;
        // Keep the group intact until click-up, so a drag of a selected card moves the group.
        if(item.IsSelected&&Keyboard.Modifiers==ModifierKeys.None){item.Focus();e.Handled=true;}
    }
    static T? FindParent<T>(DependencyObject? value) where T:DependencyObject
    {
        while(value!=null){if(value is T found)return found;value=VisualTreeHelper.GetParent(value);}return null;
    }
    void TimelineMouseMove(object sender,MouseEventArgs e)
    {
        if(e.LeftButton!=MouseButtonState.Pressed||dragFrame==null||ActiveEditor?.CanTimelineEdit!=true)return;
        Point now=e.GetPosition(SourceTimeline);
        if(Math.Abs(now.X-timelineDown.X)<SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(now.Y-timelineDown.Y)<SystemParameters.MinimumVerticalDragDistance)return;
        dragFrame=null;
        try{DragDrop.DoDragDrop(SourceTimeline,new DataObject("CharacterStudio.Frames",SourceTimeline),DragDropEffects.Move);}finally{ClearDropTarget();}
    }
    void ClearDropTarget(){if(dropTarget!=null)dropTarget.ClearValue(Control.BorderBrushProperty);if(dropTarget!=null)dropTarget.ClearValue(Control.BorderThicknessProperty);dropTarget=null;}
    void TimelineDragOver(object sender,DragEventArgs e)
    {
        ClearDropTarget();e.Effects=DragDropEffects.None;e.Handled=true;
        if(!ReferenceEquals(e.Data.GetData("CharacterStudio.Frames"),SourceTimeline)||ActiveEditor?.CanTimelineEdit!=true)return;
        if(ItemsControl.ContainerFromElement(SourceTimeline,e.OriginalSource as DependencyObject) is ListBoxItem item)
        {
            dropTarget=item;dropAfter=e.GetPosition(item).X>item.ActualWidth/2;
            item.BorderBrush=Brushes.DodgerBlue;item.BorderThickness=dropAfter?new(0,0,3,0):new(3,0,0,0);
        }
        e.Effects=DragDropEffects.Move;
    }
    async void TimelineDrop(object sender,DragEventArgs e)
    {
        if(!ReferenceEquals(e.Data.GetData("CharacterStudio.Frames"),SourceTimeline)||ActiveEditor is not {} vm)return;
        // DragLeave can clear the insertion marker immediately before Drop. Resolve the final hit afresh.
        var hit=SourceTimeline.InputHitTest(e.GetPosition(SourceTimeline)) as DependencyObject;
        var item=hit==null?null:ItemsControl.ContainerFromElement(SourceTimeline,hit) as ListBoxItem;
        int boundary=item?.DataContext is EditorFrameRow row?row.Index+(e.GetPosition(item).X>item.ActualWidth/2?1:0):vm.FrameRows.Length;
        ClearDropTarget();e.Handled=true;await vm.MoveTimelineFramesAsync(boundary);
    }
    void DurationDragStarted(object sender,DragStartedEventArgs e)
    {
        if(sender is not Thumb {DataContext:EditorFrameRow row}||ActiveEditor?.CanTimelineEdit!=true)return;
        ActiveEditor.SetTimelineSelection([row.Index],row.Index);
        durationFrame=row.Index;durationStart=row.Ticks;durationDelta=0;
    }
    void DurationDragDelta(object sender,DragDeltaEventArgs e)
    {
        if(durationFrame<0)return;durationDelta+=e.HorizontalChange;
        int ticks=Math.Clamp(durationStart+(int)Math.Round(durationDelta/2),0,65535);
        ActiveEditor?.ShowDurationFeedback(ticks);
        if(sender is Thumb thumb){thumb.ToolTip=$"{ticks} ticks · {ticks*10} ms";ToolTipService.SetIsEnabled(thumb,true);
            if(thumb.Parent is Grid card)card.Width=Math.Clamp(64+ticks*2,88,320);}
    }
    void DurationDragCompleted(object sender,DragCompletedEventArgs e)
    {
        int frame=durationFrame;durationFrame=-1;
        if(sender is Thumb thumb){if(thumb.Parent is Grid card)card.SetBinding(WidthProperty,new System.Windows.Data.Binding(nameof(EditorFrameRow.TimelineWidth)));thumb.ToolTip="Drag duration boundary · 2 px = 10 ms";}
        if(frame>=0&&!e.Canceled)ActiveEditor?.ApplyTimelineDuration([frame],Math.Clamp(durationStart+(int)Math.Round(durationDelta/2),0,65535));
    }
    void DrawLayerAdorners(Point? draft=null)
    {
        LayerCanvas.Children.Clear();CharacterImage.Opacity=1;
        if(DrawMouthPlacement())return;
        if(ActiveEditor is not {CanDirectEdit:true} vm)return;
        if(draft!=null)
        {
            CharacterImage.Opacity=0;
            foreach(var layer in gestureLayers.Reverse()) // native paint order: layer 0 last, in front
            {
                var image=new Image{Source=layer.Image,Width=layer.Width,Height=layer.Height,IsHitTestVisible=false};RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.NearestNeighbor);
                Canvas.SetLeft(image,layer.Index==vm.SelectedLayerIndex?draft.Value.X*vm.Zoom:layer.X);Canvas.SetTop(image,layer.Index==vm.SelectedLayerIndex?draft.Value.Y*vm.Zoom:layer.Y);LayerCanvas.Children.Add(image);
            }
        }
        if(vm.SnapToGrid)
        {
            int step=vm.GridSize*vm.Zoom;
            for(double x=0;x<vm.PreviewWidth;x+=step)LayerCanvas.Children.Add(new Line{X1=x,X2=x,Y2=vm.PreviewHeight,Stroke=Brushes.SteelBlue,Opacity=.15,IsHitTestVisible=false});
            for(double y=0;y<vm.PreviewHeight;y+=step)LayerCanvas.Children.Add(new Line{Y1=y,Y2=y,X2=vm.PreviewWidth,Stroke=Brushes.SteelBlue,Opacity=.15,IsHitTestVisible=false});
        }
        if(vm.SelectedLayerIndex<0||vm.LoadedCharacter is not {} character)return;
        var layerInfo=character.Animations[vm.SelectedAnimationIndex].Frames[vm.SelectedFrameIndex].Layers.ElementAtOrDefault(vm.SelectedLayerIndex);
        if(layerInfo==null)return;
        // Asset dimensions are read from the same project image as the preview; no border enters the ACS raster.
        var selected=(layerDragging?gestureLayers:vm.PreviewLayers).ElementAtOrDefault(vm.SelectedLayerIndex);if(selected==null)return;
        double left=draft?.X*vm.Zoom??selected.X,top=draft?.Y*vm.Zoom??selected.Y;
        var outline=new Rectangle{Width=selected.Width,Height=selected.Height,Stroke=Brushes.SteelBlue,StrokeThickness=1,StrokeDashArray=[3,2],IsHitTestVisible=false};
        Canvas.SetLeft(outline,left);Canvas.SetTop(outline,top);LayerCanvas.Children.Add(outline);
        foreach(var corner in new[]{new Point(left,top),new Point(left+selected.Width,top),new Point(left,top+selected.Height),new Point(left+selected.Width,top+selected.Height)})
        {
            var handle=new Rectangle{Width=5,Height=5,Fill=Brushes.White,Stroke=Brushes.SteelBlue,IsHitTestVisible=false};Canvas.SetLeft(handle,corner.X-2);Canvas.SetTop(handle,corner.Y-2);LayerCanvas.Children.Add(handle);
        }
    }
    void LayerMouseDown(object sender,MouseButtonEventArgs e)
    {
        if(ActiveEditor is {CanPlaceMouthOnPreview:true} mouthEditor&&mouthEditor.MouthPlacementGhost is {} ghost)
        {
            LayerCanvas.Focus();mouthDown=e.GetPosition(LayerCanvas);mouthStart=mouthDraft=(ghost.X,ghost.Y);mouthDragging=true;LayerCanvas.CaptureMouse();e.Handled=true;DrawLayerAdorners();return;
        }
        if(ActiveEditor is not {CanDirectEdit:true} vm)return;
        LayerCanvas.Focus();Point point=e.GetPosition(LayerCanvas);gestureLayers=vm.PreviewLayers;
        int selected=-1;
        foreach(var layer in gestureLayers) // layer 0 is in front (native Agent order)
        {
            int x=(int)Math.Floor((point.X-layer.X)/vm.Zoom),y=(int)Math.Floor((point.Y-layer.Y)/vm.Zoom);
            if(x<0||y<0||x>=layer.Image.PixelWidth||y>=layer.Image.PixelHeight)continue;
            var pixel=new byte[4];layer.Image.CopyPixels(new Int32Rect(x,y,1,1),pixel,4,0);if(pixel[3]==0)continue;
            selected=layer.Index;break;
        }
        if(selected<0&&gestureLayers.ElementAtOrDefault(vm.SelectedLayerIndex) is {} chosen)
        {
            if(new[]{new Point(chosen.X,chosen.Y),new Point(chosen.X+chosen.Width,chosen.Y),new Point(chosen.X,chosen.Y+chosen.Height),new Point(chosen.X+chosen.Width,chosen.Y+chosen.Height)}
                .Any(c=>Math.Abs(c.X-point.X)<=5&&Math.Abs(c.Y-point.Y)<=5))selected=chosen.Index;
        }
        if(selected<0)return;
        if(!vm.BeginLayerGesture(selected))return;
        layerDown=point;layerDragging=true;LayerCanvas.CaptureMouse();e.Handled=true;DrawLayerAdorners();
    }
    void LayerMouseMove(object sender,MouseEventArgs e)
    {
        if(mouthDragging&&ActiveEditor is {} mouthEditor)
        {
            var d=e.GetPosition(LayerCanvas)-mouthDown;mouthDraft=(mouthStart.X+(int)Math.Round(d.X/mouthEditor.Zoom),mouthStart.Y+(int)Math.Round(d.Y/mouthEditor.Zoom));
            DrawLayerAdorners();mouthEditor.ShowCanvasFeedback($"{mouthEditor.MouthEditorShape} overlay → X {mouthDraft.X} · Y {mouthDraft.Y}");return;
        }
        if(!layerDragging||ActiveEditor is not {} vm)return;
        var delta=e.GetPosition(LayerCanvas)-layerDown;var at=vm.UpdateLayerGesture(delta.X/vm.Zoom,delta.Y/vm.Zoom);
        DrawLayerAdorners(at);vm.ShowCanvasFeedback($"Layer {vm.SelectedLayerIndex+1} → X {at.X:0} · Y {at.Y:0}");
    }
    async void MouthMouseUp()
    {
        mouthDragging=false;LayerCanvas.ReleaseMouseCapture();var at=mouthDraft;
        ActiveEditor?.ShowCanvasFeedback(null);
        if(ActiveEditor is {} vm&&at!=mouthStart&&await vm.PlaceMouthOverlayAsync(at.X,at.Y)&&vm.PreviewMouthShapeCommand.CanExecute(null))vm.PreviewMouthShapeCommand.Execute(null);
        DrawLayerAdorners();
    }
    void CancelMouthPlacement(){mouthDragging=false;LayerCanvas.ReleaseMouseCapture();DrawLayerAdorners();}
    /// <summary>Draws the selected shape's overlay and outline while "Position on preview" is on. True when it owns the canvas.</summary>
    bool DrawMouthPlacement()
    {
        if(ActiveEditor is not {CanPlaceMouthOnPreview:true} vm||vm.MouthPlacementGhost is not {} ghost)return false;
        var (x,y)=mouthDragging?mouthDraft:(ghost.X,ghost.Y);
        double left=x*vm.Zoom,top=y*vm.Zoom,width=ghost.Image.PixelWidth*vm.Zoom,height=ghost.Image.PixelHeight*vm.Zoom;
        var image=new Image{Source=ghost.Image,Width=width,Height=height,IsHitTestVisible=false,Opacity=mouthDragging?0.85:1};RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.NearestNeighbor);
        Canvas.SetLeft(image,left);Canvas.SetTop(image,top);LayerCanvas.Children.Add(image);
        var outline=new Rectangle{Width=width,Height=height,Stroke=Brushes.MediumVioletRed,StrokeThickness=1,StrokeDashArray=[3,2],IsHitTestVisible=false};
        Canvas.SetLeft(outline,left);Canvas.SetTop(outline,top);LayerCanvas.Children.Add(outline);
        return true;
    }
    void LayerMouseUp(object sender,MouseButtonEventArgs e)
    {
        if(mouthDragging){MouthMouseUp();e.Handled=true;return;}
        if(!layerDragging||ActiveEditor is not {} vm)return;
        var delta=e.GetPosition(LayerCanvas)-layerDown;layerDragging=false;LayerCanvas.ReleaseMouseCapture();CharacterImage.Opacity=1;
        vm.EndLayerGesture(delta.X/vm.Zoom,delta.Y/vm.Zoom);vm.ShowCanvasFeedback(null);DrawLayerAdorners();e.Handled=true;
    }
    void CancelPlacement(){layerDragging=false;ActiveEditor?.CancelLayerGesture();LayerCanvas.ReleaseMouseCapture();CharacterImage.Opacity=1;DrawLayerAdorners();}
    async void LayerKeyDown(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Escape){if(mouthDragging)CancelMouthPlacement();else CancelPlacement();e.Handled=true;return;}
        if(!mouthDragging&&ActiveEditor is {CanPlaceMouthOnPreview:true} mouthEditor&&mouthEditor.MouthPlacementGhost is {} ghost)
        {
            int step=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?10:1;
            var move=e.Key switch{Key.Left=>(-step,0),Key.Right=>(step,0),Key.Up=>(0,-step),Key.Down=>(0,step),_=>(0,0)};
            if(move!=(0,0)){e.Handled=true;await mouthEditor.PlaceMouthOverlayAsync(ghost.X+move.Item1,ghost.Y+move.Item2);}
            return;
        }
        if(layerDragging||ActiveEditor is not {CanDirectEdit:true} vm)return;
        int amount=Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?10:1;
        var delta=e.Key switch{Key.Left=>(-amount,0),Key.Right=>(amount,0),Key.Up=>(0,-amount),Key.Down=>(0,amount),_=>(0,0)};
        if(delta!=(0,0)){vm.NudgeLayer(delta.Item1,delta.Item2);e.Handled=true;}
    }
}

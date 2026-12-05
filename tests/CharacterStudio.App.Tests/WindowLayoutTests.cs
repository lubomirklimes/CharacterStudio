using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using CharacterStudio.App;
using Xunit;

namespace CharacterStudio.App.Tests;

public class WindowLayoutTests
{
    [UiTheory] [InlineData(980,680)] [InlineData(1280,850)] [InlineData(820,600)]
    public void CompiledWindowLoadsFileActionsAndRightInspectorOnStaThread(int width,int height)
    {
        Exception? error=null;
        var thread=new Thread(()=>
        {
            try
            {
                var window=new CharacterEditorWindow { Width=width,Height=height };window.Measure(new Size(width,height));window.Arrange(new Rect(0,0,width,height));
                // An unshown native Window does not arrange its client content. Exercise finite client bounds explicitly.
                var content=(FrameworkElement)window.Content;content.Measure(new Size(width-16,height-40));content.Arrange(new Rect(0,0,width-16,height-40));content.UpdateLayout();
                var descendants=Descendants(window).ToArray();
                var vm=Assert.IsType<CharacterEditorViewModel>(window.DataContext);
                var toolbar=Assert.IsType<Border>(window.Named("FileToolBar"));
                Assert.InRange(toolbar.ActualHeight,36,55);
                Assert.IsType<StatusBar>(window.Named("WorkspaceStatusBar"));
                var appMenu=Descendants(toolbar).OfType<AppMenuButton>().Single();
                Assert.Equal(4,appMenu.Menu.Items.OfType<MenuItem>().Count()); // Start window, Open, Settings, About: shared by every editor
                var buttons=Descendants(toolbar).OfType<Button>().Where(b=>!ReferenceEquals(b,appMenu.MenuButton)).ToArray();
                // Open is a dropdown (Open File… plus recent files, a window command); the file dialog itself stays on OpenCommand and Ctrl+O.
                var commands=new System.Windows.Input.ICommand?[] {AppCommands.ShowStart,CharacterEditorCommands.ShowOpenMenu,vm.DecompileCommand,vm.SaveProjectCommand,vm.SaveAsCommand,vm.CompileCommand,vm.ExportCommand,vm.ExportGifCommand,vm.UndoCommand,vm.RedoCommand};
                Assert.Equal(commands,buttons.Select(b=>b.Command));
                Assert.Same(window.Named("OpenButton"),buttons[1]);
                var openMenu=window.BuildOpenMenu();
                Assert.Same(vm.NewCharacterCommand,Assert.IsType<MenuItem>(openMenu.Items[0]).Command);Assert.Same(vm.OpenCommand,Assert.IsType<MenuItem>(openMenu.Items[1]).Command);
                Assert.Contains(window.InputBindings.OfType<System.Windows.Input.KeyBinding>(),b=>b.Key==System.Windows.Input.Key.N&&ReferenceEquals(b.Command,vm.NewCharacterCommand));
                Assert.Contains(openMenu.Items.OfType<MenuItem>(),m=>Equals(m.Header,"No recent documents")&&!m.IsEnabled);
                Assert.Contains(window.InputBindings.OfType<System.Windows.Input.KeyBinding>(),b=>b.Key==System.Windows.Input.Key.O&&ReferenceEquals(b.Command,vm.OpenCommand));
                var sound=Assert.IsType<CheckBox>(window.Named("SoundToggle"));
                Assert.True(sound.TranslatePoint(new Point(),toolbar).X>buttons[^1].TranslatePoint(new Point(),toolbar).X,"Sound sits at the right of the main toolbar.");
                sound.IsChecked=true;Assert.True(vm.SoundEnabled);sound.IsChecked=false;Assert.False(vm.SoundEnabled);
                Assert.All(buttons,b=>{Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(b)));Assert.NotNull(b.ToolTip);Assert.True(ToolTipService.GetShowOnDisabled(b));Assert.IsAssignableFrom<System.Windows.Media.Geometry>(b.Tag);});
                Assert.False(vm.SaveProjectCommand.CanExecute(null));
                Assert.Contains(window.InputBindings.OfType<System.Windows.Input.KeyBinding>(),b=>b.Key==System.Windows.Input.Key.S&&b.Modifiers==System.Windows.Input.ModifierKeys.Control&&ReferenceEquals(b.Command,vm.SaveProjectCommand));
                Assert.DoesNotContain(descendants.OfType<Button>(),b=>ReferenceEquals(b.Command,vm.OpenCommand));
                Assert.DoesNotContain(descendants.OfType<TextBlock>(),b=>b.Text.Contains("CharacterStudio Â· ACS / Project")||b.Text.Contains("Open an original ACS character to begin."));
                var tabs=Assert.IsType<TabControl>(window.Named("DetailsTabs"));
                // Right-side tabs: Playback first (selected by default), then editing, states and read-only properties.
                Assert.Equal(new[]{"Playback","Frame Editor","States","Findings","Properties"},tabs.Items.Cast<TabItem>().Select(t=>t.Header));Assert.Equal(0,tabs.SelectedIndex);
                // The left pane is the animation catalog under a plain pane header (no one-tab TabControl).
                var navigation=Assert.IsType<DockPanel>(window.Named("NavigationPane"));
                Assert.Equal("Animations",Assert.IsType<TextBlock>(window.Named("AnimationsHeader")).Text);
                Assert.DoesNotContain(Descendants(navigation).OfType<TabControl>(),_=>true);
                var catalogActions=Descendants(navigation).OfType<Button>().ToArray();
                Assert.Equal(new[]{vm.Animations.NewCommand,vm.Animations.DuplicateCommand,vm.Animations.RenameCommand,vm.Animations.DeleteCommand,vm.Animations.ImportGifCommand,vm.Animations.ImportFolderCommand},catalogActions.Select(b=>b.Command));
                // Management and import commands are separate groups; the folder import sits right after the single GIF import.
                var animationsPane=Assert.IsType<AnimationsView>(window.Named("AnimationsPane"));
                Assert.Equal(new[]{vm.Animations.ImportGifCommand,vm.Animations.ImportFolderCommand},Descendants(Assert.IsType<WrapPanel>(animationsPane.FindName("ImportActions"))).OfType<Button>().Select(b=>b.Command));
                var folderButton=Assert.IsType<Button>(animationsPane.FindName("ImportFolderButton"));
                Assert.Equal("Import Animations from Folder…",folderButton.ToolTip);Assert.Same(animationsPane.TryFindResource("FolderImportIcon"),folderButton.Tag);
                // The Preview | Edit switch and the contextual editing strip sit together directly above the canvas; the timeline
                // toolbar keeps frame structure and timing only. Snap is a setting of the Tools tab. Operation feedback goes to the status bar.
                var previewToolbar=Assert.IsType<Border>(window.Named("TimelineToolBar"));
                Assert.Null(window.Named("ManipulationControls"));Assert.Null(window.Named("CompareToolBar"));
                Assert.DoesNotContain(Descendants(previewToolbar).OfType<RadioButton>(),_=>true);
                var strip=Assert.IsType<EditingStripView>(window.Named("EditingWorkspace"));
                Assert.Equal("PreviewHeader",Assert.IsAssignableFrom<FrameworkElement>(strip.Parent).Name);
                Assert.Equal(new[]{"Preview","Edit"},Descendants(Assert.IsType<StackPanel>(window.Named("ModeSwitch"))).OfType<RadioButton>().Select(r=>AutomationProperties.GetName(r)));
                Assert.Equal(new[]{"Tools","Compare","Transform","Repair","Diagnostics"},Descendants(Assert.IsType<WrapPanel>(window.Named("EditTabs"))).OfType<RadioButton>().Select(r=>(string)r.Content));
                Assert.Equal(Visibility.Collapsed,Assert.IsType<Border>(strip.FindName("EditingStrip")).Visibility); // Preview: the strip is hidden
                var snap=Assert.IsType<CheckBox>(strip.FindName("SnapToggle"));var gridSize=Assert.IsType<TextBox>(strip.FindName("GridSizeInput"));
                Assert.Contains(snap,Descendants(Assert.IsType<StackPanel>(strip.FindName("ToolsPanel"))));Assert.Contains(gridSize,Descendants(Assert.IsType<StackPanel>(strip.FindName("ToolsPanel"))));
                Assert.True(Assert.IsType<RadioButton>(window.Named("PreviewModeToggle")).IsChecked);Assert.False(Assert.IsType<RadioButton>(window.Named("EditModeToggle")).IsEnabled); // nothing open yet
                Assert.DoesNotContain(Descendants(Assert.IsType<Border>(window.Named("PreviewModeIndicator"))).OfType<ToggleButton>(),_=>true);
                Assert.Null(window.Named("StructureStatusText"));
                Assert.Null(Assert.IsType<Button>(window.Named("PlayButton")).Content); // icon-only, like the other transport buttons
                Assert.All(catalogActions,b=>{Assert.True(ToolTipService.GetShowOnDisabled(b));Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(b)));Assert.False(b.IsEnabled);});
                // Properties: character/animation/asset/source sections; no frame or state editing.
                var properties=Assert.IsType<PropertiesView>(window.Named("PropertiesPane"));
                foreach(var section in new[]{"CharacterSection","AnimationSection","AssetsSection","SourceSection","DiagnosticsSection"})Assert.IsType<Expander>(properties.FindName(section));
                Assert.False(Assert.IsType<Expander>(properties.FindName("DiagnosticsSection")).IsExpanded);
                var propertyButtons=Descendants(tabs.Items.Cast<TabItem>().Single(t=>(string)t.Header=="Properties")).OfType<Button>().ToArray();
                Assert.Contains(propertyButtons,b=>ReferenceEquals(b.Command,vm.ApplyReturnCommand));
                Assert.DoesNotContain(propertyButtons,b=>b.Command is {} c&&(ReferenceEquals(c,vm.ApplyDurationCommand)||ReferenceEquals(c,vm.ApplyLayerCommand)||ReferenceEquals(c,vm.StateCommand)||ReferenceEquals(c,vm.ApplyStatesCommand)));
                var states=Descendants((TabItem)tabs.Items[2]).OfType<Button>().ToArray();
                foreach(var command in new[]{vm.StateCommand,vm.RemoveStateCommand,vm.StateUpCommand,vm.StateDownCommand,vm.AddMappingCommand,vm.RemoveMappingCommand,vm.MoveMappingUpCommand,vm.MoveMappingDownCommand})
                    Assert.Contains(states,b=>ReferenceEquals(b.Command,command));
                Assert.Contains(states,b=>AutomationProperties.GetName(b)=="New state");Assert.Contains(states,b=>AutomationProperties.GetName(b)=="Rename state");
                Assert.IsType<TextBox>(Assert.IsType<StatesView>(window.Named("StatesPane")).FindName("StateSearch"));
                Assert.DoesNotContain(descendants.OfType<TabItem>(),t=>Equals(t.Header,"Inspector"));
                // Frame structure is edited from the timeline toolbar and its context menu, not from the Frame Editor.
                var frameStructure=new[]{vm.AddFrameBeforeCommand,vm.AddFrameAfterCommand,vm.DuplicateFrameCommand,vm.DeleteFrameCommand,vm.MoveFrameEarlierCommand,vm.MoveFrameLaterCommand};
                var timelineActions=Descendants(Assert.IsType<StackPanel>(window.Named("TimelineActions"))).OfType<Button>().ToArray();
                Assert.Equal(frameStructure,timelineActions.Select(b=>b.Command));
                Assert.All(timelineActions,b=>{Assert.NotNull(b.ToolTip);Assert.True(ToolTipService.GetShowOnDisabled(b));Assert.False(string.IsNullOrEmpty(AutomationProperties.GetName(b)));Assert.IsAssignableFrom<System.Windows.Media.Geometry>(b.Tag);});
                var timeline=Assert.IsType<ListBox>(window.Named("SourceTimeline"));var timelineMenu=Assert.IsType<ContextMenu>(timeline.ContextMenu);
                timelineMenu.PlacementTarget=timeline; // ContextMenuService assigns this when the menu opens
                var bound=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(()=>bound.Continue=false));Dispatcher.PushFrame(bound);
                Assert.Equal(frameStructure.Append(vm.SetReferenceCommand).Append(vm.TransformAnimationCommand).Append(vm.PasteRepairCommand).Append(vm.PropagateRepairCommand),timelineMenu.Items.OfType<MenuItem>().Where(m=>m.Command!=null).Select(m=>m.Command)); // plus Set as Comparison Reference, Transform, and the Paste Repair / Propagate Repair commands
                Assert.Equal(SelectionMode.Extended,timeline.SelectionMode);
                Assert.True(timeline.AllowDrop);
                tabs.SelectedIndex=1;content.UpdateLayout();
                var frameControls=Descendants((TabItem)tabs.Items[1]).OfType<Button>().ToArray();
                // Duration and layer X/Y apply on Enter/focus loss, so there are no separate Apply buttons for them.
                Assert.DoesNotContain(frameControls,b=>ReferenceEquals(b.Command,vm.ApplyDurationCommand)||ReferenceEquals(b.Command,vm.ApplyLayerCommand));
                Assert.DoesNotContain(frameControls,b=>frameStructure.Contains(b.Command)||ReferenceEquals(b.Command,vm.ShowFrameCommand));
                var frameEditor=Assert.IsType<FrameEditorView>(window.Named("FrameEditorPane"));
                Assert.IsType<TextBox>(frameEditor.FindName("DurationInput"));
                foreach(var command in new[]{vm.ApplyFrameControlsCommand,vm.RevertControlDraftsCommand,vm.ApplyMouthEditorCommand,vm.RemoveMouthEditorCommand,vm.RevertMouthEditorCommand})
                    Assert.Contains(frameControls,b=>ReferenceEquals(b.Command,command));
                Assert.DoesNotContain(frameControls,b=>ReferenceEquals(b.Command,vm.ApplyReturnCommand)); // animation return lives in Properties
                // Without an editable project the editing sections are hidden rather than shown disabled.
                Assert.Equal(Visibility.Collapsed,Assert.IsType<StackPanel>(frameEditor.FindName("FrameEditingSections")).Visibility);
                var pixels=Assert.IsType<Button>(frameEditor.FindName("EditPixelsButton"));
                Assert.Same(pixels,Assert.Single(frameControls,b=>AutomationProperties.GetName(b)=="Edit selected layer indexed pixels"));
                Assert.Equal("Edit Pixels…",pixels.Content);Assert.False(pixels.IsEnabled);
                Assert.True(ToolTipService.GetShowOnDisabled(pixels));Assert.Equal(vm.PixelEditorHint,pixels.ToolTip);
                var layers=Assert.IsType<Expander>(frameEditor.FindName("LayersGroup"));
                Assert.Equal("Layers",layers.Header);Assert.Contains(pixels,Descendants(layers));
                Assert.Contains(Assert.IsType<Button>(frameEditor.FindName("ImagesButton")),Descendants(layers));
                var layerActions=Assert.IsType<StackPanel>(frameEditor.FindName("LayerActions"));
                // Add layer opens an image menu (AddLayerWithImage) so choosing the new layer's image never changes the selected layer.
                Assert.Equal(new ICommand?[]{null,vm.DuplicateLayerCommand,vm.RemoveLayerCommand,vm.LayerUpCommand,vm.LayerDownCommand},Descendants(layerActions).OfType<Button>().Select(b=>b.Command));
                Assert.Same(frameEditor.FindName("AddLayerButton"),Descendants(layerActions).OfType<Button>().First());
                // Pixel editing and the image library share the layer toolbar with the layer actions.
                Assert.Same(layerActions.Parent,((FrameworkElement)pixels.Parent).Parent);
                Assert.Single(Descendants(layers).OfType<ListBox>());
                Assert.DoesNotContain(frameControls,b=>ReferenceEquals(b.Command,vm.RequestCommand)||ReferenceEquals(b.Command,vm.UndoCommand));
                tabs.SelectedIndex=0;content.UpdateLayout();
                var playback=Descendants((TabItem)tabs.Items[0]).OfType<Button>().ToArray();
                foreach(var command in new[]{vm.RequestCommand,vm.InterruptCommand,vm.AddRequestStepCommand,vm.AddInterruptStepCommand,vm.MoveStepUpCommand,vm.MoveStepDownCommand,vm.RemoveStepCommand,
                    vm.ClearSequenceCommand,vm.PlaySequenceCommand,vm.StopRequestsCommand,vm.ReplaySequenceCommand,vm.ClearHistoryCommand,vm.MouthDemoCommand,vm.ClearMouthCommand,vm.ExitCommand})
                    Assert.Contains(playback,b=>ReferenceEquals(b.Command,command));
                // Queue was behaviorally identical to Request (both are non-interrupting FIFO scheduler requests), so it has no button.
                // States moved to their own tab; sound is the global toolbar toggle.
                Assert.DoesNotContain(playback,b=>ReferenceEquals(b.Command,vm.QueueCommand)||ReferenceEquals(b.Command,vm.StateCommand));
                var playbackView=Assert.IsType<PlaybackView>(window.Named("PlaybackPane"));
                Assert.DoesNotContain(Descendants(playbackView).OfType<CheckBox>(),c=>Equals(c.Content,"Enable PCM effects"));
                Assert.Same(vm.MouthPoses,Assert.IsType<ItemsControl>(playbackView.FindName("MouthShapeList")).ItemsSource);
                Assert.True(Assert.IsType<ComboBox>(playbackView.FindName("RequestPicker")).IsEditable);
                foreach(var section in new[]{"RequestsSection","MouthSection","BranchSection"})Assert.IsType<Expander>(playbackView.FindName(section));
                Assert.Null(playbackView.FindName("StatesSection"));
                Assert.DoesNotContain(playback,b=>ReferenceEquals(b.Command,vm.ApplyDurationCommand));
                var transport=Assert.IsType<Border>(window.Named("PreviewTransport"));
                // Transport, then the zoom control (Zoom out, Zoom in, Actual size, Fit to viewport) that replaced the zoom ComboBox.
                Assert.Equal(new ICommand?[]{vm.PlayCommand,vm.PauseCommand,vm.StopCommand,vm.RestartCommand,vm.StepCommand,vm.ZoomOutCommand,vm.ZoomInCommand,vm.ActualSizeCommand,CharacterEditorCommands.FitToViewport},Descendants(transport).OfType<Button>().Select(b=>b.Command));
                Assert.DoesNotContain(Descendants(transport).OfType<ComboBox>(),_=>true);Assert.IsType<Slider>(window.Named("ZoomSlider"));
                Assert.Equal("PreviewWorkspace",Assert.IsType<Grid>(Assert.IsType<PreviewTransportView>(transport.Parent).Parent).Name);
                Assert.Equal(2,Descendants(transport).OfType<CheckBox>().Count());
                var previewPosition=Assert.IsType<TextBlock>(window.Named("PreviewPosition"));
                previewPosition.SetCurrentValue(TextBlock.TextProperty,"Demo Walk · Frame 2 / 2 · 50 / 120 ms · Paused");
                content.UpdateLayout();
                Assert.True(previewPosition.ActualHeight>=12,"Preview position needs a full text line.");
                Assert.True(previewPosition.TranslatePoint(new Point(0,previewPosition.ActualHeight),transport).Y<=transport.ActualHeight-3,
                    "Preview position must fit inside the transport, above its padded lower edge.");
                Assert.All(Descendants(transport).OfType<Button>(),b=>Assert.NotNull(b.ToolTip));
                var preview=Assert.IsType<ScrollViewer>(window.Named("PreviewViewport"));
                Assert.True(preview.ActualHeight>height-380,$"Preview height: {preview.ActualHeight}");
                var workspace=Assert.IsType<Grid>(window.Named("WorkspaceGrid"));
                var columns=workspace.ColumnDefinitions;
                columns[2].Width=new GridLength(268,columns[2].Width.GridUnitType);
                columns[4].Width=new GridLength(520,columns[4].Width.GridUnitType);
                content.Measure(new Size(804,560));content.Arrange(new Rect(0,0,804,560));content.UpdateLayout();
                Assert.True(toolbar.ActualWidth<=content.ActualWidth);
                Assert.True(preview.ActualWidth>=250);
                Assert.True(tabs.TranslatePoint(new Point(tabs.ActualWidth,0),content).X<=content.ActualWidth);
                Assert.All(buttons,b=>Assert.True(b.TranslatePoint(new Point(b.ActualWidth,0),toolbar).X<=toolbar.ActualWidth,$"Toolbar action clipped: {b.Name}"));
                Assert.All(catalogActions,b=>{Assert.True(b.ActualWidth>=24,$"Animation action too narrow: {b.Name}");Assert.True(b.TranslatePoint(new Point(b.ActualWidth,0),navigation).X<=navigation.ActualWidth,$"Animation action clipped: {b.Name}");});
                tabs.SelectedIndex=2;content.UpdateLayout();
                content.Measure(new Size(width-16,height-40));content.Arrange(new Rect(0,0,width-16,height-40));content.UpdateLayout();
                Assert.Equal(2,tabs.SelectedIndex);
                tabs.SelectedIndex=1;content.UpdateLayout();
                var editor=Assert.IsType<ScrollViewer>(frameEditor.FindName("FrameEditorViewport"));
                editor.ScrollToBottom();content.UpdateLayout();Assert.True(editor.ScrollableHeight==0||editor.VerticalOffset>0,"Frame editor must either fit or scroll.");
                window.DataContext=new { IsDirty=true,DocumentNameText=new string('W',180),DocumentStatusText="unsaved",SourceModeText="Editable project",ActivityText="Ready" };
                content.UpdateLayout();
                var dirtyMarker=Assert.Single(descendants.OfType<TextBlock>(),b=>b.Text==" * (unsaved)");
                Assert.Equal(Visibility.Visible,dirtyMarker.Visibility);
                Assert.True(dirtyMarker.ActualWidth>40);
                Assert.Equal(TextTrimming.None,dirtyMarker.TextTrimming);
                window.Close();
                var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);
            }
            catch(Exception ex){error=ex;}
            finally{Dispatcher.CurrentDispatcher.InvokeShutdown();}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(20)),"Window startup/close timed out.");
        Assert.Null(error);
    }
    static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        foreach(var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {yield return child;foreach(var nested in Descendants(child))yield return nested;}
    }
}

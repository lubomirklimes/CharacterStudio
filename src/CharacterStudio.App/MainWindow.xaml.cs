using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.ComponentModel;
using System.Windows.Threading;
using System.Windows.Automation;
using Microsoft.Win32;
using CharacterRuntime.Wpf;

namespace CharacterStudio.App;

public partial class MainWindow : Window
{
    readonly MainWindowViewModel model = new();
    bool allowClose,closePrompt;
    MainWindowViewModel? frameSelectionModel;
    bool frameSelectionRefreshQueued;
    readonly RecentFilesStore? recentFiles;
    readonly List<RecentFile> sessionRecent=[];
    readonly ScriptSettingsStore scriptSettings;
    ScriptWorkspaceViewModel? scripts;
    PackageWorkspaceViewModel? packages;
    public MainWindow():this(null){}
    public MainWindow(RecentFilesStore? recent,ScriptSettingsStore? scriptSettings=null)
    {
        recentFiles=recent;this.scriptSettings=scriptSettings??new ScriptSettingsStore(null);
        InitializeComponent(); DataContext = model;InitializeDirectManipulation();InitializeCompareView();InitializeCanvasNavigation();
        // Every newly opened character or project starts on the Playback tab.
        model.DocumentInstalled+=()=>{DetailsTabs.SelectedItem=PlaybackTab;scripts?.OnEditableCharacterChanged();};
        model.DocumentLocationUsed+=RememberLocation;
        DataContextChanged+=(_,_)=>ObserveFrameSelection(DataContext as MainWindowViewModel);
        ObserveFrameSelection(DataContext as MainWindowViewModel);
        Loaded+=(_,_)=>RefreshFrameSelection();
        SourceTimeline.Loaded+=(_,_)=>RefreshFrameSelection();
        DetailsTabs.SelectionChanged+=(_,e)=>{if(ReferenceEquals(e.Source,DetailsTabs))RefreshFrameSelection();};
        model.OpenRequested += PickFile;
        model.ExportRequested += ExportFile;
        model.ExportGifRequested += ExportGifFile;
        model.Animations.GifImportRequested += ShowGifImport;
        model.Animations.FolderImportRequested += ShowBatchImport;
        model.NewCharacterRequested += ShowNewCharacter;
        InputBindings.Add(new KeyBinding(model.NewCharacterCommand,Key.N,ModifierKeys.Control));
        model.DecompileRequested += DecompileFile;
        model.PartialImportPrompt = report => Task.FromResult(MessageBox.Show(this, MainWindowViewModel.PartialImportQuestion(report), "Partial ACS 1.5 import",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes);
        model.LegacyReportRequested += (title, text) => new LegacyReportWindow(title, text) { Owner = this }.ShowDialog();
        model.SaveAsRequested += SaveAsProject;
        model.CompileRequested += CompileProject;
        model.ExportAcdRequested += ExportAcd;
        model.DiagnosticNavigationRequested += ShowDiagnosticTarget;
        model.SaveAsPathPrompt=()=>Task.FromResult(PickNewProjectDirectory(Path.GetFileName(model.ProjectDirectory??"character")+"-edited"));
        model.UnsavedChangesPrompt=()=>Task.FromResult(MessageBox.Show(this,
            "This project has unsaved edits or pending drafts.\nYes: Save applied edits to the current project. Apply or revert drafts first.\nNo: Discard edits and continue.\nCancel: Keep this session open.",
            "Unsaved project — Save / Discard / Cancel",MessageBoxButton.YesNoCancel,MessageBoxImage.Warning) switch
            {MessageBoxResult.Yes=>UnsavedChoice.Save,MessageBoxResult.No=>UnsavedChoice.Discard,_=>UnsavedChoice.Cancel});
        Closing+=OnClosing;
        var renderTick = new RenderTick(model.Tick);
        Closed += (_, _) => {ObserveFrameSelection(null);renderTick.Dispose();packages?.Dispose();scripts?.Dispose(); model.Dispose();};
        if(this.scriptSettings.Current.Workspace is "Script" or "Package")Loaded+=(_,_)=>{if(IsCharacterWorkspace&&model.SourcePath==null)(this.scriptSettings.Current.Workspace=="Script"?ScriptWorkspaceToggle:PackageWorkspaceToggle).IsChecked=true;};
    }
    /// <summary>Opens the editor section a Playback link points to: selects its tab, expands the section, scrolls it into view
    /// and focuses its first field.</summary>
    public void ShowEditorSection(EditorSection section)
    {
        DetailsTabs.SelectedItem=section==EditorSection.AnimationReturn?PropertiesTab:FrameEditorTab;
        DetailsTabs.UpdateLayout();
        _=Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>
        {
            if(section==EditorSection.AnimationReturn)PropertiesPane.RevealAnimation();else FrameEditorPane.Reveal(section);
        }));
    }
    /// <summary>Shows where an authoring check points: the frame in the Frame Editor, the States tab, or a Properties section.</summary>
    void ShowDiagnosticTarget(string target)
    {
        switch(target)
        {
            case "frame":DetailsTabs.SelectedItem=FrameEditorTab;break;
            case "animation":DetailsTabs.SelectedItem=PropertiesTab;DetailsTabs.UpdateLayout();PropertiesPane.RevealAnimation();break;
            case "states":DetailsTabs.SelectedItem=StatesTab;break;
            case "metadata":DetailsTabs.SelectedItem=PropertiesTab;DetailsTabs.UpdateLayout();PropertiesPane.RevealMetadata();break;
            case "palette" or "character":DetailsTabs.SelectedItem=PropertiesTab;DetailsTabs.UpdateLayout();PropertiesPane.RevealCharacter(target=="palette");break;
            default:DetailsTabs.SelectedItem=PropertiesTab;DetailsTabs.UpdateLayout();PropertiesPane.RevealAssets();break;
        }
    }
    /// <summary>Compatibility wrapper: frame transitions, or the animation return editor.</summary>
    public void ShowFrameEditorSection(bool animationReturn=false)=>ShowEditorSection(animationReturn?EditorSection.AnimationReturn:EditorSection.Transitions);

    // Open dropdown: file dialog plus persisted recent files (in-memory only when no store is supplied, e.g. tests).
    IReadOnlyList<RecentFile> RecentItems=>recentFiles?.Items??sessionRecent;
    void RememberLocation(string path,bool isProject,string name)
    {
        if(recentFiles!=null){recentFiles.Add(path,isProject,name);return;}
        sessionRecent.RemoveAll(r=>r.Path.Equals(path,StringComparison.OrdinalIgnoreCase));sessionRecent.Insert(0,new(path,isProject,name,DateTime.UtcNow));
    }
    void OpenMenuClick(object sender,RoutedEventArgs e)
    {
        var menu=BuildOpenMenu();menu.PlacementTarget=OpenButton;menu.Placement=PlacementMode.Bottom;menu.IsOpen=true;
    }
    /// <summary>Builds the Open dropdown: Open File…, then recent characters and projects (missing ones disabled), then list maintenance.</summary>
    public ContextMenu BuildOpenMenu()
    {
        var menu=new ContextMenu{Name="OpenMenu"};AutomationProperties.SetName(menu,"Open menu");
        menu.Items.Add(new MenuItem{Header="_New Character…",InputGestureText="Ctrl+N",Command=model.NewCharacterCommand});
        menu.Items.Add(new MenuItem{Header="_Open File…",InputGestureText="Ctrl+O",Command=model.OpenCommand});
        // File › Export › ACD…: the only export of the whole character definition; per-animation exports stay on the toolbar.
        var export=new MenuItem{Header="_Export"};
        export.Items.Add(new MenuItem{Header="_ACD…",Command=model.ExportAcdCommand,ToolTip="The current project (applied edits) as a Microsoft Agent Character Description in a NEW folder; items that are not represented losslessly are listed in export-report.json."});
        AutomationProperties.SetName(export,"Export");menu.Items.Add(export);
        var settings=new MenuItem{Header="_Settings…",ToolTip="Protected directories that save, compile and export never write into."};
        settings.Click+=(_,_)=>new SettingsWindow(CharacterStudio.Imaging.ProtectedLocations.SettingsFile,CharacterStudio.Imaging.ProtectedLocations.Apply){Owner=this}.ShowDialog();
        AutomationProperties.SetName(settings,"Settings");menu.Items.Add(settings);
        menu.Items.Add(new Separator());
        var items=RecentItems;
        if(items.Count==0)menu.Items.Add(new MenuItem{Header="No recent files",IsEnabled=false});
        foreach(var recent in items)
        {
            bool exists=recent.Exists;
            var header=new StackPanel();
            header.Children.Add(new TextBlock{Text=recent.Title+(exists?"":"  (missing)"),FontWeight=FontWeights.SemiBold});
            header.Children.Add(new TextBlock{Text=$"{recent.Kind} · {recent.Path}",FontSize=11,Foreground=System.Windows.Media.Brushes.SlateGray,MaxWidth=520,TextTrimming=TextTrimming.CharacterEllipsis});
            var item=new MenuItem{Header=header,IsEnabled=exists&&model.OpenCommand.CanExecute(null),ToolTip=exists?recent.Path:"This file or project no longer exists: "+recent.Path};
            AutomationProperties.SetName(item,$"{recent.Title} ({recent.Kind}){(exists?"":" missing")}");AutomationProperties.SetHelpText(item,recent.Path);
            item.Click+=async(_,_)=>await model.OpenPathAsync(recent.Path);
            menu.Items.Add(item);
        }
        if(items.Count>0)
        {
            menu.Items.Add(new Separator());
            var prune=new MenuItem{Header="Remove Missing Entries",IsEnabled=items.Any(r=>!r.Exists)};
            prune.Click+=(_,_)=>{if(recentFiles!=null)recentFiles.RemoveMissing();else sessionRecent.RemoveAll(r=>!r.Exists);};
            var clear=new MenuItem{Header="Clear Recent Files"};
            clear.Click+=(_,_)=>{recentFiles?.Clear();sessionRecent.Clear();};
            menu.Items.Add(prune);menu.Items.Add(clear);
        }
        return menu;
    }
    void ObserveFrameSelection(MainWindowViewModel? next)
    {
        if(ReferenceEquals(frameSelectionModel,next))return;
        if(frameSelectionModel!=null)frameSelectionModel.PropertyChanged-=OnFrameSelectionChanged;
        frameSelectionModel=next;
        if(frameSelectionModel!=null){frameSelectionModel.PropertyChanged+=OnFrameSelectionChanged;RefreshFrameSelection();}
    }
    void OnFrameSelectionChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName is nameof(MainWindowViewModel.FrameRows) or nameof(MainWindowViewModel.SelectedFrameIndex) or nameof(MainWindowViewModel.SelectedFrameRow) or nameof(MainWindowViewModel.TimelineSelection))RefreshFrameSelection();
    }
    void RefreshFrameSelection()
    {
        if(frameSelectionRefreshQueued)return;frameSelectionRefreshQueued=true;
        _=Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>
        {
            frameSelectionRefreshQueued=false;var active=frameSelectionModel;
            if(active==null||!ReferenceEquals(active,DataContext))return;
            // Selector can clear its visual selection after an ItemsSource replacement
            // even when its bound row/index did not change. Repair after data binding settles.
            // The timeline is the only frame selector; the Frame Editor shows the same selection read-only.
            if(ReferenceEquals(SourceTimeline.DataContext,active)&&SourceTimeline.Items.Count==active.FrameRows.Length)
            {
                var wanted=active.TimelineSelection.DefaultIfEmpty(active.SelectedFrameIndex).Where(i=>i>=0&&i<active.FrameRows.Length).ToArray();
                if(!SourceTimeline.SelectedItems.OfType<EditorFrameRow>().Select(f=>f.Index).Order().SequenceEqual(wanted.Order()))
                {
                    syncingTimeline=true;
                    try {
                        SourceTimeline.SelectedItems.Clear();
                        foreach(int index in wanted)SourceTimeline.SelectedItems.Add(active.FrameRows[index]);
                    } finally {syncingTimeline=false;}
                }
                if(active.SelectedFrameRow is {} row)SourceTimeline.ScrollIntoView(row);
            }
        }));
    }
    void CanHistory(CanExecuteRoutedEventArgs e,RelayCommand command)
    {e.CanExecute=Keyboard.FocusedElement is not TextBoxBase&&Keyboard.FocusedElement is not PasswordBox&&command.CanExecute(null);e.Handled=true;}
    void OnUndo(object sender,ExecutedRoutedEventArgs e)=>model.UndoCommand.Execute(null);
    void OnRedo(object sender,ExecutedRoutedEventArgs e)=>model.RedoCommand.Execute(null);
    void OnCanUndo(object sender,CanExecuteRoutedEventArgs e)=>CanHistory(e,model.UndoCommand);
    void OnCanRedo(object sender,CanExecuteRoutedEventArgs e)=>CanHistory(e,model.RedoCommand);
    async void SaveAsProject()
    {string? destination=await model.SaveAsPathPrompt!();if(destination!=null)await model.SaveAsAsync(destination);}
    async void CompileProject()
    {
        var dialog=new SaveFileDialog { Title="Compile current project to a NEW ACS file",Filter="Microsoft Agent character|*.acs",
            DefaultExt=".acs",AddExtension=true,CheckPathExists=true,OverwritePrompt=false,
            FileName=Path.GetFileName(model.ProjectDirectory??"character")+"-compiled.acs" };
        dialog.InitialDirectory=DialogFolders.ForOutput(DialogFolders.Parent(model.ProjectDirectory));
        if(dialog.ShowDialog(this)==true)await model.CompileAsync(dialog.FileName);
    }
    /// <summary>File › Export › ACD…: a new folder for the character description, its images and sounds.</summary>
    async void ExportAcd()
    {
        string parent=DialogFolders.ForOutput(DialogFolders.Parent(model.ProjectDirectory));
        var dialog=new NewProjectDialog(parent,model.SuggestedAcdFolderName,("Export ACD to a new folder","Export a Microsoft Agent Character Description (.acd) with its images and sounds","ACD folder name","Export ACD")){Owner=this};
        if(dialog.ShowDialog()==true)await model.ExportAcdAsync(dialog.Destination);
    }
    async void OnClosing(object? sender,System.ComponentModel.CancelEventArgs e)
    {
        if(allowClose)return;e.Cancel=true;if(closePrompt)return;closePrompt=true;
        // the package first (its scripts open in the Script workspace are asked about with it), then the scripts, then the character
        try {if((packages==null||await packages.RequestCloseAsync())&&(scripts==null||await scripts.RequestCloseAsync())&&await model.RequestCloseAsync()){allowClose=true;_ = Dispatcher.BeginInvoke(new Action(Close));}}
        finally {closePrompt=false;}
    }
    /// <summary>Opens a character, project, CharacterScript or CharacterPack file (a script opens in the Script workspace, a package in the
    /// Package workspace; opening a package never runs its scripts).</summary>
    public async Task OpenPathAsync(string path)
    {
        string extension=Path.GetExtension(path);
        if(extension.Equals(CharacterStudio.Core.Packaging.PackageFiles.Extension,StringComparison.OrdinalIgnoreCase)){PackageWorkspaceToggle.IsChecked=true;await Packages.OpenAsync(path);return;}
        if(!extension.Equals(ScriptDocument.Extension,StringComparison.OrdinalIgnoreCase)){CharacterWorkspaceToggle.IsChecked=true;await model.OpenPathAsync(path);return;}
        Scripts.Open(path);ScriptWorkspaceToggle.IsChecked=true;
    }

    // ─────────────── Script workspace ───────────────
    /// <summary>The Script workspace (created when it is first shown).</summary>
    internal ScriptWorkspaceViewModel Scripts
    {
        get
        {
            if(scripts!=null)return scripts;
            scripts=new ScriptWorkspaceViewModel(scriptSettings);
            scripts.Stage.SetEditableCharacter(()=>model.ScriptCharacterSource,()=>model.ScriptCharacterName);
            ScriptWorkspaceHost.Content=new ScriptWorkspaceView{DataContext=scripts};
            ScriptToolbarHost.Content=new ScriptToolbarView{DataContext=scripts};
            return scripts;
        }
    }
    /// <summary>The Package workspace (created when it is first shown). Its scripts are edited, run and debugged in the Script workspace.</summary>
    internal PackageWorkspaceViewModel Packages
    {
        get
        {
            if(packages!=null)return packages;
            packages=new PackageWorkspaceViewModel(scriptSettings,()=>Scripts)
            {
                ShowScriptWorkspace=()=>ScriptWorkspaceToggle.IsChecked=true,
                OpenInCharacterWorkspace=async path=>{CharacterWorkspaceToggle.IsChecked=true;await model.OpenPathAsync(path);},
                CharacterWorkspaceSnapshot=()=>{var bytes=model.PackageCharacterSnapshot(out var name,out var problem);return (bytes,name,problem);},
            };
            PackageWorkspaceHost.Content=new PackageWorkspaceView{DataContext=packages};
            PackageToolbarHost.Content=new PackageToolbarView{DataContext=packages};
            return packages;
        }
    }
    public bool IsScriptWorkspace=>ScriptWorkspaceToggle.IsChecked==true;
    public bool IsPackageWorkspace=>PackageWorkspaceToggle.IsChecked==true;
    public bool IsCharacterWorkspace=>CharacterWorkspaceToggle.IsChecked==true;
    void OnWorkspaceChecked(object sender,RoutedEventArgs e)
    {
        if(ScriptWorkspaceHost==null||PackageWorkspaceHost==null||PackageWorkspaceToggle==null)return; // during InitializeComponent
        bool script=IsScriptWorkspace,package=IsPackageWorkspace,character=!script&&!package;
        if(script){var s=Scripts;s.OnEditableCharacterChanged();if(s.Documents.Count==0)s.New(ScriptExamples.Template);}
        if(package)_=Packages;
        ScriptWorkspaceHost.Visibility=script?Visibility.Visible:Visibility.Collapsed;
        ScriptToolbarHost.Visibility=script?Visibility.Visible:Visibility.Collapsed;
        PackageWorkspaceHost.Visibility=package?Visibility.Visible:Visibility.Collapsed;
        PackageToolbarHost.Visibility=package?Visibility.Visible:Visibility.Collapsed;
        WorkspaceGrid.Visibility=character?Visibility.Visible:Visibility.Collapsed;
        CharacterCommands.Visibility=character?Visibility.Visible:Visibility.Collapsed;
        SoundToggle.Visibility=character?Visibility.Visible:Visibility.Collapsed;
        Title=script?"CharacterStudio — Script Workspace":package?"CharacterStudio — Package Workspace":"CharacterStudio — Character Workspace";
        // The status bar's activity text follows the workspace on screen (the other workspaces keep their own status).
        System.Windows.Data.Binding Status()=>script?new(nameof(ScriptWorkspaceViewModel.Status)){Source=scripts}:package?new(nameof(PackageWorkspaceViewModel.Status)){Source=packages}:new(nameof(MainWindowViewModel.ActivityText));
        ActivityStatus.SetBinding(TextBlock.TextProperty,Status());
        ActivityStatus.SetBinding(ToolTipProperty,Status());
        scriptSettings.Update(st=>st with{Workspace=script?"Script":package?"Package":"Character"});
        if(script)Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>scripts?.Editor.Editor.Focus()));
    }
    void ShowBatchImport(){ if(model.CanAuthorAnimations) new BatchImportWindow(model){Owner=this}.ShowDialog(); }
    /// <summary>New Character: the wizard collects the settings, the session creates, saves and opens the project, and a chosen GIF
    /// is reviewed in the GIF import window, replacing the first animation's empty frame (one Undo step).</summary>
    async void ShowNewCharacter()
    {
        string parent=model.ProjectDirectory is {} open?Path.GetDirectoryName(open)!:Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var wizard=new NewCharacterWindow(parent){Owner=this};
        if(wizard.ShowDialog()!=true||wizard.Creation is not {} creation)return;
        if(!await model.CreateCharacterAsync(creation,wizard.Destination)||wizard.GifPath is not {} gif)return;
        model.Animations.SelectedAnimationIndex=0;await model.SelectionTask;
        new GifImportWindow(model,gif,replaceSelected:true,background:wizard.RemoveGifBackground,cropToContent:wizard.CropGifToContent){Owner=this}.ShowDialog();
    }
    string? PickNewProjectDirectory(string name)
    {
        string parent=DialogFolders.ForOutput(DialogFolders.Parent(model.ProjectDirectory),DialogFolders.Parent(model.SourcePath));
        var dialog=new NewProjectDialog(parent,name){Owner=this};
        return dialog.ShowDialog()==true?dialog.Destination:null;
    }
    async void DecompileFile()
    {
        string? source=model.SourcePath;
        if(source==null)
        {
            var dialog=new OpenFileDialog { Title="Choose ACS to decompile",Filter="Microsoft Agent character|*.acs",CheckFileExists=true,InitialDirectory=DialogFolders.ForOpen(CharacterStudio.Imaging.ProtectedLocations.Corpus) };
            if(dialog.ShowDialog(this)!=true)return;source=dialog.FileName;
        }
        string? destination=PickNewProjectDirectory(Path.GetFileNameWithoutExtension(source)+"-project");
        if(destination!=null)await model.DecompileAsync(source,destination);
    }
    async void PickFile()
    {
        var dialog = new OpenFileDialog { Filter = MainWindowViewModel.SupportedOpenFilter+"|CharacterScript (*.charscript)|*.charscript|CharacterPack (*.charpack)|*.charpack", CheckFileExists = true, Title = "Open character or project" };
        dialog.InitialDirectory = DialogFolders.ForOpen(model.ProjectDirectory, DialogFolders.Parent(model.SourcePath), CharacterStudio.Imaging.ProtectedLocations.Corpus);
        if (dialog.ShowDialog(this) == true) await OpenPathAsync(dialog.FileName);
    }
    async void ExportGifFile()
    {
        var dialog = new SaveFileDialog { Title = "Export selected animation as an animated GIF", Filter = "Animated GIF (*.gif)|*.gif", DefaultExt = ".gif", AddExtension = true, FileName = model.SuggestedGifName };
        dialog.InitialDirectory = DialogFolders.ForOutput(DialogFolders.Parent(model.SourcePath), DialogFolders.Parent(model.ProjectDirectory));
        if (dialog.ShowDialog(this) == true) await model.ExportGifAsync(dialog.FileName);
    }
    /// <summary>Opens the GIF import dialog for the current editable project.</summary>
    public void ShowGifImport()
    {
        if (!model.CanAuthorAnimations) return;
        new GifImportWindow(model) { Owner = this }.ShowDialog();
    }
    async void ExportFile()
    {
        var dialog = new SaveFileDialog { Title = "Export selected animation as PNG sprite sheet", Filter = "PNG sprite sheet (*.png)|*.png", DefaultExt = ".png", AddExtension = true, FileName = model.SuggestedExportName };
        dialog.InitialDirectory = DialogFolders.ForOutput(DialogFolders.Parent(model.SourcePath), DialogFolders.Parent(model.ProjectDirectory));
        if (dialog.ShowDialog(this) == true) await model.ExportAsync(dialog.FileName);
    }
}

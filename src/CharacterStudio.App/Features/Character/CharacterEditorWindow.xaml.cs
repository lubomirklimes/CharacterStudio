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

/// <summary>The Character editor: one character (an ACS file, opened read-only) or editable project per window. The application shell
/// (<see cref="AppShell"/>) creates it, routes documents to it and reads its character for the Script and Package editors.</summary>
public partial class CharacterEditorWindow : Window
{
    readonly CharacterEditorViewModel model = new();
    bool allowClose,closePrompt;
    readonly AppShell shell;
    /// <summary>A window outside an application (tests): in-memory recent documents, silent shell dialogs.</summary>
    public CharacterEditorWindow():this(null){}
    public CharacterEditorWindow(AppShell? shell)
    {
        this.shell=shell??AppShell.InMemory();
        InitializeComponent();DataContext=model;
        // the shell records recent documents of the windows it manages; a standalone window keeps its own in-memory list
        if(shell==null)model.DocumentLocationUsed+=(path,_,name)=>this.shell.Recent.Add(path,name);
        model.PropertyChanged+=(_,e)=>{if(e.PropertyName is nameof(CharacterEditorViewModel.DocumentPath) or nameof(CharacterEditorViewModel.IsDirty))UpdateTitle();};
        // Canvas keys work window-wide (Edit tool shortcuts, Escape ends a pan); a pan ends when the window loses activation.
        PreviewKeyDown+=CanvasView.OnWindowPreviewKeyDown;
        Deactivated+=(_,_)=>CanvasView.OnWindowDeactivated();
        // Inspector navigation: every newly opened character or project starts on the Playback tab.
        model.DocumentInstalled+=Inspector.ShowPlayback;
        // ... and at the largest zoom (up to 2×) that shows its whole canvas.
        model.DocumentInstalled+=CanvasView.FitNewDocument;
        model.DiagnosticNavigationRequested+=Inspector.ShowDiagnosticTarget;
        model.DiagnosticsPanelRequested+=Inspector.ShowDiagnosticsResults;
        // File and editing dialogs owned by this window.
        model.OpenRequested += PickFile;
        model.ExportRequested += ExportFile;
        model.ExportGifRequested += ExportGifFile;
        model.Animations.GifImportRequested += ShowGifImport;
        model.Animations.FolderImportRequested += ShowBatchImport;
        model.NewCharacterRequested += ShowNewCharacter;
        model.DecompileRequested += DecompileFile;
        model.SaveAsRequested += SaveAsProject;
        model.CompileRequested += CompileProject;
        model.ExportAcdRequested += ExportAcd;
        model.LegacyReportRequested += (title, text) => new LegacyReportWindow(title, text) { Owner = this }.ShowDialog();
        model.BulkRepairReviewRequested += rows => new BulkRepairWindow(model, rows) { Owner = this }.ShowDialog();
        model.BulkReviewRequested += (review, rows) => new BulkRepairWindow(model, rows, review) { Owner = this }.ShowDialog();
        model.DiagnosticProfileEditorRequested += () => new DiagnosticProfileWindow(model) { Owner = this }.ShowDialog();
        model.PartialImportPrompt = report => Task.FromResult(MessageBox.Show(this, CharacterEditorViewModel.PartialImportQuestion(report), "Partial ACS 1.5 import",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes);
        model.ConfirmPrompt = text => Task.FromResult(MessageBox.Show(this, text, "CharacterStudio", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes);
        model.NamePrompt = (title, initial) =>
        {
            var dialog = new AnimationNameDialog(new(title, initial, "Save", name => string.IsNullOrWhiteSpace(name) ? "Enter a name." : name.Trim().Length > 80 ? "Use at most 80 characters." : null, "Region name")) { Owner = this };
            return Task.FromResult(dialog.ShowDialog() == true ? dialog.AcceptedName : null);
        };
        model.SaveAsPathPrompt=()=>Task.FromResult(PickNewProjectDirectory(Path.GetFileName(model.ProjectDirectory??"character")+"-edited"));
        model.UnsavedChangesPrompt=()=>Task.FromResult(MessageBox.Show(this,
            "This project has unsaved edits or pending drafts.\nYes: Save applied edits to the current project. Apply or revert drafts first.\nNo: Discard edits and continue.\nCancel: Keep this session open.",
            "Unsaved project — Save / Discard / Cancel",MessageBoxButton.YesNoCancel,MessageBoxImage.Warning) switch
            {MessageBoxResult.Yes=>UnsavedChoice.Save,MessageBoxResult.No=>UnsavedChoice.Discard,_=>UnsavedChoice.Cancel});
        Closing+=OnClosing;
        var renderTick = new RenderTick(model.Tick);
        Closed += (_, _) => {renderTick.Dispose(); model.Dispose();};
    }
    /// <summary>The window's character editing session.</summary>
    public CharacterEditorViewModel Model=>model;
    void UpdateTitle()=>Title=model.DocumentPath is {} path?$"{System.IO.Path.GetFileName(path)}{(model.IsDirty?" *":"")} — Character Editor — CharacterStudio":"Character Editor — CharacterStudio";

    // Open dropdown: file dialog plus the application's recent documents (every editor's; each opens in its own editor).
    IReadOnlyList<RecentDocument> RecentItems=>shell.Recent.Items;
    void OnShowOpenMenu(object sender,ExecutedRoutedEventArgs e)
    {
        var menu=BuildOpenMenu();menu.PlacementTarget=e.OriginalSource as UIElement??Toolbar.OpenButton;menu.Placement=PlacementMode.Bottom;menu.IsOpen=true;
    }
    void OnFitToViewport(object sender,ExecutedRoutedEventArgs e)=>CanvasView.FitZoom();
    /// <summary>Builds the Open dropdown (the editor's file menu): New Character…, Open File…, Export ACD…, then recent characters and projects
    /// (missing ones disabled), then list maintenance. Settings is not repeated here: it is in the application menu (☰) shared by every editor.</summary>
    public ContextMenu BuildOpenMenu()
    {
        var menu=new ContextMenu{Name="OpenMenu"};AutomationProperties.SetName(menu,"Open menu");
        menu.Items.Add(new MenuItem{Header="_New Character…",InputGestureText="Ctrl+N",Command=model.NewCharacterCommand});
        menu.Items.Add(new MenuItem{Header="_Open File…",InputGestureText="Ctrl+O",Command=model.OpenCommand});
        menu.Items.Add(new Separator());
        // The only export of the whole character definition, one click deep (per-animation exports Sheet and GIF stay on the toolbar).
        var export=new MenuItem{Header="_Export ACD…",Command=model.ExportAcdCommand,
            ToolTip="Export the current project (applied edits) as a Microsoft Agent Character Description (.acd) in a NEW folder; items that are not represented losslessly are listed in export-report.json. Requires an editable project."};
        ToolTipService.SetShowOnDisabled(export,true);AutomationProperties.SetName(export,"Export ACD");menu.Items.Add(export);
        menu.Items.Add(new Separator());
        var items=RecentItems;
        if(items.Count==0)menu.Items.Add(new MenuItem{Header="No recent documents",IsEnabled=false});
        foreach(var recent in items)
        {
            bool exists=recent.Exists;
            var header=new StackPanel();
            header.Children.Add(new TextBlock{Text=recent.Title+(exists?"":"  (missing)"),FontWeight=FontWeights.SemiBold});
            header.Children.Add(new TextBlock{Text=$"{recent.KindLabel} · {recent.Path}",FontSize=11,Foreground=(System.Windows.Media.Brush)FindResource("TextMutedBrush"),MaxWidth=520,TextTrimming=TextTrimming.CharacterEllipsis});
            var item=new MenuItem{Header=header,IsEnabled=exists&&model.OpenCommand.CanExecute(null),ToolTip=exists?recent.Path:"This document no longer exists: "+recent.Path};
            AutomationProperties.SetName(item,$"{recent.Title} ({recent.KindLabel}){(exists?"":" missing")}");AutomationProperties.SetHelpText(item,recent.Path);
            item.Click+=async(_,_)=>await OpenPathAsync(recent.Path);
            menu.Items.Add(item);
        }
        if(items.Count>0)
        {
            menu.Items.Add(new Separator());
            var prune=new MenuItem{Header="Remove Missing Entries",IsEnabled=items.Any(r=>!r.Exists)};
            prune.Click+=(_,_)=>shell.Recent.RemoveMissing();
            var clear=new MenuItem{Header="Clear Recent Documents"};
            clear.Click+=(_,_)=>shell.Recent.Clear();
            menu.Items.Add(prune);menu.Items.Add(clear);
        }
        return menu;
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
        // Never overwrite: an existing destination is refused in the dialog loop, before compilation starts, and the dialog is shown again
        // with a free name next to it.
        while(dialog.ShowDialog(this)==true)
        {
            if(CharacterEditorViewModel.CompileDestinationProblem(dialog.FileName) is not {} problem){await model.CompileAsync(dialog.FileName);return;}
            MessageBox.Show(this,problem,"Compile ACS",MessageBoxButton.OK,MessageBoxImage.Information);
            string free=CharacterEditorViewModel.SuggestFreeCompileName(dialog.FileName);
            dialog.InitialDirectory=Path.GetDirectoryName(free);dialog.FileName=Path.GetFileName(free);
        }
    }
    /// <summary>File › Export › ACD…: a new folder for the character description, its images and sounds.</summary>
    async void ExportAcd()
    {
        string parent=DialogFolders.ForOutput(DialogFolders.Parent(model.ProjectDirectory));
        var dialog=new NewProjectDialog(parent,model.SuggestedAcdFolderName,("Export ACD to a new folder","Export a Microsoft Agent Character Description (.acd) with its images and sounds","ACD folder name","Export ACD")){Owner=this};
        if(dialog.ShowDialog()==true)await model.ExportAcdAsync(dialog.Destination);
    }
    /// <summary>Closes without the unsaved-changes question: only for a window the shell created that holds no document.</summary>
    internal void CloseUnprompted() { allowClose = true; Close(); }

    async void OnClosing(object? sender,System.ComponentModel.CancelEventArgs e)
    {
        if(allowClose)return;e.Cancel=true;if(closePrompt)return;closePrompt=true;
        try {if(await model.RequestCloseAsync()){allowClose=true;_ = Dispatcher.BeginInvoke(new Action(Close));}}
        finally {closePrompt=false;}
    }
    /// <summary>Opens a document: a character or project in this window (after its unsaved-changes question); a script or package in
    /// its own editor, through the shell.</summary>
    public Task<bool> OpenPathAsync(string path)=>shell.OpenDocumentAsync(path,target:this);

    void ShowBatchImport(){ if(model.CanAuthorAnimations) new BatchImportWindow(model){Owner=this}.ShowDialog(); }
    /// <summary>New Character: the wizard collects the settings, the session creates, saves and opens the project, and a chosen GIF
    /// is reviewed in the GIF import window, replacing the first animation's empty frame (one Undo step).</summary>
    async void ShowNewCharacter()=>await CreateNewCharacterAsync(this);
    /// <summary>The New Character workflow with its wizard owned by <paramref name="owner"/> (this window, or the Start window for a window that
    /// is not shown yet). The window is shown when the wizard is confirmed, before the project is created. False when the wizard is cancelled or creation fails.</summary>
    public async Task<bool> CreateNewCharacterAsync(Window? owner)
    {
        string parent=model.ProjectDirectory is {} open?Path.GetDirectoryName(open)!:Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var wizard=new NewCharacterWindow(parent){Owner=owner is {IsVisible:true}?owner:IsVisible?this:null};
        if(wizard.ShowDialog()!=true||wizard.Creation is not {} creation)return false;
        if(!IsVisible)Show();
        Activate();
        if(!await model.CreateCharacterAsync(creation,wizard.Destination))return false;
        if(wizard.GifPath is not {} gif)return true;
        model.Animations.SelectedAnimationIndex=0;await model.SelectionTask;
        new GifImportWindow(model,gif,replaceSelected:true,background:wizard.RemoveGifBackground,cropToContent:wizard.CropGifToContent){Owner=this}.ShowDialog();
        return true;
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
    /// <summary>Open (Ctrl+O): every supported document; characters open in this window, scripts and packages in their editors.</summary>
    async void PickFile()=>await shell.PickAndOpenAsync(this);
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

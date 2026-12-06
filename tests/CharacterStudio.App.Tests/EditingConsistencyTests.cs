using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CharacterStudio.App;
using Xunit;
using CharacterStudio.Core;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.App.Tests;

/// <summary>Graphical editing consistency (C-7, C-8) and accessible names (V5): one shortcut table for the canvas and the pixel editor,
/// Ctrl+Shift+Z as an additional Redo, corrected tooltips and defaults, and list items that announce their content.</summary>
public sealed class EditingConsistencyTests
{
    [Fact] public void PixelEditorToolsUseTheSameLettersAsTheEquivalentCanvasTools()
    {
        Key[] letters=Enumerable.Range((int)Key.A,26).Select(k=>(Key)k).ToArray();
        foreach(var modifiers in new[]{ModifierKeys.None,ModifierKeys.Shift})
            foreach(var key in letters)
            {
                if(EditingShortcuts.PixelToolFor(key,modifiers) is not {} pixel)continue;
                // Every pixel editor letter selects the canvas tool that does the same thing (never a different one).
                Assert.Equal(EditingShortcuts.CanvasEquivalent(pixel),EditingShortcuts.CanvasToolFor(key,modifiers));
            }
        Assert.Equal("Pencil",EditingShortcuts.PixelToolFor(Key.P,ModifierKeys.None));Assert.Equal(CanvasTool.Pencil,EditingShortcuts.CanvasToolFor(Key.P,ModifierKeys.None));
        Assert.Equal("Fill",EditingShortcuts.PixelToolFor(Key.G,ModifierKeys.None));Assert.Equal("Filled",EditingShortcuts.PixelToolFor(Key.U,ModifierKeys.Shift));
        Assert.Equal("Select",EditingShortcuts.PixelToolFor(Key.M,ModifierKeys.None));Assert.Equal("Move",EditingShortcuts.PixelToolFor(Key.V,ModifierKeys.None));
        // The former pixel letters that meant something else on the canvas (B = Brush there) or nothing (F, R, S) are gone.
        foreach(var key in new[]{Key.B,Key.F,Key.R,Key.S})Assert.Null(EditingShortcuts.PixelToolFor(key,ModifierKeys.None));
        Assert.Null(EditingShortcuts.PixelToolFor(Key.R,ModifierKeys.Shift));
        // Ctrl and Alt combinations are never tool letters (commands and access keys stay free).
        Assert.Null(EditingShortcuts.PixelToolFor(Key.P,ModifierKeys.Control));Assert.Null(EditingShortcuts.CanvasToolFor(Key.P,ModifierKeys.Alt));
    }

    [Fact] public void RedoAcceptsCtrlYAndCtrlShiftZ()
    {
        Assert.True(EditingShortcuts.IsRedo(Key.Y,ModifierKeys.Control));Assert.True(EditingShortcuts.IsRedo(Key.Z,ModifierKeys.Control|ModifierKeys.Shift));
        Assert.False(EditingShortcuts.IsRedo(Key.Z,ModifierKeys.Control));Assert.True(EditingShortcuts.IsUndo(Key.Z,ModifierKeys.Control));
        Assert.False(EditingShortcuts.IsUndo(Key.Z,ModifierKeys.Control|ModifierKeys.Shift));
        Assert.Contains("Ctrl+Shift+Z",EditingShortcuts.PixelEditorHelp);Assert.Contains("P Pencil",EditingShortcuts.PixelEditorHelp);
    }

    [UiFact] public void CharacterEditorBindsCtrlShiftZToRedoAndNamesItInTheTooltip()
    {
        var window=new CharacterEditorWindow();
        try
        {
            var binding=Assert.Single(window.InputBindings.OfType<KeyBinding>(),b=>b.Key==Key.Z&&b.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift));
            Assert.Same(ApplicationCommands.Redo,binding.Command);
            Assert.Contains(window.CommandBindings.OfType<CommandBinding>(),b=>ReferenceEquals(b.Command,ApplicationCommands.Redo));
            Assert.Contains("Ctrl+Shift+Z",(string)Assert.IsType<Button>(window.Named("RedoButton")).ToolTip);
        }
        finally{window.Close();}
    }

    [UiFact] public void PixelEditorTooltipsNameTheSharedShortcuts()
    {
        var session=new PixelEditorSession("image",2,2,[0u,0xFF0000u],0,()=>[0,1,1,0],_=>Task.FromResult(false),_=>Task.CompletedTask,_=>false,()=>"");
        var window=new PixelEditorWindow(session);
        try
        {
            var tools=window.ToolsPanel.Children.OfType<RadioButton>().ToDictionary(r=>(string)r.Tag,r=>(string)r.ToolTip);
            var expected=new Dictionary<string,string>{["Pencil"]="(P)",["Eraser"]="(E)",["Fill"]="(G)",["Line"]="(L)",["Rectangle"]="(U)",["Filled"]="(Shift+U)",["Select"]="(M)",["Move"]="(V)"};
            Assert.Equal(expected.Keys.Order(),tools.Keys.Order());
            foreach(var (tool,key) in expected)
            {
                Assert.Contains(key,tools[tool]);
                // The tooltip's key is the one the shared table maps to this tool.
                var parsed=key.Trim('(',')');var modifiers=parsed.StartsWith("Shift+",StringComparison.Ordinal)?ModifierKeys.Shift:ModifierKeys.None;
                Assert.Equal(tool,EditingShortcuts.PixelToolFor(Enum.Parse<Key>(parsed[^1..]),modifiers));
            }
            Assert.Contains("Ctrl+Shift+Z",(string)window.RedoButton.ToolTip);
        }
        finally{window.Close();}
    }

    [UiFact] public void MisleadingTooltipNamesDiagnosticsSettings()
    {
        var view=new DiagnosticsPanelView();
        var suppress=FindButtons(view).Single(b=>AutomationProperties.GetName(b)=="Suppress rule");
        Assert.Contains("Diagnostics › Settings… › Suppressions",(string)suppress.ToolTip);
    }

    [Fact] public void ListItemsAnnounceTheirContentInsteadOfTheRecordType()
    {
        var swatch=new NewCharacterWindow.SwatchItem(3,Brushes.Red,null,new Thickness(0),"Index 3 · #FF0000 · transparent");
        Assert.Equal("Index 3 · #FF0000 · transparent",swatch.ToString());
        Assert.Equal("Palette index 4 (transparent)",new PaletteEntry(4,Brushes.Red,true,"").ToString());
        Assert.Equal("Palette index 5",new PaletteEntry(5,Brushes.Red,false,"").ToString());
        Assert.Equal("2. Wave, plays",new StateMappingRow(1,"Wave",true,false).ToString());
        Assert.Equal("1. Idle",new StateMappingRow(0,"Idle",false,false).ToString());
        Assert.Equal("Beep",new EditorSoundChoice("Beep",-1,"Beep").ToString());
        Assert.Equal("Continue in order (default)",new EditorControlChoice(-2,"Continue in order (default)").ToString());
        Assert.Equal("Showing",new EditorStateRow(0,"Showing").ToString());
        Assert.Equal("face · 4×4, Authored · 2 layer/mouth uses",new ImageAssetRow("face",4,4,true,2).ToString());
        var shape=default(MouthShape);Assert.Equal($"{shape}, defined",new MouthShapeOption(shape,true,false).ToString());Assert.Equal($"{shape}, not defined",new MouthShapeOption(shape,false,false).ToString());
        Assert.DoesNotContain("{",new BatchReviewRow("Wave","Add",3,"","","",0,"").ToString());
    }

    [UiFact] public void TheNameDialogNamesItsFieldForStatesAndAnimations()
    {
        var state=new AnimationNameDialog(new("New state","Create","",_=>null,"State name"));
        try{Assert.Equal("State name",AutomationProperties.GetName(state.NameText));Assert.Equal("State name validation",AutomationProperties.GetName(state.ErrorText));}
        finally{state.Close();}
        var animation=new AnimationNameDialog(new("Rename animation","Rename","Greet",_=>null));
        try{Assert.Equal("Animation name",AutomationProperties.GetName(animation.NameText));}
        finally{animation.Close();}
    }

    [UiFact] public async Task NewBlankImageDefaultsToTheCanvasSize()
    {
        string root=Path.Combine(Path.GetTempPath(),"agentstudio-blank-default-"+Guid.NewGuid().ToString("N"));
        try
        {
            var p=ProjectDocument.CreateAuthored(48,64,[0x000000,0xFF0000],0);var history=new ProjectEditHistory(p.Model);
            string mouth=p.AddBlankImage(history,7,5);p.Save(root);
            using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(root);
            Assert.Equal((48,64),vm.BlankImageDefaultSize());
            // For a mouth shape the image it replaces gives the size.
            Assert.Equal((7,5),vm.BlankImageDefaultSize(mouth));
            var window=new ImageAssetsWindow(vm);
            try{Assert.Equal("48",window.WidthText.Text);Assert.Equal("64",window.HeightText.Text);}
            finally{window.Close();}
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    static IEnumerable<Button> FindButtons(DependencyObject parent)
    {
        foreach(var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if(child is Button b)yield return b;
            foreach(var nested in FindButtons(child))yield return nested;
        }
    }
}

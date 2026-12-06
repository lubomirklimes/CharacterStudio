using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Controls;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

/// <summary>File › Export › ACD… through the normal view-model path (snapshot of applied edits, new folder, report).</summary>
public sealed class AcdExportWorkflowTests : IDisposable
{
    readonly string root=Path.Combine(Path.GetTempPath(),"agentstudio-acd-ui-"+Guid.NewGuid().ToString("N"));
    readonly string project;
    public AcdExportWorkflowTests()
    {
        project=Path.Combine(root,"project");Directory.CreateDirectory(project);
        var m=new CharacterProject {SourceSha256=new string('0',64),SourceBytes=96,Metadata=new(){Major=2,Minor=1,Style=HeaderConventions.AuthoredStyle,UnknownHeader=2,Width=1,Height=1,
            Names=[new(0x0409,"Workflow","ACD export test","")]},
            Animations=[new(){Name="Greet",StoredName="GREET",ReturnType=2,Frames=[new(){DurationTicks=5,ExitFrame=-1}]}]};
        File.WriteAllBytes(Path.Combine(project,ProjectStore.ManifestName),JsonSerializer.SerializeToUtf8Bytes(m,ProjectStore.Json));
    }
    public void Dispose()=>Directory.Delete(root,true);

    [UiFact] public async Task ExportUsesAppliedEditsKeepsTheSessionAndReportsTheResult()
    {
        using var vm=new CharacterEditorViewModel();Assert.False(vm.ExportAcdCommand.CanExecute(null));
        await vm.OpenProjectAsync(project);Assert.True(vm.ExportAcdCommand.CanExecute(null));
        vm.DurationTicksText="invalid";Assert.False(vm.ExportAcdCommand.CanExecute(null)); // pending draft
        vm.DurationTicksText="42";vm.ApplyDurationCommand.Execute(null);Assert.True(vm.ExportAcdCommand.CanExecute(null));
        string output=Path.Combine(root,vm.SuggestedAcdFolderName);Task<bool> exporting=vm.ExportAcdAsync(output);
        Assert.True(vm.IsFileBusy);Assert.False(vm.ExportAcdCommand.CanExecute(null));
        Assert.True(await exporting);Assert.False(vm.IsFileBusy);Assert.True(vm.IsDirty);Assert.Equal(project,vm.ProjectDirectory);
        Assert.Contains("Exported ACD",vm.FileStatus);Assert.NotNull(vm.LastAcdExport);
        string text=Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(output,"Workflow.acd")));
        Assert.Contains("DefineAnimation \"Greet\"\r\n",text);Assert.Contains("\t\tDuration = 42\r\n",text);
        Assert.True(File.Exists(Path.Combine(output,"export-report.json")));Assert.True(File.Exists(Path.Combine(output,"Images","ColorTable.bmp")));
        Assert.Equal(5,ProjectDocument.Open(project).Model.Animations[0].Frames[0].DurationTicks); // the project on disk is untouched
        // The same folder again, the project folder itself and protected folders are refused; the session stays.
        Assert.False(await vm.ExportAcdAsync(output));Assert.Contains("failed",vm.FileStatus);
        Assert.False(await vm.ExportAcdAsync(Path.Combine(project,"acd")));Assert.False(Directory.Exists(Path.Combine(project,"acd")));
        Assert.False(await vm.ExportAcdAsync(global::CharacterStudio.Tests.ProtectedTestRoot.Inside("acd-forbidden")));Assert.True(vm.IsProject);Assert.False(vm.IsFileBusy);
    }

    [UiFact] public async Task CancellationPublishesNothingAndOriginalAcsCannotBeExported()
    {
        using var vm=new CharacterEditorViewModel();await vm.OpenProjectAsync(project);
        string output=Path.Combine(root,"cancelled");Task<bool> exporting=vm.ExportAcdAsync(output);vm.CancelFileCommand.Execute(null);
        Assert.False(await exporting);Assert.False(Directory.Exists(output));Assert.Empty(Directory.GetDirectories(root,".agentstudio-acd-*"));
        string acs=Path.Combine(root,"greet.acs");AcsCompiler.Compile(ProjectDocument.Open(project),acs);
        await vm.OpenAsync(acs);Assert.False(vm.ExportAcdCommand.CanExecute(null)); // an ACS opened directly is decompiled first
    }

    [UiFact] public void TheFileMenuOffersExportAcd()
    {
        var window=new CharacterEditorWindow();
        try
        {
            var vm=Assert.IsType<CharacterEditorViewModel>(window.DataContext);var menu=window.BuildOpenMenu();
            // One click deep in the Open dropdown (the editor's file menu), right after New Character… and Open File…; no nested submenu.
            var export=menu.Items.OfType<MenuItem>().Single(i=>ReferenceEquals(i.Command,vm.ExportAcdCommand));
            Assert.Equal("_Export ACD…",export.Header);Assert.Empty(export.Items);Assert.Equal(3,menu.Items.IndexOf(export));
            Assert.True(ToolTipService.GetShowOnDisabled(export));Assert.Contains("NEW folder",(string)export.ToolTip);
            Assert.DoesNotContain(menu.Items.OfType<MenuItem>(),i=>Equals(i.Header,"_Export"));
        }
        finally {window.Close();}
    }
}

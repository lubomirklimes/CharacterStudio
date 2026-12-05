using System.IO;
using System.Reflection;
using System.Windows.Threading;
using CharacterStudio.App;
using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App.Tests;

public sealed class PixelEditorAssetLifetimeTests
{
    [UiFact]public async Task UndoCreationInvalidatesExactPixelSessionAndLibraryRedoRestoresSameIdentity()
    {
        string root=Path.Combine(Path.GetTempPath(),"agentstudio-image-lifetime-"+Guid.NewGuid().ToString("N"));
        try
        {
            ProjectDocument.CreateAuthored(3,2,[0xa0000000,0xb0ff0000],7).Save(root);
            using var model=new CharacterEditorViewModel();await model.OpenProjectAsync(root);
            string id=await model.CreateBlankImageAsync(3,2);
            var session=Assert.IsType<PixelEditorSession>(model.CreateAssetPixelEditorSession(id));
            byte[] expected=session.ReadPixels();Assert.All(expected,p=>Assert.Equal(7,p));
            await session.NavigateHistory(false);Assert.Empty(model.ImageAssets());Assert.False(model.IsDirty);
            var unavailable=Assert.Throws<PixelEditorAssetUnavailableException>(()=>session.ReadPixels());
            Assert.Equal(id,unavailable.ImageId);Assert.Contains("Redo",unavailable.Message);
            await Assert.ThrowsAsync<PixelEditorAssetUnavailableException>(async()=>await session.ApplyStroke(expected));
            Assert.Empty(model.ImageAssets());Assert.False(model.IsDirty);
            model.RedoCommand.Execute(null);await model.EditorTask;
            Assert.Equal(id,Assert.Single(model.ImageAssets()).Id);Assert.Equal(expected,session.ReadPixels());
            Assert.Equal(expected,model.CreateAssetPixelEditorSession(id)!.ReadPixels());
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }

    [UiFact]public void PixelWindowClosesWhenGlobalHistoryRemovesItsImage()
    {
        Exception? error=null;
        var thread=new Thread(()=>
        {
            try
            {
                var session=new PixelEditorSession("removed",1,1,[0u],7,()=>[7],_=>Task.FromResult(false),_=>Task.CompletedTask,_=>false,()=>"");
                var window=new PixelEditorWindow(session);bool closed=false;window.Closed+=(_,_)=>closed=true;
                var run=typeof(PixelEditorWindow).GetMethod("RunAsync",BindingFlags.NonPublic|BindingFlags.Instance)!;
                var action=new Func<Task<bool>>(()=>Task.FromException<bool>(new PixelEditorAssetUnavailableException("removed")));
                ((Task)run.Invoke(window,[action,"not applied"])!).GetAwaiter().GetResult();
                Assert.True(closed);Assert.False(window.IsVisible);
            }
            catch(Exception ex){error=ex;}
            finally{Dispatcher.CurrentDispatcher.InvokeShutdown();}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();Assert.True(thread.Join(TimeSpan.FromSeconds(20)),"Pixel dialog lifetime check timed out.");
        Assert.Null(error);
    }
}

using Xunit;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Imaging;
using CharacterStudio.Core;

namespace CharacterStudio.Tests;

public class StateTests
{
    [Fact] public void OrderedCandidatesPreserveNamesAndReportInvalidReferences()
    {
        var input=new[]{"missing","b","A"};var catalog=new StateCatalog(new Dictionary<string,string[]>{{"Showing",input}},["A","B"]);
        input[1]="changed";var result=catalog.Select("SHOWING");Assert.Equal("Showing",result.StateName);Assert.Equal("B",result.AnimationName);
        Assert.Equal(new[]{"B","A"},result.Candidates);Assert.Contains("missing",result.Diagnostic);
    }
    [Theory] [InlineData("missing")] [InlineData("Empty")] [InlineData("Broken")]
    public void UnknownEmptyAndInvalidMappingsHaveNoFallbackAlias(string name)
    {
        var catalog=new StateCatalog(new Dictionary<string,string[]>{{"Empty",[]},{"Broken",["absent"]}},["A"]);
        var selection=catalog.Select(name);Assert.Null(selection.AnimationName);
        Assert.Throws<ArgumentException>(()=>StateCatalog.Dispatch(new AnimationScheduler([]),selection,0));
    }
    [Fact] public void AmbiguousCaseAndAnimationReferencesAreReported()
    {
        var catalog=new StateCatalog(new Dictionary<string,string[]>{{"State",["a"]},{"STATE",["A"]}},["A","a"]);
        Assert.Null(catalog.Select("state").AnimationName);
        catalog=new(new Dictionary<string,string[]>{{"State",["a"]}},["A","a"]);Assert.Null(catalog.Select("State").AnimationName);
    }
    [Fact] public void DeterministicFirstConsumesNoRandomAndInjectedSelectionIsBounded()
    {
        int calls=0;var catalog=new StateCatalog(new Dictionary<string,string[]>{{"Hearing",["A","B"]}},["A","B"],n=>{calls++;return n-1;});
        Assert.Equal("A",catalog.Select("Hearing").AnimationName);Assert.Equal(0,calls);
        Assert.Equal("B",catalog.Select("Hearing",StateSelectionPolicy.SeededChoice).AnimationName);Assert.Equal(1,calls);
        var invalid=new StateCatalog(new Dictionary<string,string[]>{{"X",["A"]}},["A"],_=>99);
        Assert.Throws<ArgumentOutOfRangeException>(()=>invalid.Select("X",StateSelectionPolicy.SeededChoice));
    }
    [Fact] public void StateSwitchAndExplicitPlayCancelPriorStateWithoutAutomaticRetry()
    {
        var catalog=new StateCatalog(new Dictionary<string,string[]>{{"Showing",["A"]},{"Speaking",["B"]}},["A","B"]);
        BranchFrame[] frames=[new(100,-2,[])];var scheduler=new AnimationScheduler([new("A",2,"",frames),new("B",2,"",frames)]);
        long show=StateCatalog.Dispatch(scheduler,catalog.Select("Showing"),0);scheduler.Update(1);scheduler.DrainEvents();
        long speak=StateCatalog.Dispatch(scheduler,catalog.Select("Speaking"),1);scheduler.Update(2);
        long manual=scheduler.Request("A",2);scheduler.Update(1000);
        Assert.Equal(RequestStatus.Cancelled,scheduler.Requests.Single(r=>r.Id==show).Status);
        Assert.Equal(RequestStatus.Cancelled,scheduler.Requests.Single(r=>r.Id==speak).Status);
        Assert.Equal(RequestStatus.Completed,scheduler.Requests.Single(r=>r.Id==manual).Status);
        Assert.Contains(scheduler.DrainEvents(),e=>e.Kind=="state"&&e.Detail=="Speaking");
        Assert.Equal(0,scheduler.QueueCount);
    }
    [CorpusFact] public void ActualGenieMerlinStatesDispatchTheirActualSourceAnimations()
    {
        string root=Environment.GetEnvironmentVariable("AGENTSTUDIO_CORPUS")!;
        foreach(string file in new[]{"Genie.acs","Merlin.acs"})
        {
            var c=AcsReader.ReadFile(Path.Combine(root,"Best",file));var catalog=new StateCatalog(c.States,c.Animations.Select(a=>a.Name));
            Assert.Equal(c.States.Keys,catalog.Names);
            foreach(string name in new[]{"Showing","Hiding","Speaking"})
            {
                var selection=catalog.Select(name);Assert.NotNull(selection.AnimationName);
                Assert.Contains(c.States.Single(s=>s.Key.Equals(name,StringComparison.OrdinalIgnoreCase)).Value,a=>a.Equals(selection.AnimationName,StringComparison.OrdinalIgnoreCase));
                var scheduler=AcsScheduler.Create(c);long id=StateCatalog.Dispatch(scheduler,selection,0);scheduler.Update(10000);
                Assert.Equal(RequestStatus.Completed,scheduler.Requests.Single(r=>r.Id==id).Status);
            }
        }
    }
}

using System.Runtime.ExceptionServices;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;

namespace CharacterStudio.Core;

/// <summary>
/// Bounded parallel per-file work for persistence passes. Results are always consumed in the caller's
/// deterministic order, and a failure is reported as the exception of the lowest failing index, so the
/// outcome (value or exception type) is the same as the sequential loop it replaces.
/// </summary>
internal static class ProjectParallel
{
    // File-system latency (and on-access scanning) dominates; more threads than this stop helping on SSDs.
    internal static int Degree=Math.Clamp(Environment.ProcessorCount,1,8);
    const int SequentialBelow=32;

    public static void For(int count,CancellationToken cancellation,Action<int> body)
    {
        if(count<SequentialBelow||Degree<=1)
        {
            for(int i=0;i<count;i++){cancellation.ThrowIfCancellationRequested();body(i);}
            return;
        }
        int firstFailure=int.MaxValue;Exception? failure=null;object gate=new();
        Parallel.For(0,count,new ParallelOptions{MaxDegreeOfParallelism=Degree},(i,state)=>
        {
            if(Volatile.Read(ref firstFailure)<i)return;
            try {cancellation.ThrowIfCancellationRequested();body(i);}
            catch(Exception ex)
            {
                lock(gate){if(i<firstFailure){firstFailure=i;failure=ex;}}
                state.Break();
            }
        });
        if(failure!=null)ExceptionDispatchInfo.Capture(failure).Throw();
    }
}

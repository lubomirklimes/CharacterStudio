using System.Windows.Threading;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace CharacterStudio.App.Tests;

// CharacterEditorViewModel and its feature view models are single-threaded, like every WPF view model: in the application
// every await resumes on the dispatcher. xUnit runs async tests without a single-threaded synchronization context, so
// continuations of the test and of the view model's own async work (selection decoding, editor tasks) resumed on
// different thread-pool threads at the same time and raced on the notification-batching collections. These attributes
// run each test (constructor, body and Dispose) on its own STA thread with a WPF DispatcherSynchronizationContext, which
// is the threading model the view models are written for.

/// <summary>A <see cref="FactAttribute"/> that runs on a dedicated WPF dispatcher thread.</summary>
[XunitTestCaseDiscoverer("CharacterStudio.App.Tests.UiFactDiscoverer", "CharacterStudio.App.Tests")]
[AttributeUsage(AttributeTargets.Method)]
public sealed class UiFactAttribute : FactAttribute;

/// <summary>A <see cref="TheoryAttribute"/> whose rows run on a dedicated WPF dispatcher thread.</summary>
[XunitTestCaseDiscoverer("CharacterStudio.App.Tests.UiTheoryDiscoverer", "CharacterStudio.App.Tests")]
[AttributeUsage(AttributeTargets.Method)]
public sealed class UiTheoryAttribute : TheoryAttribute;

public sealed class UiFactDiscoverer(IMessageSink sink) : IXunitTestCaseDiscoverer
{
    public IEnumerable<IXunitTestCase> Discover(ITestFrameworkDiscoveryOptions options, ITestMethod method, IAttributeInfo attribute) =>
        [new UiTestCase(sink, options.MethodDisplayOrDefault(), options.MethodDisplayOptionsOrDefault(), method)];
}

public sealed class UiTheoryDiscoverer(IMessageSink sink) : TheoryDiscoverer(sink)
{
    protected override IEnumerable<IXunitTestCase> CreateTestCasesForDataRow(ITestFrameworkDiscoveryOptions options, ITestMethod method, IAttributeInfo attribute, object[] row) =>
        [new UiTestCase(DiagnosticMessageSink, options.MethodDisplayOrDefault(), options.MethodDisplayOptionsOrDefault(), method, row)];
    protected override IEnumerable<IXunitTestCase> CreateTestCasesForTheory(ITestFrameworkDiscoveryOptions options, ITestMethod method, IAttributeInfo attribute) =>
        [new UiTheoryTestCase(DiagnosticMessageSink, options.MethodDisplayOrDefault(), options.MethodDisplayOptionsOrDefault(), method)];
}

public sealed class UiTestCase : XunitTestCase
{
    [Obsolete("Called by the de-serializer", true)] public UiTestCase() { }
    public UiTestCase(IMessageSink sink, TestMethodDisplay display, TestMethodDisplayOptions options, ITestMethod method, object[]? arguments = null)
        : base(sink, display, options, method, arguments) { }
    public override Task<RunSummary> RunAsync(IMessageSink sink, IMessageBus bus, object[] arguments, ExceptionAggregator aggregator, CancellationTokenSource cancellation) =>
        UiThread.Run(() => base.RunAsync(sink, bus, arguments, aggregator, cancellation));
}

public sealed class UiTheoryTestCase : XunitTheoryTestCase
{
    [Obsolete("Called by the de-serializer", true)] public UiTheoryTestCase() { }
    public UiTheoryTestCase(IMessageSink sink, TestMethodDisplay display, TestMethodDisplayOptions options, ITestMethod method)
        : base(sink, display, options, method) { }
    public override Task<RunSummary> RunAsync(IMessageSink sink, IMessageBus bus, object[] arguments, ExceptionAggregator aggregator, CancellationTokenSource cancellation) =>
        UiThread.Run(() => base.RunAsync(sink, bus, arguments, aggregator, cancellation));
}

/// <summary>Runs asynchronous work on a fresh STA thread whose dispatcher pumps until the work completes.</summary>
public static class UiThread
{
    public static Task<T> Run<T>(Func<Task<T>> work)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            if (EmulateStandardDpi) SetThreadDpiAwarenessContext(DpiAwarenessContextUnaware);
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            var frame = new DispatcherFrame();
            dispatcher.InvokeAsync(async () =>
            {
                try { completion.SetResult(await work()); }
                catch (Exception error) { completion.SetException(error); }
                finally { frame.Continue = false; }
            });
            Dispatcher.PushFrame(frame);
            dispatcher.InvokeShutdown();
        }) { IsBackground = true, Name = "UI test dispatcher" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    /// <summary>AGENTSTUDIO_TEST_DPI_UNAWARE=1: the windows of UI tests are DPI-unaware, so WPF lays them out at 96 DPI (100 % display scaling) on any
    /// display. It reproduces the layout of a 100 % machine (such as a CI runner) on a scaled desktop; normal runs use the desktop's own DPI.</summary>
    static readonly bool EmulateStandardDpi = Environment.GetEnvironmentVariable("AGENTSTUDIO_TEST_DPI_UNAWARE") == "1";
    static readonly IntPtr DpiAwarenessContextUnaware = new(-1);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
}

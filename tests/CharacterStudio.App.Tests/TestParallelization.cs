// WPF loads compiled XAML (BAML) through System.IO.Packaging, whose PackagePart stream bookkeeping is not thread-safe. The application
// has a single UI thread, but these tests create windows on many STA threads at the same time. With the B1 editing strip (more
// compiled XAML per window) concurrent window construction intermittently threw NullReferenceException in
// PackagePart.IsStreamClosed (Application.LoadComponent). App tests therefore run one at a time; every test still runs on its own
// WPF dispatcher thread ([UiFact]/[UiTheory]), which is the threading model of the view models.
[assembly: Xunit.CollectionBehavior(DisableTestParallelization = true)]

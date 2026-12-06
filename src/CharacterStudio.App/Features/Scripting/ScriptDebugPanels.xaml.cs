using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace CharacterStudio.App;

/// <summary>The bottom panel of the Script editor over a <see cref="ScriptDebugSession"/> DataContext: Diagnostics (of
/// <see cref="Workspace"/>), Call Stack with the execution context selector, Locals, Globals, Watch, Breakpoints and Events. Activation
/// (double-click) of a breakpoint or an event row asks the session to navigate; a suspension shows the Call Stack page unless a variable
/// page is in front.</summary>
public partial class ScriptDebugPanelsView : UserControl
{
    public static readonly DependencyProperty WorkspaceProperty = DependencyProperty.Register(nameof(Workspace), typeof(ScriptWorkspaceViewModel), typeof(ScriptDebugPanelsView),
        new PropertyMetadata(null));

    ScriptDebugSession? observed;
    bool followEvents = true;

    public ScriptDebugPanelsView()
    {
        InitializeComponent();
        // The event list follows new events while it shows the newest one (scrolling up to read older events stops following). A new run
        // always brings the list back to the newest events, and so does showing the Events page or changing a filter while following.
        ((INotifyCollectionChanged)EventGrid.Items).CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems?.OfType<ScriptEventItem>().Any(i => i.IsRunStart) == true) followEvents = true;
            if (e.Action is not (NotifyCollectionChangedAction.Add or NotifyCollectionChangedAction.Reset)) return;
            ScrollEventsToLatest();
        };
        EventGrid.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            if (e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0) followEvents = e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 1;
        }));
        EventGrid.IsVisibleChanged += (_, _) => { if (EventGrid.IsVisible) ScrollEventsToLatest(); };
        DataContextChanged += (_, _) =>
        {
            if (observed is not null) observed.Suspended -= OnSuspended;
            observed = DataContext as ScriptDebugSession;
            if (observed is not null) observed.Suspended += OnSuspended;
        };
    }

    /// <summary>The Events list follows the newest events (false after the user scrolled up to older ones, until the next run starts).</summary>
    public bool FollowsLatestEvents => followEvents;

    void ScrollEventsToLatest()
    {
        if (!followEvents || EventGrid.Items.Count == 0) return;
        EventGrid.ScrollIntoView(EventGrid.Items[EventGrid.Items.Count - 1]);
    }

    /// <summary>The workspace whose diagnostics the Diagnostics page lists (null: the page is empty).</summary>
    public ScriptWorkspaceViewModel? Workspace { get => (ScriptWorkspaceViewModel?)GetValue(WorkspaceProperty); set => SetValue(WorkspaceProperty, value); }

    ScriptDebugSession? Session => DataContext as ScriptDebugSession;

    /// <summary>Shows one of the pages: "Diagnostics", "Call Stack", "Locals", "Globals", "Watch", "Breakpoints" or "Events".</summary>
    public void ShowTab(string header)
    {
        foreach (var item in Tabs.Items) if (item is TabItem tab && Equals(tab.Header, header)) { tab.IsSelected = true; return; }
    }

    /// <summary>A suspension shows the Call Stack page unless the user is looking at Locals, Globals, Watch or Call Stack.</summary>
    void OnSuspended(object? sender, EventArgs e)
    {
        if (Tabs.SelectedItem is TabItem { Header: "Locals" or "Globals" or "Watch" or "Call Stack" }) return;
        ShowTab("Call Stack");
    }

    void BreakpointDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (BreakpointGrid.SelectedItem is ScriptBreakpoint b) Session?.Navigate(b);
    }

    void EventDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (EventGrid.SelectedItem is ScriptEventItem item) Session?.Navigate(item);
    }
}

using System.Windows.Controls;
using System.Windows.Input;

namespace CharacterStudio.App;

/// <summary>The debugger panels of the Script workspace (Call Stack, Locals, Globals, Watch, Breakpoints, Events) over a
/// <see cref="ScriptDebugSession"/> DataContext. Activation (double-click) of a breakpoint or an event row asks the session to navigate.</summary>
public partial class ScriptDebugPanelsView : UserControl
{
    public ScriptDebugPanelsView()
    {
        InitializeComponent();
        // The event list follows new events while it shows the newest one (scrolling up to read older events stops following).
        ((System.Collections.Specialized.INotifyCollectionChanged)EventGrid.Items).CollectionChanged += (_, e) =>
        {
            if (e.Action != System.Collections.Specialized.NotifyCollectionChangedAction.Add || EventGrid.Items.Count == 0 || !followEvents) return;
            EventGrid.ScrollIntoView(EventGrid.Items[EventGrid.Items.Count - 1]);
        };
        EventGrid.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, e) =>
        {
            if (e.ExtentHeightChange == 0) followEvents = e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 1;
        }));
    }

    bool followEvents = true;

    ScriptDebugSession? Session => DataContext as ScriptDebugSession;

    /// <summary>Shows one of the tabs: "Call Stack", "Locals", "Globals", "Watch", "Breakpoints" or "Events".</summary>
    public void ShowTab(string header)
    {
        foreach (var item in Tabs.Items) if (item is TabItem tab && Equals(tab.Header, header)) { tab.IsSelected = true; return; }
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

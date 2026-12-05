using System.Windows;
using System.Windows.Controls;
using Xunit;
using static CharacterStudio.App.Tests.DebuggerTestSource;

namespace CharacterStudio.App.Tests;

public sealed class ScriptingDebuggerPanelsViewTests
{
    const string Text = """
        Version 1.0
        Type Point
            X As Long
            Y As Long
        End Type
        Dim P As Point
        Dim Items(1 To 300) As Long
        Public Sub Main()
            Dim k As Long
            P.X = 1
            k = 2
        End Sub
        """;

    [UiFact]
    public void ThePanelsBindToASuspendedSession()
    {
        using var host = new DebuggerTestHost();
        using var session = new ScriptDebugSession(host);
        var set = new ScriptBreakpointSet();
        set.Add(Line(Text, "k = 2"));
        set.Add(Line(Text, "Dim k"));
        session.Breakpoints = set;
        session.AddWatch("P.X");
        var view = new ScriptDebugPanelsView { DataContext = session };
        var window = new Window { Content = view, Width = 900, Height = 400, ShowInTaskbar = false, WindowStyle = WindowStyle.None, Left = -10000, Top = -10000 };
        try
        {
            window.Show();
            Start(session, Valid(Text, host), set);
            host.Frame();
            Assert.True(session.IsSuspended);
            foreach (string tab in new[] { "Diagnostics", "Call Stack", "Locals", "Globals", "Watch", "Breakpoints", "Events" })
            {
                view.ShowTab(tab);
                window.UpdateLayout();
            }
            Assert.Single(((DataGrid)view.FindName("CallStackGrid")).Items);
            Assert.Empty(((DataGrid)((FrameworkElement)view.FindName("DiagnosticsPanel")).FindName("DiagnosticGrid")).Items);   // no workspace: no diagnostics
            Assert.Equal(2, ((DataGrid)view.FindName("BreakpointGrid")).Items.Count);
            Assert.True(((DataGrid)view.FindName("EventGrid")).Items.Count >= 3);
            Assert.Equal("1", session.Watches.Single().Value);

            // expanding a large array in the tree materializes one page
            view.ShowTab("Globals");
            window.UpdateLayout();
            var items = session.Globals.Single(n => n.Name == "Items");
            items.IsExpanded = true;
            window.UpdateLayout();
            Assert.Equal(101, items.Children.Count);

            // Remove all from the Breakpoints panel
            Assert.True(session.RemoveAllBreakpointsCommand.CanExecute(null));
            session.RemoveAllBreakpointsCommand.Execute(null);
            Assert.Empty(set.Items);
            session.Stop();
            window.UpdateLayout();
            Assert.Empty(((DataGrid)view.FindName("CallStackGrid")).Items);
        }
        finally { window.Close(); }
    }
}

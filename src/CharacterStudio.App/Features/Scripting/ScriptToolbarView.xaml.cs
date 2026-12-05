using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace CharacterStudio.App;

/// <summary>The Script editor's toolbar commands in two groups: script files (New ▾, Open ▾, Save, Save As, Validate) and Run/Debug (entry,
/// Run, Debug/Continue, Pause, Stop, Restart, Step Into/Over/Out, Toggle breakpoint).</summary>
public partial class ScriptToolbarView : UserControl
{
    public ScriptToolbarView() => InitializeComponent();

    ScriptWorkspaceViewModel? Model => DataContext as ScriptWorkspaceViewModel;

    /// <summary>Run's tool tip: what it does, or why it is not available.</summary>
    public static IValueConverter RunTip { get; } = new RunTipConverter();

    sealed class RunTipConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => value is string { Length: > 0 } reason ? "Run without breakpoints (Ctrl+F5) — not available: " + reason : "Run the selected entry without breakpoints (Ctrl+F5)";
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
    }

    void NewMenuClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { } model) return;
        var menu = new ContextMenu { Name = "NewScriptMenu" };
        menu.Items.Add(new MenuItem { Header = "_Empty script", InputGestureText = "Ctrl+N", Command = model.NewCommand });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Examples (CharacterRuntime.Conformance)", IsEnabled = false });
        foreach (var example in model.Examples)
            menu.Items.Add(new MenuItem { Header = example.Title, Command = model.NewFromExampleCommand, CommandParameter = example, ToolTip = "A new untitled copy of " + example.FileName });
        Show(menu, (Button)sender);
    }

    void OpenMenuClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { } model) return;
        var menu = new ContextMenu { Name = "OpenScriptMenu" };
        menu.Items.Add(new MenuItem { Header = "_Open Script…", InputGestureText = "Ctrl+O", Command = model.OpenCommand });
        menu.Items.Add(new Separator());
        if (model.RecentScripts.Count == 0) menu.Items.Add(new MenuItem { Header = "No recent scripts", IsEnabled = false });
        foreach (string path in model.RecentScripts)
        {
            bool exists = File.Exists(path);
            menu.Items.Add(new MenuItem
            {
                Header = Path.GetFileName(path) + (exists ? "" : "  (missing)"), IsEnabled = exists, ToolTip = path,
                Command = model.OpenRecentCommand, CommandParameter = path,
            });
        }
        Show(menu, (Button)sender);
    }

    static void Show(ContextMenu menu, Button target) { menu.PlacementTarget = target; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true; }
}

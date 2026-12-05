using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace CharacterStudio.App;

/// <summary>The Package workspace's commands in the main toolbar row: document, add, remove, validate, build and the preview language.</summary>
public partial class PackageToolbarView : UserControl
{
    public PackageToolbarView() => InitializeComponent();

    PackageWorkspaceViewModel? Model => DataContext as PackageWorkspaceViewModel;

    void OpenMenuClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { } model) return;
        var menu = new ContextMenu { Name = "OpenPackageMenu" };
        menu.Items.Add(new MenuItem { Header = "_Open Package…", InputGestureText = "Ctrl+O", Command = model.OpenCommand });
        menu.Items.Add(new MenuItem { Header = "_Close Package", Command = model.CloseCommand });
        menu.Items.Add(new Separator());
        if (model.RecentPackages.Count == 0) menu.Items.Add(new MenuItem { Header = "No recent packages", IsEnabled = false });
        foreach (string path in model.RecentPackages)
        {
            bool exists = File.Exists(path);
            menu.Items.Add(new MenuItem { Header = Path.GetFileName(path) + (exists ? "" : "  (missing)"), IsEnabled = exists, ToolTip = path, Command = model.OpenRecentCommand, CommandParameter = path });
        }
        Show(menu, (Button)sender);
    }

    void AddMenuClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { } model) return;
        var menu = new ContextMenu { Name = "AddPackageMenu" };
        menu.Items.Add(new MenuItem { Header = "Character from _ACS file…", Command = model.AddCharacterFileCommand });
        menu.Items.Add(new MenuItem { Header = "Character from the _Character workspace", Command = model.AddCharacterFromWorkspaceCommand,
            ToolTip = "An ACS snapshot of the character open in the Character workspace (an editable project is compiled; nothing is saved there)" });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "_New script", Command = model.NewScriptCommand });
        menu.Items.Add(new MenuItem { Header = "_Script file…", Command = model.AddScriptFileCommand });
        menu.Items.Add(new MenuItem { Header = "Script from the Script _workspace", Command = model.AddScriptFromWorkspaceCommand,
            ToolTip = "A copy of the active standalone script of the Script workspace" });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "_Resource files…", Command = model.AddResourceFileCommand, ToolTip = "PNG, JPEG, WAV, MP3, text, Markdown or JSON (added unchanged)" });
        menu.Items.Add(new MenuItem { Header = "New _text resource", Command = model.NewTextResourceCommand });
        menu.Items.Add(new MenuItem { Header = "Language _variant of the selection", Command = model.AddVariantCommand });
        Show(menu, (Button)sender);
    }

    void ValidateMenuClick(object sender, RoutedEventArgs e)
    {
        if (Model is not { } model) return;
        var menu = new ContextMenu { Name = "ValidatePackageMenu" };
        menu.Items.Add(new MenuItem { Header = "_Structure (archive and manifest)", Command = model.ValidateStructureCommand });
        menu.Items.Add(new MenuItem { Header = "_Content (+ entries, ACS headers, script parsing)", Command = model.ValidateContentCommand });
        menu.Items.Add(new MenuItem { Header = "_Deep (+ characters, script validation, references)", InputGestureText = "F7", Command = model.ValidateDeepCommand });
        Show(menu, (Button)sender);
    }

    static void Show(ContextMenu menu, Button target) { menu.PlacementTarget = target; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true; }
}

using System.Windows;
using System.Windows.Controls;

namespace CharacterStudio.App;

/// <summary>Read-only view of an ACS 1.5 loading or import report (selectable text, Copy, Close).</summary>
public sealed class LegacyReportWindow : Window
{
    public LegacyReportWindow(string title, string text)
    {
        Title = title; Width = 760; Height = 560; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        // The shared theme, like every dialog: window background, text color and fonts.
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/CharacterStudio.App;component/Shared/Styles/WorkspaceStyles.xaml", UriKind.Relative) });
        SetResourceReference(BackgroundProperty, "WindowBackgroundBrush"); SetResourceReference(ForegroundProperty, "TextPrimaryBrush");
        SetResourceReference(FontFamilyProperty, "UiFontFamily"); FontSize = 12;
        var box = new TextBox { Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            FontSize = 12, BorderThickness = new Thickness(0), Padding = new Thickness(6) };
        box.SetResourceReference(FontFamilyProperty, "CodeFontFamily");
        System.Windows.Automation.AutomationProperties.SetName(box, "Report text");
        var copy = new Button { Content = "Copy", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 8, 0) };
        copy.Click += (_, _) => Clipboard.SetText(text);
        var close = new Button { Content = "Close", Padding = new Thickness(12, 3, 12, 3), IsCancel = true, IsDefault = true };
        close.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8) };
        buttons.Children.Add(copy); buttons.Children.Add(close);
        var root = new DockPanel(); DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons); root.Children.Add(box);
        Content = root;
    }
}

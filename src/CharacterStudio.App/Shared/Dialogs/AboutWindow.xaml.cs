using System.Windows;

namespace CharacterStudio.App;

/// <summary>About: the application, CharacterRuntime SDK and .NET versions actually loaded.</summary>
public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        VersionText.Text = $"Version {AppInfo.ApplicationVersion}";
        RuntimeList.ItemsSource = AppInfo.RuntimeVersions.Select(r => new { r.Package, r.Version }).ToArray();
        DotNetText.Text = AppInfo.DotNetVersion;
    }

    void OkClick(object sender, RoutedEventArgs e) => Close();
}

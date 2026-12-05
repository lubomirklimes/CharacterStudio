using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using Xunit;

namespace CharacterStudio.App.Tests;

/// <summary>The application is a Start window and three independent editor windows coordinated by a small shell, with one runtime path.</summary>
public sealed class ShellArchitectureTests
{
    static string Source([CallerFilePath] string path = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", "..", "..", "src", "CharacterStudio.App"));
    static readonly Assembly App = typeof(AppShell).Assembly;

    [Fact]
    public void TheApplicationHasAStartWindowAndThreeIndependentEditorWindows()
    {
        var windows = App.GetTypes().Where(t => typeof(Window).IsAssignableFrom(t) && t.IsPublic).Select(t => t.Name).ToArray();
        Assert.Contains("StartWindow", windows);
        Assert.Contains("CharacterEditorWindow", windows);
        Assert.Contains("ScriptEditorWindow", windows);
        Assert.Contains("PackageEditorWindow", windows);
        Assert.DoesNotContain(App.GetTypes(), t => t.Name is "MainWindow" or "MainWindowViewModel" or "MainViewModel");
        foreach (var editor in new[] { typeof(CharacterEditorWindow), typeof(ScriptEditorWindow), typeof(PackageEditorWindow) })
        {
            Assert.Equal(typeof(Window), editor.BaseType);                                              // no shared window base hosting modes
            foreach (var other in new[] { typeof(CharacterEditorWindow), typeof(ScriptEditorWindow), typeof(PackageEditorWindow) }.Where(o => o != editor))
                Assert.DoesNotContain(editor.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public), f => f.FieldType == other);
        }
    }

    [Fact]
    public void NoWindowSwitchesEditorEnvironments()
    {
        foreach (string xaml in Directory.GetFiles(Source(), "*.xaml", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
        {
            string text = File.ReadAllText(xaml);
            Assert.DoesNotMatch(new Regex("WorkspaceToggle|ScriptWorkspaceHost|PackageWorkspaceHost|GroupName=\"Workspace\""), text);
        }
        Assert.DoesNotContain(typeof(ScriptSettings).GetProperties(), p => p.Name == "Workspace");
    }

    [Fact]
    public void SharedServicesHoldNoEditorPresentationState()
    {
        // The shell knows windows and application stores; editor state (view models, documents, selections) belongs to each window.
        var editorState = new[] { typeof(CharacterEditorViewModel), typeof(ScriptWorkspaceViewModel), typeof(PackageWorkspaceViewModel), typeof(StartViewModel),
            typeof(ScriptDocument), typeof(PackageDocument), typeof(System.Windows.Controls.UserControl) };
        static IEnumerable<Type> Parts(Type t) => t.IsGenericType ? t.GetGenericArguments().SelectMany(Parts).Prepend(t) : t.IsArray ? Parts(t.GetElementType()!).Prepend(t) : [t];
        foreach (var service in new[] { typeof(AppShell), typeof(RecentDocumentsStore), typeof(AppSettingsStore), typeof(ShellDialogs) })
            foreach (var field in service.GetFields(BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                Assert.DoesNotContain(Parts(field.FieldType), t => editorState.Any(e => e.IsAssignableFrom(t)));
    }

    [Fact]
    public void ScriptsAndPackagesHaveOneRuntimeAndBuildPath()
    {
        string[] sources = Directory.GetFiles(Source(), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")).ToArray();
        int Count(string pattern) => sources.Sum(f => Regex.Matches(File.ReadAllText(f), pattern).Count);
        Assert.Equal(1, Count(@"new ScriptDebugSession\("));                                            // one debugger per Script editor
        Assert.Equal(1, Count(@"new ScriptStage\("));                                                   // one stage (and runtime clock) per Script editor
        Assert.Equal(1, Count(@"new ManualClock\("));
        Assert.Equal(0, Count(@"new ZipArchive\("));                                                    // packages are built only by CharacterStudio.Core.Packaging
        Assert.Equal(1, Count(@"new ScriptWorkspaceViewModel\("));                                     // created by the shell only
        Assert.Equal(1, Count(@"new PackageWorkspaceViewModel\("));
    }
}

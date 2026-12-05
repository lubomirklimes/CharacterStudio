using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using Xunit;

namespace CharacterStudio.Tests;

/// <summary>
/// Editor architecture rules, checked from the project files, the compiled assemblies and the sources:
/// CharacterStudio.Imaging → CharacterRuntime.Acs; CharacterStudio.Core → CharacterRuntime.Acs, CharacterRuntime.Core, CharacterRuntime.Pack,
/// CharacterRuntime.Script, CharacterRuntime.ScriptPack, CharacterStudio.Imaging; CharacterStudio.App → CharacterStudio.Core, CharacterRuntime.Wpf,
/// CharacterRuntime.Script, CharacterRuntime.ScriptPack; CharacterStudio.Cli → CharacterRuntime.Acs, CharacterRuntime.Core,
/// CharacterRuntime.Pack, CharacterRuntime.Script, CharacterRuntime.ScriptPack, CharacterStudio.Core, CharacterStudio.Imaging. The runtime is consumed only as the published CharacterRuntime NuGet packages (one shared
/// version), never as source or project references; no cycles; no other production packages; no stale projects or namespaces.
/// </summary>
public sealed class ArchitectureTests
{
    static string Root([CallerFilePath] string path = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", ".."));
    static readonly string[] Production = ["CharacterStudio.Imaging", "CharacterStudio.Core", "CharacterStudio.App", "CharacterStudio.Cli"];
    /// <summary>The published runtime packages the editor may reference.</summary>
    static readonly string[] RuntimePackages = ["CharacterRuntime.Acs", "CharacterRuntime.Core", "CharacterRuntime.Wpf", "CharacterRuntime.Script", "CharacterRuntime.Pack", "CharacterRuntime.ScriptPack"];
    /// <summary>The only other package of a production project: the App's CharacterScript source editor.</summary>
    static readonly string[] EditorComponentPackages = ["AvalonEdit"];
    static string ProjectFile(string project) => Path.Combine(Root(), "src", project, project + ".csproj");
    static IEnumerable<string> ProjectFiles() => Production.Select(ProjectFile).Concat(Directory.GetFiles(Path.Combine(Root(), "tests"), "*.csproj", SearchOption.AllDirectories));

    /// <summary>Direct dependencies of an editor project: referenced projects and CharacterRuntime packages, by name.</summary>
    static string[] Dependencies(string project)
    {
        var xml = XDocument.Load(ProjectFile(project));
        return xml.Descendants("ProjectReference").Select(r => Path.GetFileNameWithoutExtension(r.Attribute("Include")!.Value.Replace('\\', '/')))
            .Concat(xml.Descendants("PackageReference").Select(p => p.Attribute("Include")!.Value).Where(p => p.StartsWith("CharacterRuntime.", StringComparison.Ordinal)))
            .Order().ToArray();
    }

    [Fact]
    public void ProductionProjectsAreExactlyTheTargetStructure()
    {
        string[] editor = Directory.GetFiles(Path.Combine(Root(), "src"), "*.csproj", SearchOption.AllDirectories).Select(Path.GetFileNameWithoutExtension).ToArray()!;
        Assert.Equal(Production.Order(), editor.Order());
        string solution = File.ReadAllText(Path.Combine(Root(), "CharacterStudio.slnx"));
        foreach (string project in Production) Assert.Contains($"\"src/{project}/{project}.csproj\"", solution);
        foreach (string test in new[] { "CharacterStudio.Tests", "CharacterStudio.App.Tests" }) Assert.Contains($"\"tests/{test}/{test}.csproj\"", solution);
        Assert.DoesNotContain("AgentStudio", solution);
        Assert.DoesNotContain("AgentRuntime", solution);
        Assert.DoesNotContain("CharacterRuntime", solution);
        Assert.DoesNotContain("..", solution);
    }

    [Fact]
    public void ProjectReferencesFollowTheDependencyRules()
    {
        Assert.Equal(["CharacterRuntime.Acs"], Dependencies("CharacterStudio.Imaging"));
        Assert.Equal(["CharacterRuntime.Acs", "CharacterRuntime.Core", "CharacterRuntime.Pack", "CharacterRuntime.Script", "CharacterRuntime.ScriptPack", "CharacterStudio.Imaging"], Dependencies("CharacterStudio.Core"));
        Assert.Equal(["CharacterRuntime.Script", "CharacterRuntime.ScriptPack", "CharacterRuntime.Wpf", "CharacterStudio.Core"], Dependencies("CharacterStudio.App"));
        Assert.Equal(["CharacterRuntime.Acs", "CharacterRuntime.Core", "CharacterRuntime.Pack", "CharacterRuntime.Script", "CharacterRuntime.ScriptPack", "CharacterStudio.Core", "CharacterStudio.Imaging"], Dependencies("CharacterStudio.Cli"));
        var graph = Production.ToDictionary(p => p, p => Dependencies(p).Where(d => d.StartsWith("CharacterStudio.")).ToArray());
        IEnumerable<string> Closure(string p) => graph[p].Concat(graph[p].SelectMany(Closure)).Distinct();
        foreach (string p in Production) Assert.DoesNotContain(p, Closure(p));
    }

    [Fact]
    public void RuntimeIsReferencedOnlyAsPublishedPackages()
    {
        string props = File.ReadAllText(Path.Combine(Root(), "Directory.Build.props"));
        Assert.Matches(@"<CharacterRuntimeVersion>\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?</CharacterRuntimeVersion>", props);
        foreach (string csproj in ProjectFiles())
        {
            var xml = XDocument.Load(csproj); string text = File.ReadAllText(csproj);
            foreach (var reference in xml.Descendants("ProjectReference"))
            {
                string include = reference.Attribute("Include")!.Value.Replace('\\', '/');
                Assert.False(Path.IsPathRooted(include), $"{csproj}: {include}");
                // Project references stay inside this repository.
                Assert.StartsWith(Root(), Path.GetFullPath(Path.Combine(Path.GetDirectoryName(csproj)!, include)));
                Assert.False(Path.GetFileNameWithoutExtension(include).StartsWith("CharacterRuntime", StringComparison.OrdinalIgnoreCase), $"{csproj}: {include}");
            }
            foreach (var package in xml.Descendants("PackageReference").Where(p => p.Attribute("Include")!.Value.StartsWith("CharacterRuntime", StringComparison.OrdinalIgnoreCase)))
            {
                Assert.Contains(package.Attribute("Include")!.Value, RuntimePackages);
                Assert.Equal("$(CharacterRuntimeVersion)", package.Attribute("Version")?.Value);
            }
            Assert.DoesNotContain(xml.Descendants("Reference"), r => r.Attribute("Include")!.Value.Contains("CharacterRuntime", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(xml.Descendants("Compile"), c => c.Attribute("Include")!.Value.Contains("CharacterRuntime", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain("CharacterRuntime.Blazor", text);
            Assert.DoesNotContain(@"C:\Agent", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("C:/Agent", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void EditorProjectsReferenceOnlyRuntimePackagesAndOnlyTheAppIsWpf()
    {
        foreach (string project in Production)
        {
            string text = File.ReadAllText(ProjectFile(project));
            bool windows = project == "CharacterStudio.App";
            Assert.All(XDocument.Parse(text).Descendants("PackageReference"), p => Assert.Contains(p.Attribute("Include")!.Value,
                windows ? RuntimePackages.Concat(EditorComponentPackages) : RuntimePackages.Except(["CharacterRuntime.Wpf"])));
            Assert.DoesNotContain("COMReference", text);
            Assert.Equal(windows, text.Contains("<UseWPF>true</UseWPF>"));
            Assert.Equal(windows, text.Contains("net10.0-windows"));
            Assert.Equal(windows, text.Contains("CharacterRuntime.Wpf"));
        }
    }

    [Fact]
    public void CompiledAssembliesFollowTheDependencyRules()
    {
        static string[] Refs(Assembly a) => a.GetReferencedAssemblies().Select(r => r.Name!).ToArray();
        // Besides the framework, each assembly references exactly its declared libraries; the portable ones never reference WPF.
        static string[] Libraries(Assembly a) => Refs(a).Where(r => r.StartsWith("CharacterRuntime.") || r.StartsWith("CharacterStudio.") || r.StartsWith("AgentStudio.") || r.StartsWith("AgentRuntime.")).Order().ToArray();
        static bool Wpf(string r) => r.StartsWith("Presentation") || r == "WindowsBase" || r.StartsWith("System.Windows") || r.StartsWith("System.Drawing");
        var imaging = typeof(CharacterStudio.Imaging.ProtectedLocations).Assembly; var editor = typeof(CharacterStudio.Core.ProjectDocument).Assembly;
        var acs = typeof(AcsDocument).Assembly; var core = typeof(Agent<>).Assembly;
        Assert.Equal(["CharacterRuntime.Acs"], Libraries(imaging));
        Assert.Equal(["CharacterRuntime.Acs", "CharacterRuntime.Core", "CharacterRuntime.Pack", "CharacterRuntime.Script", "CharacterRuntime.ScriptPack", "CharacterStudio.Imaging"], Libraries(editor));
        Assert.Empty(Libraries(acs));
        Assert.Equal(["CharacterRuntime.Acs"], Libraries(core));
        foreach (var assembly in new[] { imaging, editor, acs, core }) Assert.DoesNotContain(Refs(assembly), Wpf);
    }

    static IEnumerable<string> Sources(params string[] folders) => folders.SelectMany(f => Directory.GetFiles(Path.Combine(Root(), f), "*.cs", SearchOption.AllDirectories))
        .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    [Fact]
    public void NoStaleProjectsOrNamespacesRemain()
    {
        var stale = new Regex(@"\b(namespace|using)\s+(static\s+)?(AgentStudio|AgentRuntime|AgentPlayer)\b|\b(AgentStudio|AgentRuntime)\.(Acs|Core|App|Cli|Imaging|Wpf|Conformance|Tests)\b");
        foreach (string file in Sources("src", "tests").Concat(Directory.GetFiles(Root(), "*.xaml", SearchOption.AllDirectories))
            .Concat(Directory.GetFiles(Root(), "*.csproj", SearchOption.AllDirectories)))
            if (Path.GetFileName(file) != "ArchitectureTests.cs") Assert.False(stale.IsMatch(File.ReadAllText(file)), file);
        // Namespaces follow assemblies: every file of a production project declares its project's namespace (or a child of it).
        foreach (string project in Production.Where(p => p != "CharacterStudio.Cli"))
            foreach (string file in Sources(Path.Combine("src", project)))
            {
                var ns = Regex.Match(File.ReadAllText(file), @"^namespace ([A-Za-z0-9_.]+)", RegexOptions.Multiline);
                if (ns.Success) Assert.True(ns.Groups[1].Value == project || ns.Groups[1].Value.StartsWith(project + "."), $"{file}: {ns.Groups[1].Value}");
            }
    }

    [Fact]
    public void EditorUsesTheRuntimeParserAndHost()
    {
        // The ACS 2 signature is parsed only by the runtime's AcsReader; the editor's compiler only writes it.
        var signatureCheck = new Regex(@"[!=]=\s*0xabcdabc3", RegexOptions.IgnoreCase);
        Assert.DoesNotContain(Sources("src"), f => signatureCheck.IsMatch(File.ReadAllText(f)));
        // The editor never builds or pumps its own request scheduler: it goes through Agent.
        foreach (string file in Sources("src/CharacterStudio.App"))
        {
            string text = File.ReadAllText(file);
            Assert.False(text.Contains("AcsScheduler.Create(") || text.Contains("new AnimationScheduler(") || text.Contains(".DrainEvents()"), file);
        }
    }
}

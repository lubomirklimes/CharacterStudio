using System.Diagnostics;
using System.Reflection;

namespace CharacterStudio.App;

/// <summary>Version information shown in About, and the published documentation the application links to.</summary>
public static class AppInfo
{
    public sealed record DocumentationLink(string Title, string Url);

    /// <summary>Public documentation of the formats and SDK CharacterStudio works with.</summary>
    public static IReadOnlyList<DocumentationLink> Documentation { get; } =
    [
        new("CharacterRuntime.NET SDK", "https://github.com/lubomirklimes/CharacterRuntime.NET"),
        new("CharacterScript specification", "https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterScript.md"),
        new("CharacterPack specification", "https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/CharacterPack.md"),
        new("ACS format specification", "https://github.com/lubomirklimes/CharacterRuntime.Conformance/blob/main/specifications/ACS.md"),
    ];

    /// <summary>The application's version (informational version without build metadata).</summary>
    public static string ApplicationVersion => Version(typeof(AppInfo).Assembly);

    /// <summary>The CharacterRuntime SDK packages the application runs on, with their versions.</summary>
    public static IReadOnlyList<(string Package, string Version)> RuntimeVersions =>
    [
        ("CharacterRuntime.Core", Version(typeof(CharacterRuntime.Core.ICharacterSource).Assembly)),
        ("CharacterRuntime.Acs", Version(typeof(CharacterRuntime.Acs.AcsDocument).Assembly)),
        ("CharacterRuntime.Wpf", Version(typeof(CharacterRuntime.Wpf.AgentStage).Assembly)),
        ("CharacterRuntime.Script", Version(typeof(CharacterRuntime.Script.ScriptHost).Assembly)),
        ("CharacterRuntime.Pack", Version(typeof(CharacterRuntime.Pack.CharacterPack).Assembly)),
        ("CharacterRuntime.ScriptPack", Version(typeof(CharacterRuntime.ScriptPack.PackScripts).Assembly)),
    ];

    /// <summary>The .NET runtime the application runs on.</summary>
    public static string DotNetVersion => System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription;

    static string Version(Assembly assembly)
    {
        string? version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? assembly.GetName().Version?.ToString();
        if (version is null) return "unknown";
        int metadata = version.IndexOf('+');
        return metadata >= 0 ? version[..metadata] : version;
    }

    /// <summary>Opens a documentation link in the default browser.</summary>
    public static void Open(string url)
    {
        if (!Documentation.Any(d => d.Url == url)) throw new ArgumentException("Not a documentation link.", nameof(url));
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
    }
}

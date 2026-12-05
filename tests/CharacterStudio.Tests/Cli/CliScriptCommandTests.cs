using System.Text.Json;
using Xunit;

namespace CharacterStudio.Tests;

/// <summary>script-validate and script-inspect through the real CLI process: standalone and packaged scripts, package-aware references,
/// interface descriptions, diagnostics with locations, the semantic model's declarations and static versus dynamic references.</summary>
public sealed class CliScriptCommandTests : IDisposable
{
    readonly string temp = Path.Combine(Path.GetTempPath(), "cs cli skripty ü " + Guid.NewGuid().ToString("N")[..8]);
    public CliScriptCommandTests() => Directory.CreateDirectory(temp);
    public void Dispose() { try { Directory.Delete(temp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    string P(params string[] parts) => Path.Combine([temp, .. parts]);
    static CliProcess.Result Run(params string[] args) => CliProcess.Run(args);

    const string RichScript = """
        Version 1.0
        ' Rich script
        Const Greeting As String = "Hello"
        Const Count As Long = 3
        Type Point
            X As Long
            Tags(1 To 3) As String
        End Type
        Dim P As Character
        Dim Names(0 To 2) As String
        Dim WithEvents Q As Character
        Dim Bag As Basket
        Event Done(ByVal Code As Long)

        Public Sub Main(Optional ByVal Times As Long = 2)
            Dim who As String
            Set P = LoadCharacter("panda")
            Set Q = HostCharacter("guide")
            Set Bag = HostObject("bag")
            Names(0) = LoadResString("greeting")
            who = "o" & "wl"
            Set P = LoadCharacter(who)
            Parallel
            Branch
                P.Play "Wave"
            Branch
                Q.Play "Hoot"
            End Parallel
            Bag.Add Names(0)
            RaiseEvent Done(Twice(Times))
        End Sub

        Private Function Twice(ByVal V As Long) As Long
            Twice = V * 2
        End Function

        Sub Q_Click()
        End Sub
        """;

    const string Basket = """{"interface":"Basket","members":[{"name":"Add","kind":"sub","parameters":[{"name":"Item","type":"String"}]}],"events":[]}""";

    string Write(string name, string text) { string path = P(name); File.WriteAllText(path, text.ReplaceLineEndings("\r\n")); return path; }

    string Package()
    {
        string source = P("zdroj balíčku");
        CliPackageFixture.Write(source);
        var r = Run("pack-create", source, "--out", P("balíček s mezerou.charpack"));
        Assert.True(r.ExitCode == 0, r.ToString());
        return P("balíček s mezerou.charpack");
    }

    [Fact]
    public void ValidateReportsValidAndInvalidStandaloneScriptsWithLocations()
    {
        string ok = Write("dobrý skript.charscript", PackageTestKit.MainScript);
        var r = Run("script-validate", ok, "--json");
        Assert.True(r.ExitCode == 0, r.ToString());
        Assert.True(r.Json.GetProperty("valid").GetBoolean());
        Assert.False(r.Json.GetProperty("packageAware").GetBoolean());
        Assert.Equal("file", r.Json.GetProperty("source").GetProperty("kind").GetString());
        Assert.Contains(": valid", Run("script-validate", ok).Stdout);

        string bad = Write("chybný.charscript", "Version 1.0\r\n\r\nPublic Sub Main()\r\n    Dim x As Long\r\n    x = \"text\" +\r\nEnd Sub\r\n");
        var b = Run("script-validate", bad, "--json");
        Assert.True(b.ExitCode == 2, b.ToString());
        var d = b.Json.GetProperty("diagnostics")[0];
        Assert.Equal("error", d.GetProperty("severity").GetString());
        Assert.Equal("parse", d.GetProperty("category").GetString());
        Assert.Equal(5, d.GetProperty("line").GetInt32());
        Assert.True(d.GetProperty("column").GetInt32() > 0);
        var text = Run("script-validate", bad);
        Assert.Equal(2, text.ExitCode);
        Assert.Contains($"{bad}:5:", text.Stdout);
    }

    [Fact]
    public void ValidateWithAPackageChecksCharactersResourcesAndAnimationNames()
    {
        string package = Package();
        string good = Write("dialog.charscript", PackageTestKit.DialogueScript("standalone"));
        var r = Run("script-validate", good, "--package", package, "--json");
        Assert.True(r.ExitCode == 0, r.ToString());
        Assert.True(r.Json.GetProperty("packageAware").GetBoolean());
        // without the package the same script is valid too (references are not resolved)
        Assert.Equal(0, Run("script-validate", good).ExitCode);

        string missing = Write("chybí.charscript", PackageTestKit.MissingCharacterScript);
        Assert.Equal(0, Run("script-validate", missing).ExitCode);
        var m = Run("script-validate", missing, "--package", package, "--json");
        Assert.True(m.ExitCode == 2, m.ToString());
        var d = m.Json.GetProperty("diagnostics").EnumerateArray().Single(x => x.GetProperty("severity").GetString() == "error");
        Assert.Equal(6, d.GetProperty("line").GetInt32());
        Assert.Equal("resolve", d.GetProperty("category").GetString());

        string animation = Write("animace.charscript", PackageTestKit.MainScript.Replace("\"Wave\"", "\"Moonwalk\""));
        var a = Run("script-validate", animation, "--package", package, "--json");
        Assert.True(a.ExitCode == 2, a.ToString());
        Assert.Contains(a.Json.GetProperty("diagnostics").EnumerateArray(), x => x.GetProperty("line").GetInt32() == 8 && x.GetProperty("severity").GetString() == "error");
    }

    [Fact]
    public void PackagedScriptsAreSelectedByIdAndLanguage()
    {
        string package = Package();
        var byDefault = Run("script-validate", package, "--json");                     // defaultScript "dialogue", variant chosen by the SDK
        Assert.True(byDefault.ExitCode == 0, byDefault.ToString());
        var source = byDefault.Json.GetProperty("source");
        Assert.Equal("package", source.GetProperty("kind").GetString());
        Assert.Equal("dialogue", source.GetProperty("script").GetString());
        Assert.Equal("en", source.GetProperty("language").GetString());
        Assert.Equal("scripts/en/dialogue.charscript", source.GetProperty("entry").GetString());
        Assert.True(byDefault.Json.GetProperty("packageAware").GetBoolean());

        var cs = Run("script-inspect", package, "--script", "dialogue", "--language", "cs", "--json");
        Assert.True(cs.ExitCode == 0, cs.ToString());
        Assert.Equal("scripts/cs/dialogue.charscript", cs.Json.GetProperty("source").GetProperty("entry").GetString());
        var refs = cs.Json.GetProperty("references");
        Assert.All(refs.GetProperty("characters").EnumerateArray(), c => Assert.True(c.GetProperty("resolved").GetBoolean()));
        Assert.Equal(["panda", "owl"], refs.GetProperty("characters").EnumerateArray().Select(c => c.GetProperty("id").GetString()));
        Assert.Contains(refs.GetProperty("resources").EnumerateArray(), x => x.GetProperty("id").GetString() == "greeting" && x.GetProperty("function").GetString() == "LoadResString");
        Assert.Equal(["Main", "Second"], cs.Json.GetProperty("entryPoints").EnumerateArray().Select(e => e.GetProperty("name").GetString()));

        var host = Run("script-inspect", package, "--script", "host-greeting", "--json");
        Assert.Equal(["guide"], host.Json.GetProperty("host").GetProperty("characters").EnumerateArray().Select(e => e.GetString()));

        var unknown = Run("script-validate", package, "--script", "nope");
        Assert.True(unknown.ExitCode == 1, unknown.ToString());
        Assert.Equal("not-found", unknown.Error.GetProperty("error").GetString());
        Assert.Equal(64, Run("script-validate", package, "--package", package).ExitCode);
        Assert.Equal(64, Run("script-validate", Write("x.charscript", PackageTestKit.MainScript), "--script", "x").ExitCode);
    }

    /// <summary>--language is a preference resolved as CharacterPack §9 does: the tag or its shortened prefix, then the language-neutral
    /// variant, then the first package language; only an unknown script id is not-found.</summary>
    [Theory]
    [InlineData("intro", "cs", null, "scripts/intro.charscript")]                       // neutral-only script: step 2
    [InlineData("intro", "cs-CZ", null, "scripts/intro.charscript")]
    [InlineData("dialogue", "cs", "cs", "scripts/cs/dialogue.charscript")]               // step 1, exact
    [InlineData("dialogue", "CS", "cs", "scripts/cs/dialogue.charscript")]               // compared case-insensitively
    [InlineData("dialogue", "cs-CZ", "cs", "scripts/cs/dialogue.charscript")]            // step 1, cs-CZ → cs
    [InlineData("dialogue", "de", "en", "scripts/en/dialogue.charscript")]               // no de, no neutral: step 3, first package language
    public void LanguageIsAPreferenceResolvedLikeCharacterPackSection9(string script, string language, string? selected, string entry)
    {
        string package = Package();
        foreach (string command in new[] { "script-validate", "script-inspect" })
        {
            var r = Run(command, package, "--script", script, "--language", language, "--json");
            Assert.True(r.ExitCode == 0, r.ToString());
            Assert.True(r.Json.GetProperty("valid").GetBoolean(), r.ToString());
            var source = r.Json.GetProperty("source");
            Assert.Equal(script, source.GetProperty("script").GetString());
            Assert.Equal(selected, source.GetProperty("language").GetString());
            Assert.Equal(entry, source.GetProperty("entry").GetString());
        }
        var text = Run("script-validate", package, "--script", script, "--language", language);
        Assert.True(text.ExitCode == 0, text.ToString());
        Assert.Contains($"!{entry}: valid", text.Stdout);
    }

    [Fact]
    public void AnUnknownScriptIdWithALanguageIsNotFound()
    {
        string package = Package();
        foreach (string command in new[] { "script-validate", "script-inspect" })
        {
            var r = Run(command, package, "--script", "nope", "--language", "cs", "--json");
            Assert.True(r.ExitCode == 1, r.ToString());
            Assert.Equal("not-found", r.Error.GetProperty("error").GetString());
            Assert.Contains("no script \"nope\"", r.Error.GetProperty("message").GetString());
        }
    }

    [Fact]
    public void InspectListsDeclarationsSignaturesHostBindingsAndDynamicReferences()
    {
        string script = Write("bohatý.charscript", RichScript);
        string basket = Write("košík.json", Basket);
        var r = Run("script-inspect", script, "--interface", basket, "--json");
        Assert.True(r.ExitCode == 0, r.ToString());          // inspection succeeds although the script has an error (the dynamic name)
        var j = r.Json;
        Assert.Equal("1.0", j.GetProperty("version").GetProperty("declared").GetString());
        Assert.True(j.GetProperty("complete").GetBoolean());
        Assert.False(j.GetProperty("valid").GetBoolean());

        var main = j.GetProperty("entryPoints").EnumerateArray().Single();
        Assert.Equal("Main", main.GetProperty("name").GetString());
        var times = main.GetProperty("parameters")[0];
        Assert.Equal("Long", times.GetProperty("type").GetString());
        Assert.True(times.GetProperty("optional").GetBoolean());
        Assert.Equal(2, times.GetProperty("default").GetInt32());

        var procedures = j.GetProperty("procedures").EnumerateArray().ToDictionary(p => p.GetProperty("name").GetString()!);
        Assert.Equal("function", procedures["Twice"].GetProperty("kind").GetString());
        Assert.Equal("Long", procedures["Twice"].GetProperty("returnType").GetString());
        Assert.Equal("Function Twice(ByVal V As Long) As Long", procedures["Twice"].GetProperty("signature").GetString());
        Assert.Equal("Private", procedures["Twice"].GetProperty("access").GetString());
        Assert.Equal("Q.Click", procedures["Q_Click"].GetProperty("handler").GetString());
        Assert.True(procedures["Main"].GetProperty("isEntry").GetBoolean());
        Assert.Equal(15, procedures["Main"].GetProperty("location").GetProperty("line").GetInt32());

        var variables = j.GetProperty("variables").EnumerateArray().ToDictionary(v => v.GetProperty("name").GetString()!);
        Assert.True(variables["Names"].GetProperty("isArray").GetBoolean());
        Assert.Equal(2, variables["Names"].GetProperty("bounds")[0].GetProperty("upper").GetInt32());
        Assert.True(variables["Q"].GetProperty("withEvents").GetBoolean());
        Assert.Equal("Basket", variables["Bag"].GetProperty("type").GetString());

        var constants = j.GetProperty("constants").EnumerateArray().ToDictionary(c => c.GetProperty("name").GetString()!);
        Assert.Equal("Hello", constants["Greeting"].GetProperty("value").GetString());
        Assert.Equal(3, constants["Count"].GetProperty("value").GetInt32());

        var point = j.GetProperty("types").EnumerateArray().Single();
        Assert.Equal("Point", point.GetProperty("name").GetString());
        Assert.Equal(["X", "Tags"], point.GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("name").GetString()));
        Assert.True(point.GetProperty("fields")[1].GetProperty("isArray").GetBoolean());

        Assert.Equal("Done", j.GetProperty("events")[0].GetProperty("name").GetString());
        Assert.Equal(["guide"], j.GetProperty("host").GetProperty("characters").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal("Basket", j.GetProperty("host").GetProperty("objects")[0].GetProperty("interface").GetString());

        var refs = j.GetProperty("references");
        Assert.Equal(["panda"], refs.GetProperty("characters").EnumerateArray().Select(c => c.GetProperty("id").GetString()));
        Assert.Equal(JsonValueKind.Null, refs.GetProperty("characters")[0].GetProperty("resolved").ValueKind);   // no package: not resolved
        var dynamic = refs.GetProperty("dynamic").EnumerateArray().Single();
        Assert.Equal(22, dynamic.GetProperty("line").GetInt32());
        // the described interface: Bag.Add is checked, so there is no unchecked-member warning
        Assert.DoesNotContain(j.GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("code").GetString() == "unchecked-member");
        Assert.Contains("unchecked-member", Run("script-inspect", script).Stdout);

        // an invalid interface description is reported as a diagnostic
        string broken = Write("rozbitý.json", """{"interface":"Basket","members":[{"name":"Add","kind":"method"}]}""");
        var v = Run("script-validate", script, "--interface", broken, "--json");
        Assert.Equal(2, v.ExitCode);
        Assert.Contains(v.Json.GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("code").GetString() == "interface-invalid");
    }

    [Fact]
    public void InspectOfAScriptThatDoesNotParseIsIncompleteButSucceeds()
    {
        string bad = Write("neúplný.charscript", "Version 1.0\r\nDim A As Long\r\nPublic Sub Main(\r\n");
        var r = Run("script-inspect", bad, "--json");
        Assert.True(r.ExitCode == 0, r.ToString());
        Assert.False(r.Json.GetProperty("complete").GetBoolean());
        Assert.False(r.Json.GetProperty("valid").GetBoolean());
        Assert.NotEqual(0, r.Json.GetProperty("diagnostics").GetArrayLength());
    }
}

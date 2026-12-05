using System.Text.Json.Nodes;

namespace CharacterStudio.Tests;

/// <summary>
/// A small synthetic package source written at test time (no binary fixtures in the repository): a <c>characterpack.json</c> and its
/// files — two original ACS characters, a dialogue script in English and Czech variants using both characters, localized strings, WAV and
/// MP3 speech and <c>Parallel</c>, a second script, a script that needs a host character, a PNG preview and localized text resources.
/// The manifest omits sizes and hashes (always computed) and some derived members (script entries, host characters,
/// <c>requires</c>, an MP3 duration).
/// </summary>
internal static class CliPackageFixture
{
    public const string HostScriptText = "Version 1.0\r\n\r\nDim G As Character\r\n\r\nPublic Sub Greet()\r\n    Set G = HostCharacter(\"guide\")\r\n    G.Show\r\nEnd Sub\r\n";

    public static readonly string[] Files =
    [
        "characterpack.json", "characters/panda.acs", "characters/owl.acs", "scripts/en/dialogue.charscript", "scripts/cs/dialogue.charscript",
        "scripts/intro.charscript", "scripts/host.charscript", "images/preview.png", "audio/chime.wav", "audio/hello.mp3",
        "docs/greeting.txt", "docs/cs/greeting.txt", "docs/de-ch/greeting.txt",
    ];

    /// <summary>Writes the source into <paramref name="folder"/> (created) and returns the manifest path.</summary>
    public static string Write(string folder, Action<JsonObject>? edit = null)
    {
        void Put(string path, byte[] bytes)
        {
            string file = Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllBytes(file, bytes);
        }
        Put("characters/panda.acs", PackageTestKit.PandaAcs());
        Put("characters/owl.acs", PackageTestKit.OwlAcs());
        Put("scripts/en/dialogue.charscript", PackageTestKit.Utf8(PackageTestKit.DialogueScript("English")));
        Put("scripts/cs/dialogue.charscript", PackageTestKit.Utf8(PackageTestKit.DialogueScript("Čeština")));
        Put("scripts/intro.charscript", PackageTestKit.Utf8(PackageTestKit.MainScript));
        Put("scripts/host.charscript", PackageTestKit.Utf8(HostScriptText));
        Put("images/preview.png", PackageTestKit.Png());
        Put("audio/chime.wav", PackageTestKit.Wav());
        Put("audio/hello.mp3", PackageTestKit.Mp3());
        Put("docs/greeting.txt", PackageTestKit.Utf8("Hello"));
        Put("docs/cs/greeting.txt", PackageTestKit.Utf8("Ahoj"));
        Put("docs/de-ch/greeting.txt", PackageTestKit.Utf8("Grüezi"));

        var manifest = new JsonObject
        {
            ["characterpack"] = "1.0",
            ["id"] = "org.example.cli-test",
            ["version"] = "1.2.3",
            ["name"] = new JsonObject { ["en"] = "CLI test", ["cs"] = "Test CLI" },
            ["languages"] = new JsonArray("en", "cs", "de-CH"),
            ["preview"] = "preview",
            ["defaultCharacter"] = "panda",
            ["defaultScript"] = "dialogue",
            ["characters"] = new JsonArray(
                new JsonObject { ["id"] = "panda", ["path"] = "characters/panda.acs", ["name"] = "Panda", ["guid"] = PackageTestKit.GuidText(PackageTestKit.PandaGuid) },
                new JsonObject { ["id"] = "owl", ["path"] = "characters/owl.acs", ["name"] = new JsonObject { ["en"] = "Owl", ["cs"] = "Sova" } }),
            ["scripts"] = new JsonArray(
                new JsonObject { ["id"] = "dialogue", ["language"] = "en", ["path"] = "scripts/en/dialogue.charscript", ["entries"] = new JsonArray("Main", "Second"), ["title"] = "Dialogue" },
                new JsonObject { ["id"] = "dialogue", ["language"] = "cs", ["path"] = "scripts/cs/dialogue.charscript", ["title"] = "Dialog" },
                new JsonObject { ["id"] = "intro", ["path"] = "scripts/intro.charscript" },
                new JsonObject { ["id"] = "host-greeting", ["path"] = "scripts/host.charscript" }),
            ["resources"] = new JsonArray(
                new JsonObject { ["id"] = "preview", ["type"] = "image/png", ["path"] = "images/preview.png" },
                new JsonObject { ["id"] = "chime", ["type"] = "audio/wav", ["path"] = "audio/chime.wav" },
                new JsonObject { ["id"] = "hello-audio", ["type"] = "audio/mpeg", ["path"] = "audio/hello.mp3" },
                new JsonObject { ["id"] = "greeting", ["type"] = "text/plain", ["path"] = "docs/greeting.txt" },
                new JsonObject { ["id"] = "greeting", ["language"] = "cs", ["type"] = "text/plain", ["path"] = "docs/cs/greeting.txt" },
                new JsonObject { ["id"] = "greeting", ["language"] = "de-CH", ["type"] = "text/plain", ["path"] = "docs/de-ch/greeting.txt" }),
        };
        edit?.Invoke(manifest);
        string path = Path.Combine(folder, "characterpack.json");
        File.WriteAllText(path, manifest.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        return path;
    }

    /// <summary>SHA-256 of every file below <paramref name="folder"/> (relative path → hash), to prove inputs are never modified.</summary>
    public static Dictionary<string, string> Snapshot(string folder) => Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
        .ToDictionary(f => Path.GetRelativePath(folder, f), f => Core.Packaging.CharacterPackBuilder.Sha256(File.ReadAllBytes(f)), StringComparer.Ordinal);
}

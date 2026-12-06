using CharacterRuntime.Pack;
using CharacterRuntime.Script;
using CharacterRuntime.Script.Syntax;
using CharacterRuntime.ScriptPack;
using CharacterStudio.Core.Packaging;

namespace CharacterStudio.Cli;

/// <summary>
/// <c>script-validate</c> and <c>script-inspect</c>: a standalone <c>.charscript</c> or a script variant inside a <c>.charpack</c>, analysed
/// only with the public CharacterScript SDK (<see cref="CharacterScript.Parse(ReadOnlySpan{byte}, ScriptLimits?)"/>,
/// <see cref="CharacterScript.Validate"/>, <see cref="CharacterScript.Inspect"/>, <see cref="CharacterScript.Analyze"/>) and, for package
/// awareness, the CharacterPack reader and the pack bridge (<see cref="PackScripts.LoadScript(CharacterPack, string, IReadOnlyList{string}?, ScriptLimits?)"/>).
/// Nothing is run and nothing is written.
/// </summary>
static class ScriptCommands
{
    public const string ValidateHelp = """
        characterstudio script-validate <file.charscript> [--package <file.charpack>] [--interface <description.json>]... [--json]
        characterstudio script-validate <file.charpack> [--script <id>] [--language <tag>] [--interface <description.json>]... [--json]

        Parses and validates a CharacterScript with the CharacterRuntime.Script SDK: syntax and static semantics, and, with a package,
        the LoadCharacter / LoadResource / LoadResString ids and the animation and state names against the package's characters and
        resources. A packaged script is always validated against its own package. --interface adds a host interface description
        (CharacterScript.md §10.2); without one, host members are reported as unchecked-member warnings.
        --script defaults to the package's defaultScript or its only script; --language is a preferred language from which the SDK selects
        the variant as CharacterPack §9 does (that language or its shorter tag, else the language-neutral variant, else the first package
        language; default: the package languages). The output names the selected variant's language (null: language-neutral).

        Exit codes: 0 no errors (warnings allowed), 2 the script has errors, 1 a file cannot be read or the package has no script to
        validate (not-found: a missing file, an unknown --script id, a package without scripts), 64 usage error (also --script or
        --language with a .charscript, --package with a .charpack, or a package with several scripts and no defaultScript without
        --script).

        Examples:
          characterstudio script-validate demo.charscript
          characterstudio script-validate demo.charscript --package demo.charpack --json
          characterstudio script-validate demo.charpack --script intro --language cs
        """;

    public const string InspectHelp = """
        characterstudio script-inspect <file.charscript> [--package <file.charpack>] [--interface <description.json>]... [--json]
        characterstudio script-inspect <file.charpack> [--script <id>] [--language <tag>] [--interface <description.json>]... [--json]

        Reports what static analysis (the SDK's semantic model and script facts) knows about a script without running it: version,
        entry points, procedures with their signatures, module variables, constants, user-defined types, arrays, events, required host
        characters and host objects, and the package characters and resources it references. References written as constant strings
        are listed (resolved against the package when there is one); names computed at run time are listed as dynamic, with their
        location, because their value cannot be known statically.

        Exit codes: 0 inspected (also when the script has errors: see "valid" and "diagnostics"), 1 a file cannot be read or the package
        has no script to inspect (not-found), 64 usage error (as script-validate).

        Examples:
          characterstudio script-inspect demo.charscript --json
          characterstudio script-inspect demo.charpack --script intro --json
        """;

    static readonly string[] ValueOptions = ["--package", "--script", "--language", "--interface"];
    static readonly string[] Flags = ["--json"];

    public static readonly CommandSpec[] Specs =
    [
        new("script-validate", "script-validate <file.charscript | file.charpack> [--package <file.charpack>] [--script <id>] [--language <tag>] [--interface <description.json>]... [--json]",
            ValidateHelp, "script or package file", ValueOptions, Flags, Validate, Repeatable: ["--interface"], Utf8: true),
        new("script-inspect", "script-inspect <file.charscript | file.charpack> [same options as script-validate]",
            InspectHelp, "script or package file", ValueOptions, Flags, Inspect, Repeatable: ["--interface"], Utf8: true),
    ];

    /// <summary>A script loaded for analysis: its text and where it came from, and the validation environment.</summary>
    sealed record LoadedScript(string File, string? Package, string? ScriptId, string? Language, string? EntryPath, byte[] Bytes,
        ScriptEnvironment? Environment, bool PackageAware, IReadOnlyList<ScriptDiagnostic> InterfaceProblems, PackDiagnostic? PackError)
    {
        public string Display => EntryPath is null ? File : File + "!" + EntryPath;
    }

    static int Validate(CommandArguments a)
    {
        var script = Load(a);
        bool json = a.Has("--json");
        var diagnostics = script.PackError is null ? Analyse(script, out _, out _) : [];
        var rows = Rows(script, diagnostics);
        int errors = rows.Count(r => r.Severity == "error"), warnings = rows.Count - errors;
        bool valid = errors == 0 && script.PackError is null;
        if (json)
            CommandOutput.WriteJson(new
            {
                schemaVersion = CommandOutput.SchemaVersion, command = "script-validate", source = Source(script), packageAware = script.PackageAware,
                valid, errors = errors + (script.PackError is null ? 0 : 1), warnings, packageError = PackRow(script.PackError), diagnostics = rows,
            });
        else
        {
            if (script.PackError is { } e) Console.Out.WriteLine($"{script.Display}: error {e.Code}: {e.Message}");
            foreach (var r in rows) Console.Out.WriteLine(r.Text(script.Display));
            Console.Out.WriteLine($"{script.Display}: {(valid ? "valid" : "invalid")} ({errors + (script.PackError is null ? 0 : 1)} error(s), {warnings} warning(s){(script.PackageAware ? ", package-aware" : "")})");
        }
        return valid ? ExitCodes.Success : ExitCodes.Invalid;
    }

    static int Inspect(CommandArguments a)
    {
        var script = Load(a);
        bool json = a.Has("--json");
        ScriptSemanticModel? model = null; ScriptFacts? facts = null;
        var diagnostics = script.PackError is null ? Analyse(script, out model, out facts) : [];
        var rows = Rows(script, diagnostics);
        var symbols = model?.Symbols ?? [];
        var env = script.Environment;

        bool? CharacterResolved(string id) => script.PackageAware ? env?.Characters?.Any(c => c.Id == id && !c.IsInvalid) ?? false : null;
        bool? ResourceResolved(string id) => script.PackageAware ? env?.Resources?.Any(r => r.Id == id) ?? false : null;
        object Location(SourceSpan? s) => new { line = s?.StartLine ?? 0, column = s?.StartColumn ?? 0 };
        static object? Bounds(ScriptSymbol s) => s.Bounds?.Select(b => new { lower = b.Lower, upper = b.Upper });

        var document = new
        {
            schemaVersion = CommandOutput.SchemaVersion, command = "script-inspect", source = Source(script), packageAware = script.PackageAware,
            sha256 = CharacterPackBuilder.Sha256(script.Bytes), size = script.Bytes.LongLength,
            version = new
            {
                declared = facts?.VersionMajor is int major && facts.VersionMinor is int minor ? $"{major}.{minor}" : null,
                supported = $"{CharacterScript.SupportedMajor}.{CharacterScript.SupportedMinor}",
            },
            // false when the script does not parse: the lists below then hold only what the lines that parsed declare
            complete = model?.IsComplete ?? false,
            valid = !rows.Any(r => r.Severity == "error") && script.PackError is null,
            entryPoints = facts?.Entries.Select(e => new { name = e.Name, parameters = e.Parameters.Select(Parameter) }) ?? [],
            procedures = symbols.Where(s => s.Kind is ScriptSymbolKind.Sub or ScriptSymbolKind.Function).Select(s => new
            {
                name = s.Name, kind = s.Kind == ScriptSymbolKind.Sub ? "sub" : "function", access = s.Access, isEntry = s.IsEntry ?? false, handler = s.Handler,
                returnType = s.Kind == ScriptSymbolKind.Function ? s.Type : null, signature = s.Signature,
                parameters = (s.Parameters ?? []).Select(p => new
                {
                    name = p.Name, type = p.Type, passing = p.Passing?.ToString().ToLowerInvariant(), optional = p.IsOptional, @default = Value(p.Default),
                }),
                location = Location(s.Declaration),
            }),
            variables = symbols.Where(s => s.Kind == ScriptSymbolKind.ModuleVariable).Select(s => new
            {
                name = s.Name, type = s.Type, isArray = s.Type?.EndsWith("()", StringComparison.Ordinal) ?? false, bounds = Bounds(s),
                withEvents = s.IsWithEvents ?? false, location = Location(s.Declaration),
            }),
            constants = symbols.Where(s => s.Kind == ScriptSymbolKind.Constant && s.Container is null).Select(s => new
            {
                name = s.Name, type = s.Type, value = Value(s.Value), location = Location(s.Declaration),
            }),
            types = symbols.Where(s => s.Kind == ScriptSymbolKind.Record).Select(r => new
            {
                name = r.Name,
                fields = symbols.Where(f => f.Kind == ScriptSymbolKind.Field && string.Equals(f.Container, r.Name, StringComparison.OrdinalIgnoreCase)).Select(f => new
                {
                    name = f.Name, type = f.Type, isArray = f.Type?.EndsWith("()", StringComparison.Ordinal) ?? false, bounds = Bounds(f),
                }),
                location = Location(r.Declaration),
            }),
            events = facts?.Events.Select(e => new { name = e.Name, parameters = e.Parameters.Select(Parameter) }) ?? [],
            observedEvents = facts?.ObservedEvents.Select(o => new { variable = o.Variable, @event = o.Event, hasHandler = o.HasHandler }) ?? [],
            host = new
            {
                characters = facts?.HostCharacters ?? [],
                objects = facts?.HostObjects.Select(h => new { name = h.Name, @interface = h.Interface }) ?? [],
            },
            references = new
            {
                // constant names (facts): resolved is null without a package
                characters = facts?.CharacterIds.Select(id => new { id, resolved = CharacterResolved(id) }) ?? [],
                resources = facts?.ResourceIds.Select(id => new { id, function = "LoadResource", resolved = ResourceResolved(id) })
                    .Concat(facts.ResStringIds.Select(id => new { id, function = "LoadResString", resolved = ResourceResolved(id) })) ?? [],
                // names computed at run time: only their location is known statically
                dynamic = rows.Where(r => r.Code == "dynamic-name").Select(r => new { line = r.Line, column = r.Column, message = r.Message }),
            },
            packageError = PackRow(script.PackError),
            diagnostics = rows,
        };
        if (json) { CommandOutput.WriteJson(document); return ExitCodes.Success; }

        var w = Console.Out;
        w.WriteLine($"{script.Display}");
        w.WriteLine($"  version {document.version.declared ?? (facts is null ? "unknown" : "(missing)")} (SDK supports {document.version.supported}); {(document.complete ? "complete" : "incomplete: the script does not parse")}; {(document.valid ? "valid" : "has errors")}");
        if (script.PackError is { } pe) w.WriteLine($"  package error {pe.Code}: {pe.Message}");
        foreach (var e in document.entryPoints) w.WriteLine($"  entry  {e.name}({string.Join(", ", e.parameters.Select(p => p.Name + " As " + p.Type))})");
        foreach (var p in document.procedures) w.WriteLine($"  {(p.access ?? "").ToLowerInvariant(),-7} {p.signature}{(p.handler is null ? "" : "  [handles " + p.handler + "]")}");
        foreach (var v in document.variables) w.WriteLine($"  dim    {v.name} As {v.type}{(v.withEvents ? " (WithEvents)" : "")}");
        foreach (var c in document.constants) w.WriteLine($"  const  {c.name} As {c.type} = {c.value}");
        foreach (var t in document.types) w.WriteLine($"  type   {t.name} {{ {string.Join(", ", t.fields.Select(f => f.name + " As " + f.type))} }}");
        foreach (var e in document.events) w.WriteLine($"  event  {e.name}({string.Join(", ", e.parameters.Select(p => p.Name + " As " + p.Type))})");
        foreach (var h in document.host.characters) w.WriteLine($"  host character \"{h}\"");
        foreach (var h in document.host.objects) w.WriteLine($"  host object \"{h.name}\" As {h.@interface}");
        string Resolution(bool? r) => r switch { true => "", false => " (not in the package)", null => "" };
        foreach (var c in document.references.characters) w.WriteLine($"  LoadCharacter(\"{c.id}\"){Resolution(c.resolved)}");
        foreach (var r in document.references.resources) w.WriteLine($"  {r.function}(\"{r.id}\"){Resolution(r.resolved)}");
        foreach (var d in document.references.dynamic) w.WriteLine($"  dynamic name at {d.line}:{d.column} (not known statically)");
        foreach (var r in rows) w.WriteLine("  " + r.Text(script.Display));
        return ExitCodes.Success;
    }

    /// <summary>A scalar parameter of an entry point or an event.</summary>
    sealed record ParameterRow(string Name, string Type, bool ByRef, bool Optional, object? Default);

    static ParameterRow Parameter(ScriptParameterFact p) => new(p.Name, p.Type.ToString(), p.IsByRef, p.IsOptional, Value(p.Default));

    /// <summary>A scalar as a JSON value (strings, numbers, booleans).</summary>
    static object? Value(ScriptValue? value) => value is not { } v ? null : v.Type switch
    {
        ScriptScalarType.String => v.AsString,
        ScriptScalarType.Boolean => v.AsBoolean,
        ScriptScalarType.Byte => v.AsByte,
        ScriptScalarType.Integer => v.AsInteger,
        ScriptScalarType.Long => v.AsLong,
        ScriptScalarType.Single => v.AsSingle,
        _ => v.AsDouble,
    };

    static object Source(LoadedScript s) => new { kind = s.Package is null ? "file" : "package", path = s.File, script = s.ScriptId, language = s.Language, entry = s.EntryPath };

    static object? PackRow(PackDiagnostic? d) => d is null ? null : new { code = d.Code, severity = d.IsError ? "error" : "warning", path = d.Path, message = d.Message, detail = d.Detail };

    /// <summary>One diagnostic of the output (§16.3 code, category, severity, message and the span's 1-based start and end).</summary>
    sealed record Row(string Code, string Category, string Severity, string Message, int Line, int Column, int EndLine, int EndColumn)
    {
        public string Text(string display) => $"{display}:{Line}:{Column}: {Severity} {Code}: {Message}";
    }

    static List<Row> Rows(LoadedScript script, IEnumerable<ScriptDiagnostic> diagnostics)
        => [.. script.InterfaceProblems.Concat(diagnostics).Select(d => new Row(d.Code, d.Category.ToString().ToLowerInvariant(), d.IsError ? "error" : "warning", d.Message,
            d.Span.StartLine, d.Span.StartColumn, d.Span.EndLine, d.Span.EndColumn))];

    /// <summary>Parse, then validate (with the environment) and analyse; a tree with parse errors gives its parse diagnostics and an
    /// incomplete model.</summary>
    static IReadOnlyList<ScriptDiagnostic> Analyse(LoadedScript script, out ScriptSemanticModel? model, out ScriptFacts? facts)
    {
        var parsed = CharacterScript.Parse(script.Bytes);
        model = null; facts = null;
        if (parsed.Tree is not { } tree) return parsed.Diagnostics;
        model = CharacterScript.Analyze(tree, script.Environment);
        if (tree.HasErrors) return parsed.Diagnostics;
        facts = CharacterScript.Inspect(tree);
        return CharacterScript.Validate(tree, script.Environment);
    }

    static bool IsArchive(string path)
    {
        Span<byte> head = stackalloc byte[4];
        using var s = File.OpenRead(path);
        return s.ReadAtLeast(head, 4, throwOnEndOfStream: false) == 4 && head.SequenceEqual("PK\x03\x04"u8);
    }

    static LoadedScript Load(CommandArguments a)
    {
        string input = Outputs.ExistingFile(a.Input, "script or package file");
        var (interfaces, interfaceProblems) = Interfaces(a.All("--interface"));
        string? language = a.Value("--language");
        if (!IsArchive(input))
        {
            if (a.Value("--script") is not null || language is not null) throw new UsageException("--script and --language select a script inside a .charpack.");
            byte[] bytes = File.ReadAllBytes(input);
            if (a.Value("--package") is not { } packagePath)
                return new(input, null, null, null, null, bytes, interfaces is null ? null : new ScriptEnvironment { Interfaces = interfaces }, false, interfaceProblems, null);
            using var opened = OpenPackage(packagePath, out var error);
            if (opened is null) return new(input, Path.GetFullPath(packagePath), null, null, null, bytes, null, false, interfaceProblems, error);
            var environment = new ScriptEnvironment
            {
                // the package as the SDK's bridge describes it to a language-neutral script (CP §12.1): characters with animations and states, every resource variant
                Characters = [.. opened.Characters.Select(c => opened.OpenCharacter(c.Id) is { Error: null, Source: { } source }
                    ? new ScriptCharacterDescription(c.Id, [.. source.Character.Animations.Select(x => x.Name)], [.. source.Character.States.Keys])
                    : new ScriptCharacterDescription(c.Id, [], []) { IsInvalid = true })],
                Resources = [.. opened.Resources.Select(r => new ScriptResourceDescription(r.Id, r.Type, r.Language, r.DurationMs))],
                Interfaces = interfaces,
            };
            return new(input, Path.GetFullPath(packagePath), null, null, null, bytes, environment, true, interfaceProblems, null);
        }

        if (a.Value("--package") is not null) throw new UsageException("--package is for a standalone .charscript; a packaged script is always checked against its own package.");
        using var pack = OpenPackage(input, out var openError);
        if (pack is null) return new(input, input, a.Value("--script"), language, null, [], null, false, interfaceProblems, openError);
        string[] ids = [.. pack.Scripts.Select(s => s.Id).Distinct(StringComparer.Ordinal)];
        string id = a.Value("--script") ?? pack.Manifest.DefaultScript ?? (ids.Length == 1 ? ids[0]
            // a package without scripts is not a command-line mistake (C10): there is nothing to select
            : ids.Length == 0 ? throw new CommandException(ErrorCodes.NotFound, "The package has no scripts.")
            : throw new UsageException($"The package has several scripts and no defaultScript; choose one with --script: {string.Join(", ", ids)}."));
        if (!ids.Contains(id, StringComparer.Ordinal)) throw new CommandException(ErrorCodes.NotFound, $"The package has no script \"{id}\". Scripts: {(ids.Length == 0 ? "none" : string.Join(", ", ids))}.");
        // --language is the host's preference: the SDK selects the variant by CP §9 (exact or shortened tag, then the language-neutral
        // variant, then the first package language), so an id that exists always has a variant
        IReadOnlyList<string>? preferences = language is null ? null : [language];
        if (pack.CheckScriptSupport(PackScripts.SupportedVersion) is { } unsupported)
            return new(input, input, id, pack.SelectScript(id, preferences)?.Language, null, [], null, true, interfaceProblems, unsupported);
        var read = pack.ReadScript(id, preferences);
        if (read.Error is { } readError) return new(input, input, id, read.Entry is null ? language : read.Language, read.Entry?.Path, [], null, true, interfaceProblems, readError);
        byte[] text = read.Bytes.ToArray();
        // the bridge's environment for this variant: the package characters and the resources visible to its language (CP §12.1)
        var load = PackScripts.LoadScript(pack, id, preferences);
        var env = new ScriptEnvironment { Characters = load.CharacterDescriptions, Resources = load.ResourceDescriptions, Interfaces = interfaces };
        return new(input, input, id, read.Language, read.Entry!.Path, text, env, true, interfaceProblems, null);
    }

    static CharacterPack? OpenPackage(string path, out PackDiagnostic? error)
    {
        string full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw new CommandException(ErrorCodes.NotFound, "The package does not exist: " + full);
        var opened = CharacterPack.Open(full);
        error = opened.Error;
        return opened.Pack;
    }

    static (IReadOnlyList<ScriptInterfaceDescription>?, IReadOnlyList<ScriptDiagnostic>) Interfaces(IReadOnlyList<string> files)
    {
        if (files.Count == 0) return (null, []);
        var list = new List<ScriptInterfaceDescription>();
        var problems = new List<ScriptDiagnostic>();
        foreach (string file in files)
        {
            var description = ScriptInterfaceDescription.FromJson(File.ReadAllText(Path.GetFullPath(file)), out var diagnostics);
            if (description is not null) list.Add(description);
            problems.AddRange(diagnostics);
        }
        return (list, problems);
    }
}

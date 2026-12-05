using CharacterRuntime.Script;
using CharacterRuntime.Script.Syntax;

namespace CharacterStudio.App;

/// <summary>What a completion item names.</summary>
public enum ScriptCompletionKind { Keyword, Type, Function, Sub, Constant, Procedure, Variable, Parameter, Field, Property, Method, Event, Label, Animation, State, Character, Resource }

/// <summary>One completion item: <see cref="Text"/> is inserted (a string-argument name with its quotes doubled), <see cref="Label"/> shown.</summary>
public sealed record ScriptCompletionItem(string Label, string Text, ScriptCompletionKind Kind, string Detail, string? Description = null)
{
    public override string ToString() => Label;
}

/// <summary>Completion at an offset: the items and the text range they replace (the partial word, or the string contents typed so far).</summary>
public sealed record ScriptCompletionResult(int ReplaceStart, int ReplaceLength, IReadOnlyList<ScriptCompletionItem> Items, ScriptCompletionContextKind Context)
{
    public static ScriptCompletionResult None(int offset) => new(offset, 0, [], ScriptCompletionContextKind.None);
}

/// <summary>Where completion was requested.</summary>
public enum ScriptCompletionContextKind { None, Names, TypeNames, Labels, Events, Members, AnimationNames, StateNames, CharacterIds, ResourceIds }

/// <summary>One signature of parameter info.</summary>
public sealed record ScriptSignatureInfo(string Label, IReadOnlyList<string> Parameters, string? Documentation);

/// <summary>Parameter info at an offset: the signatures of the callee and the (0-based) argument being written.</summary>
public sealed record ScriptSignatureHelp(string Callee, IReadOnlyList<ScriptSignatureInfo> Signatures, int ArgumentIndex);

/// <summary>
/// Code completion and parameter info. The trigger context is read from the current line only (a small lexical scan: comment, string,
/// member access, the previous word). Facts about names come from the SDK semantic model of the latest analysis when there is one
/// (CharacterScript.md §16.7: the binder's scopes, symbols, built-in names and the members of records, <c>Character</c>,
/// <c>Resource</c>, <c>Err</c> and the described interfaces); without it (text that does not parse) from the latest SDK syntax tree and
/// the presentation tables of <see cref="ScriptLanguage"/>. Animation and state names come from the workspace's
/// <see cref="ScriptCompletionContext"/> (they are character bindings, not language symbols). The analysis may be older than the text:
/// its scopes are found by line. Nothing is offered when a fact cannot be established.
/// </summary>
public static class ScriptCompletion
{
    /// <summary>The completion items at <paramref name="offset"/> of <paramref name="text"/>.</summary>
    public static ScriptCompletionResult Complete(string text, int offset, ScriptSyntaxTree? tree, ScriptCompletionContext? context, ScriptSemanticModel? semantic = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        offset = Math.Clamp(offset, 0, text.Length);
        int lineStart = LineStart(text, offset);
        string prefix = text[lineStart..offset];
        var scan = Scan(prefix);
        if (scan.InComment) return ScriptCompletionResult.None(offset);
        int line = LineNumber(text, offset);
        var root = tree?.Root;
        var procedure = root is null ? null : ScriptSyntaxQueries.ProcedureAtLine(root, line);

        if (scan.StringStart >= 0)
        {
            // package scripts: the ids of LoadCharacter, LoadResource and LoadResString are the package's (CP §6.3)
            if (context is { IsPackage: true } && FunctionBeforeString(prefix, scan.StringStart) is { } function)
            {
                int idStart = lineStart + scan.StringStart + 1;
                if (ScriptSyntaxQueries.Same(function, "LoadCharacter"))
                    return new(idStart, offset - idStart, [.. context.Characters.Where(c => !c.IsInvalid).Select(c => c.Id).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
                        .Select(id => new ScriptCompletionItem(id, id, ScriptCompletionKind.Character, "Package character"))], ScriptCompletionContextKind.CharacterIds);
                bool textOnly = ScriptSyntaxQueries.Same(function, "LoadResString");
                if (textOnly || ScriptSyntaxQueries.Same(function, "LoadResource"))
                    return new(idStart, offset - idStart, [.. (context.Resources ?? []).Where(r => !textOnly || r.Type is "text/plain" or "text/markdown")
                        .OrderBy(r => r.Id, StringComparer.Ordinal)
                        .Select(r => new ScriptCompletionItem(r.Id, r.Id, ScriptCompletionKind.Resource, $"{r.Type} · {string.Join(", ", r.Languages)}"))], ScriptCompletionContextKind.ResourceIds);
            }
            var (member, target) = StringArgumentCallee(prefix, scan.StringStart);
            if (member is null || root is null || context is null) return ScriptCompletionResult.None(offset);
            bool animation = ScriptLanguage.TakesAnimationName(member), state = ScriptLanguage.TakesStateName(member);
            if (!animation && !state) return ScriptCompletionResult.None(offset);
            string? variable = target ?? WithVariable(root, procedure, line);
            if (variable is null || ScriptSyntaxQueries.CharacterIdOf(root, procedure, variable) is not { } id) return ScriptCompletionResult.None(offset);
            var character = context.Characters.FirstOrDefault(c => c.Id == id);
            if (character is null || character.IsInvalid) return ScriptCompletionResult.None(offset);
            var names = animation
                ? character.Animations.Except(character.UnavailableAnimations, StringComparer.OrdinalIgnoreCase)
                : character.States.Except(character.UnusableStates, StringComparer.OrdinalIgnoreCase);
            var kind = animation ? ScriptCompletionKind.Animation : ScriptCompletionKind.State;
            var items = names.Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .Select(n => new ScriptCompletionItem(n, n.Replace("\"", "\"\"", StringComparison.Ordinal), kind, (animation ? "Animation of " : "State of ") + id)).ToList();
            int start = lineStart + scan.StringStart + 1;
            return new(start, offset - start, items, animation ? ScriptCompletionContextKind.AnimationNames : ScriptCompletionContextKind.StateNames);
        }

        int wordStart = prefix.Length;
        while (wordStart > 0 && IsIdentifierChar(prefix[wordStart - 1])) wordStart--;
        if (wordStart < prefix.Length && char.IsAsciiDigit(prefix[wordStart])) return ScriptCompletionResult.None(offset);
        int replaceStart = lineStart + wordStart, replaceLength = offset - replaceStart;

        if (wordStart > 0 && prefix[wordStart - 1] == '.')
        {
            if (semantic is not null && SemanticMemberType(semantic, prefix, wordStart - 1, SemanticOffset(semantic, text, offset)) is { } semanticType
                && semantic.Members(semanticType) is { } members)
                return new(replaceStart, replaceLength, [.. members.Where(m => m.Kind != CharacterRuntime.Script.ScriptSymbolKind.Event).Select(SemanticItem)], ScriptCompletionContextKind.Members);
            if (root is null) return new(replaceStart, replaceLength, [], ScriptCompletionContextKind.Members);
            string? type = MemberTargetType(prefix, wordStart - 1, root, procedure, line);
            return new(replaceStart, replaceLength, Members(type, root, context), ScriptCompletionContextKind.Members);
        }

        string previous = PreviousWord(prefix, wordStart);
        if (ScriptSyntaxQueries.Same(previous, "As"))
        {
            var types = ScriptLanguage.TypeNames.Select(t => new ScriptCompletionItem(t, t, ScriptCompletionKind.Type, "Type (§6.1)")).ToList();
            if (root is not null)
                types.AddRange(root.Members.OfType<TypeDeclaration>().Select(t => new ScriptCompletionItem(t.Name.Text, t.Name.Text, ScriptCompletionKind.Type, "Record type")));
            if (context is not null)
                types.AddRange(context.Interfaces.Select(i => new ScriptCompletionItem(i.Name, i.Name, ScriptCompletionKind.Type, "Host interface (§10.2)")));
            return new(replaceStart, replaceLength, Distinct(types), ScriptCompletionContextKind.TypeNames);
        }
        if (ScriptSyntaxQueries.Same(previous, "GoTo") || ScriptSyntaxQueries.Same(previous, "Resume"))
        {
            var labels = procedure is null ? [] : ScriptSyntaxQueries.Labels(procedure).Select(l => new ScriptCompletionItem(l.Name, l.Name, ScriptCompletionKind.Label, "Label")).ToList();
            if (ScriptSyntaxQueries.Same(previous, "Resume")) labels.Add(new("Next", "Next", ScriptCompletionKind.Keyword, "Keyword"));
            return new(replaceStart, replaceLength, labels, ScriptCompletionContextKind.Labels);
        }
        if (ScriptSyntaxQueries.Same(previous, "RaiseEvent"))
        {
            var events = root?.Members.OfType<EventDeclaration>().Select(e => new ScriptCompletionItem(e.Name.Text, e.Name.Text, ScriptCompletionKind.Event, "Event")).ToList() ?? [];
            return new(replaceStart, replaceLength, events, ScriptCompletionContextKind.Events);
        }
        if (semantic is not null) return new(replaceStart, replaceLength, SemanticNames(semantic, SemanticOffset(semantic, text, offset)), ScriptCompletionContextKind.Names);
        return new(replaceStart, replaceLength, Names(root, procedure), ScriptCompletionContextKind.Names);
    }

    // ───────────────────────────── the SDK semantic model (§16.7) ─────────────────────────────

    /// <summary>The position in the model's text that corresponds to <paramref name="offset"/>: the same offset when the model was made from
    /// this text, otherwise the start of the same line (the model may be older than the text; its scopes are found by line).</summary>
    static int SemanticOffset(ScriptSemanticModel model, string text, int offset) =>
        ReferenceEquals(model.Tree.Text, text) || model.Tree.Text == text ? offset : model.OffsetOf(LineNumber(text, offset), 1);

    static ScriptCompletionKind KindOf(CharacterRuntime.Script.ScriptSymbolKind kind) => kind switch
    {
        CharacterRuntime.Script.ScriptSymbolKind.Sub or CharacterRuntime.Script.ScriptSymbolKind.Function => ScriptCompletionKind.Procedure,
        CharacterRuntime.Script.ScriptSymbolKind.Constant or CharacterRuntime.Script.ScriptSymbolKind.BuiltinConstant => ScriptCompletionKind.Constant,
        CharacterRuntime.Script.ScriptSymbolKind.Parameter => ScriptCompletionKind.Parameter,
        CharacterRuntime.Script.ScriptSymbolKind.Field => ScriptCompletionKind.Field,
        CharacterRuntime.Script.ScriptSymbolKind.Property => ScriptCompletionKind.Property,
        CharacterRuntime.Script.ScriptSymbolKind.Method => ScriptCompletionKind.Method,
        CharacterRuntime.Script.ScriptSymbolKind.Event => ScriptCompletionKind.Event,
        CharacterRuntime.Script.ScriptSymbolKind.Label => ScriptCompletionKind.Label,
        CharacterRuntime.Script.ScriptSymbolKind.Record or CharacterRuntime.Script.ScriptSymbolKind.BuiltinType => ScriptCompletionKind.Type,
        CharacterRuntime.Script.ScriptSymbolKind.BuiltinFunction => ScriptCompletionKind.Function,
        CharacterRuntime.Script.ScriptSymbolKind.BuiltinSub => ScriptCompletionKind.Sub,
        _ => ScriptCompletionKind.Variable,
    };

    /// <summary>A completion item of an SDK symbol; built-in names keep the editor's short description of the language section.</summary>
    static ScriptCompletionItem SemanticItem(CharacterRuntime.Script.ScriptSymbol s)
    {
        var info = s.Kind is CharacterRuntime.Script.ScriptSymbolKind.BuiltinFunction or CharacterRuntime.Script.ScriptSymbolKind.BuiltinSub or CharacterRuntime.Script.ScriptSymbolKind.BuiltinConstant
            ? ScriptLanguage.Builtin(s.Name) : null;
        return new(s.Name, s.Name, KindOf(s.Kind), s.Signature, info is null ? null : info.Summary + " (" + info.Section + ")");
    }

    /// <summary>Names at a position: the declarations the binder makes visible there (procedure scope first, then the module), the built-in
    /// names, and the keywords.</summary>
    static List<ScriptCompletionItem> SemanticNames(ScriptSemanticModel model, int position)
    {
        var items = new List<ScriptCompletionItem>();
        foreach (var s in model.VisibleAt(position))
            if (s.Kind is not (CharacterRuntime.Script.ScriptSymbolKind.Record or CharacterRuntime.Script.ScriptSymbolKind.Event or CharacterRuntime.Script.ScriptSymbolKind.Label))
                items.Add(SemanticItem(s));
        foreach (var b in ScriptSemanticModel.Builtins)
            if (b.Kind != CharacterRuntime.Script.ScriptSymbolKind.BuiltinType || b.Name is "Character" or "Resource") items.Add(SemanticItem(b));
        foreach (var k in ScriptLanguage.CompletionKeywords) items.Add(new(k, k, ScriptCompletionKind.Keyword, "Keyword"));
        return Distinct(items);
    }

    /// <summary>The type whose members follow the '.' at <paramref name="dot"/>, from the model: the chain's first name resolved in the
    /// scope at the position (or <c>Err</c>), then record fields; an array must be indexed, a function call gives its result type.
    /// Null for a <c>With</c> member and anything the model cannot establish (the syntax path is the fallback).</summary>
    static string? SemanticMemberType(ScriptSemanticModel model, string prefix, int dot, int position)
    {
        int start = ChainStart(prefix, dot);
        if (start == dot) return null;
        var parts = SplitChain(prefix[start..dot]);
        if (parts.Count == 0 || parts[0].Name.Length == 0) return null;
        var (head, headIndexed) = parts[0];
        string? type;
        if (ScriptSyntaxQueries.Same(head, "Err") && !headIndexed) type = "Err";
        else
        {
            var symbol = model.VisibleAt(position).FirstOrDefault(s => ScriptSyntaxQueries.Same(s.Name, head));
            if (symbol is null) return null;
            type = symbol.Kind == CharacterRuntime.Script.ScriptSymbolKind.Function ? (headIndexed || symbol.Parameters is { Count: 0 } ? symbol.Type : null) : Element(symbol.Type, headIndexed);
        }
        for (int i = 1; i < parts.Count && type is not null; i++)
        {
            var field = model.Members(type)?.FirstOrDefault(f => f.Kind == CharacterRuntime.Script.ScriptSymbolKind.Field && ScriptSyntaxQueries.Same(f.Name, parts[i].Name));
            type = field is null ? null : Element(field.Type, parts[i].Indexed);
        }
        return type;

        static string? Element(string? type, bool indexed) => type is null ? null : type.EndsWith("()", StringComparison.Ordinal) ? (indexed ? type[..^2] : null) : (indexed ? null : type);
    }

    /// <summary>Parameter info at <paramref name="offset"/>: inside <c>name(</c>…, or after a call statement's callee (<c>Name a, b</c>,
    /// <c>x.Play "a", </c>). Null when the callee is not a known procedure, built-in or member.</summary>
    public static ScriptSignatureHelp? SignatureHelp(string text, int offset, ScriptSyntaxTree? tree, ScriptCompletionContext? context, ScriptSemanticModel? semantic = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        offset = Math.Clamp(offset, 0, text.Length);
        // the SDK resolves the call at the position when the model was made from this text (§16.7 signatureAt)
        if (semantic is not null && semantic.Tree.Text == text && semantic.SignatureAt(offset) is { } resolved)
        {
            var callee = resolved.Callee;
            var parameters = (callee.Parameters ?? []).Select(p => (p.IsOptional ? "[" : "")
                + (p.Passing is CharacterRuntime.Script.ScriptParameterPassing.ByVal ? "ByVal " : p.Passing is CharacterRuntime.Script.ScriptParameterPassing.ByRef ? "ByRef " : "")
                + p.Name + (p.Passing is CharacterRuntime.Script.ScriptParameterPassing.Array ? "()" : "") + " As "
                + (p.Passing is CharacterRuntime.Script.ScriptParameterPassing.Array && p.Type.EndsWith("()", StringComparison.Ordinal) ? p.Type[..^2] : p.Type)
                + (p.Default is { } d ? " = " + ScriptVariableNode.Format(d) : "") + (p.IsOptional ? "]" : "")).ToList();
            var info = ScriptLanguage.Builtin(callee.Name);
            return new ScriptSignatureHelp(callee.Name, [new ScriptSignatureInfo(callee.Signature, parameters, info is null ? null : info.Summary + " (" + info.Section + ")")], resolved.ArgumentIndex);
        }
        int lineStart = LineStart(text, offset);
        string prefix = text[lineStart..offset];
        var scan = Scan(prefix);
        if (scan.InComment) return null;
        int line = LineNumber(text, offset);
        var root = tree?.Root;
        var procedure = root is null ? null : ScriptSyntaxQueries.ProcedureAtLine(root, line);

        int calleeEnd, argument;
        if (scan.OpenParens.Count > 0)
        {
            var (position, commas) = scan.OpenParens[^1];
            calleeEnd = position;
            argument = commas;
            if (calleeEnd == 0 || !(IsIdentifierChar(prefix[calleeEnd - 1]) || prefix[calleeEnd - 1] == '$')) return null;
        }
        else
        {
            // call statement: [Call] callee args…  (the statement starts after the last top-level ':' or at the line start)
            int start = scan.StatementStart;
            while (start < prefix.Length && prefix[start] is ' ' or '\t') start++;
            if (prefix.AsSpan(start).StartsWith("Call ", StringComparison.OrdinalIgnoreCase)) start += 5;
            while (start < prefix.Length && prefix[start] is ' ' or '\t') start++;
            int end = start;
            while (end < prefix.Length && (IsIdentifierChar(prefix[end]) || prefix[end] == '.' || prefix[end] == '$')) end++;
            if (end == start || end >= prefix.Length || prefix[end] is not (' ' or '\t')) return null;
            string head = prefix[start..end];
            if (Keywords.Lookup(head.Split('.')[0]) is not null && !head.StartsWith('.')) return null; // If, Dim, Set, …
            calleeEnd = end;
            argument = scan.TopLevelCommasAfter(end);
        }
        var (name, target, withTarget) = CalleeBefore(prefix, calleeEnd);
        if (name is null) return null;

        IReadOnlyList<ScriptSignatureInfo>? signatures = null;
        if (target is null && !withTarget)
        {
            if (root is not null && ScriptSyntaxQueries.Lookup(root, procedure, name) is { } symbol)
            {
                if (symbol.Declaration is ProcedureDeclaration p) signatures = [Signature(p)];
                else return null; // a variable (array index) or constant shadows a built-in
            }
            else if (ScriptLanguage.Builtin(name) is { } builtin && builtin.Kind is ScriptMemberKind.Function or ScriptMemberKind.Sub)
                signatures = [.. builtin.ParameterLists.Select(ps => new ScriptSignatureInfo(builtin.Signature(ps), [.. ps.Select(x => x.ToString())], builtin.Summary + " (" + builtin.Section + ")"))];
        }
        else if (root is not null)
        {
            string? type = withTarget ? WithType(root, procedure, line) : ChainType(target!, root, procedure, line);
            var member = MemberInfos(type, root, context).FirstOrDefault(m => ScriptSyntaxQueries.Same(m.Name, name));
            if (member is not null && member.Kind is ScriptMemberKind.Method or ScriptMemberKind.Function)
                signatures = [new(member.Signature(), [.. member.Parameters.Select(x => x.ToString())], member.Summary + " (" + member.Section + ")")];
        }
        return signatures is null ? null : new ScriptSignatureHelp(name, signatures, argument);
    }

    // ───────────────────────────── items ─────────────────────────────

    static List<ScriptCompletionItem> Names(ScriptRoot? root, ProcedureDeclaration? procedure)
    {
        var items = new List<ScriptCompletionItem>();
        if (procedure is not null)
            foreach (var s in ScriptSyntaxQueries.ProcedureSymbols(procedure)) items.Add(Item(s));
        if (root is not null)
            foreach (var s in ScriptSyntaxQueries.ModuleSymbols(root))
                if (s.Kind is not (ScriptSymbolKind.Type or ScriptSymbolKind.Event)) items.Add(Item(s));
        foreach (var b in ScriptLanguage.Builtins)
            items.Add(new(b.Name, b.Name, b.Kind switch { ScriptMemberKind.Constant => ScriptCompletionKind.Constant, ScriptMemberKind.Sub => ScriptCompletionKind.Sub, _ => ScriptCompletionKind.Function },
                b.Signature(), b.Summary + " (" + b.Section + ")"));
        foreach (var k in ScriptLanguage.CompletionKeywords) items.Add(new(k, k, ScriptCompletionKind.Keyword, "Keyword"));
        items.Add(new("Character", "Character", ScriptCompletionKind.Type, "Type (§6.1)"));
        items.Add(new("Resource", "Resource", ScriptCompletionKind.Type, "Type (§6.1)"));
        return Distinct(items);
    }

    static ScriptCompletionItem Item(ScriptSymbol s)
    {
        var kind = s.Kind switch
        {
            ScriptSymbolKind.Procedure => ScriptCompletionKind.Procedure,
            ScriptSymbolKind.Constant => ScriptCompletionKind.Constant,
            ScriptSymbolKind.Parameter => ScriptCompletionKind.Parameter,
            _ => ScriptCompletionKind.Variable,
        };
        string detail = s.Declaration is ProcedureDeclaration p ? Signature(p).Label : $"{s.Kind} {s.Name}" + (s.TypeName is null ? "" : " As " + s.TypeName);
        return new(s.Name, s.Name, kind, detail);
    }

    /// <summary>First item of each name (case-insensitive) wins: procedure scope before module scope before built-ins.</summary>
    static List<ScriptCompletionItem> Distinct(List<ScriptCompletionItem> items)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return [.. items.Where(i => seen.Add(i.Label))];
    }

    static List<ScriptCompletionItem> Members(string? type, ScriptRoot root, ScriptCompletionContext? context)
    {
        if (ScriptSyntaxQueries.RecordType(root, type) is { } record)
            return [.. record.Fields.Select(f => new ScriptCompletionItem(f.Name.Text, f.Name.Text, ScriptCompletionKind.Field,
                $"{record.Name.Text}.{f.Name.Text}" + (f.Bounds is null ? "" : "()") + (f.TypeName is null ? "" : " As " + f.TypeName.Text)))];
        return [.. MemberInfos(type, root, context).Where(m => m.Kind != ScriptMemberKind.Event).Select(m =>
            new ScriptCompletionItem(m.Name, m.Name, m.Kind == ScriptMemberKind.Property ? ScriptCompletionKind.Property : ScriptCompletionKind.Method, m.Signature(), m.Summary + " (" + m.Section + ")"))];
    }

    static IEnumerable<ScriptMemberInfo> MemberInfos(string? type, ScriptRoot root, ScriptCompletionContext? context)
    {
        if (type is null || ScriptSyntaxQueries.RecordType(root, type) is not null) return [];
        if (ScriptSyntaxQueries.Same(type, "Character")) return ScriptLanguage.CharacterMembers;
        if (ScriptSyntaxQueries.Same(type, "Resource")) return ScriptLanguage.ResourceMembers;
        if (type == "Err") return ScriptLanguage.ErrMembers;
        var description = context?.Interfaces.FirstOrDefault(i => ScriptSyntaxQueries.Same(i.Name, type));
        if (description is null) return [];
        return description.Members.Select(m => new ScriptMemberInfo(m.Name,
            m.Kind switch { ScriptInterfaceMemberKind.Property => ScriptMemberKind.Property, ScriptInterfaceMemberKind.Function => ScriptMemberKind.Function, _ => ScriptMemberKind.Method },
            [.. m.Parameters.Select(p => new ScriptParameterInfo(p.Name, p.Type.ToString(), p.Default is not null, p.Default?.ToString()))],
            m.Type?.ToString(), (m.IsWritable ? "Read/write. " : "") + (m.IsOptional ? "Optional member. " : "") + $"Member of {description.Name}.", "§10.2"));
    }

    public static ScriptSignatureInfo Signature(ProcedureDeclaration p)
    {
        var parameters = p.Parameters.Select(x =>
            (x.IsOptional ? "[" : "") + (x.Passing is null ? "" : x.Passing.Text + " ") + x.Name.Text + (x.IsArray ? "()" : "")
            + (x.TypeName is null ? "" : " As " + x.TypeName.Text) + (x.Default is null ? "" : " = " + x.Default.ToFullString().Trim()) + (x.IsOptional ? "]" : "")).ToList();
        string label = (p is FunctionProcedure ? "Function " : "Sub ") + p.Name.Text + "(" + string.Join(", ", parameters) + ")"
            + (p is FunctionProcedure { ReturnType: { } r } ? " As " + r.Text : "");
        return new(label, parameters, p.IsPublic ? "Public procedure" : null);
    }

    // ───────────────────────────── type of a member target ─────────────────────────────

    /// <summary>The declared type of the expression that ends just before the '.' at <paramref name="dot"/>.</summary>
    static string? MemberTargetType(string prefix, int dot, ScriptRoot root, ProcedureDeclaration? procedure, int line)
    {
        int start = ChainStart(prefix, dot);
        if (start == dot) // nothing before the dot: a With member (.Member)
            return dot == 0 || !IsIdentifierChar(prefix[dot - 1]) && prefix[dot - 1] != ')' ? WithType(root, procedure, line) : null;
        return ChainType(prefix[start..dot], root, procedure, line);
    }

    /// <summary>The start of a member chain <c>a(1).b.c</c> (or <c>.a.b</c> inside With) ending at <paramref name="end"/>.</summary>
    static int ChainStart(string prefix, int end)
    {
        int i = end;
        while (i > 0)
        {
            char c = prefix[i - 1];
            if (IsIdentifierChar(c) || c == '.' || c == '$') { i--; continue; }
            if (c == ')')
            {
                int depth = 0, j = i - 1;
                for (; j >= 0; j--)
                {
                    if (prefix[j] == ')') depth++;
                    else if (prefix[j] == '(' && --depth == 0) break;
                    else if (prefix[j] == '"') return end; // strings in an index: give up
                }
                if (j < 0) return end;
                i = j;
                continue;
            }
            break;
        }
        return i;
    }

    /// <summary>The declared type of a chain such as <c>a</c>, <c>a(1)</c>, <c>a.b</c>, <c>.a</c> (With).</summary>
    static string? ChainType(string chain, ScriptRoot root, ProcedureDeclaration? procedure, int line = 0)
    {
        var parts = SplitChain(chain);
        if (parts.Count == 0) return null;
        string? type;
        int index = 0;
        if (parts[0].Name.Length == 0) // leading '.': With
        {
            type = WithType(root, procedure, line);
            index = 1;
        }
        else
        {
            var (name, indexed) = parts[0];
            var symbol = ScriptSyntaxQueries.Lookup(root, procedure, name);
            if (symbol is null) type = ScriptSyntaxQueries.Same(name, "Err") && !indexed ? "Err" : null;
            else if (symbol.Kind is ScriptSymbolKind.Procedure) type = indexed || symbol.Declaration is FunctionProcedure { Parameters.Count: 0 } ? symbol.TypeName : null;
            else if (symbol.Kind is ScriptSymbolKind.Variable or ScriptSymbolKind.Parameter or ScriptSymbolKind.Constant)
            {
                bool isArray = symbol.Declaration is VariableDeclarator { Bounds: not null } || symbol.Declaration is ParameterDeclaration { IsArray: true };
                type = isArray && !indexed ? null : symbol.TypeName;
            }
            else type = null;
            index = 1;
        }
        for (; index < parts.Count && type is not null; index++)
        {
            var record = ScriptSyntaxQueries.RecordType(root, type);
            var field = record?.Fields.FirstOrDefault(f => ScriptSyntaxQueries.Same(f.Name.Text, parts[index].Name));
            if (field is null) return null;
            type = field.Bounds is not null && !parts[index].Indexed ? null : field.TypeName?.Text;
        }
        return type;
    }

    static List<(string Name, bool Indexed)> SplitChain(string chain)
    {
        var parts = new List<(string, bool)>();
        int i = 0;
        if (chain.StartsWith('.')) { parts.Add(("", false)); i = 1; }
        while (i < chain.Length)
        {
            int s = i;
            while (i < chain.Length && (IsIdentifierChar(chain[i]) || chain[i] == '$')) i++;
            string name = chain[s..i];
            bool indexed = false;
            if (i < chain.Length && chain[i] == '(')
            {
                int depth = 0;
                for (; i < chain.Length; i++) { if (chain[i] == '(') depth++; else if (chain[i] == ')' && --depth == 0) { i++; break; } }
                indexed = true;
            }
            if (name.Length == 0) return [];
            parts.Add((name, indexed));
            if (i < chain.Length && chain[i] == '.') i++;
            else if (i < chain.Length) return [];
        }
        return parts;
    }

    static WithBlock? EnclosingWithAtLine(ScriptRoot root, ProcedureDeclaration? procedure, int line)
    {
        if (procedure is null) return null;
        for (var n = ScriptSyntaxQueries.InnermostAtLine(procedure, line); n is not null; n = n.Parent)
            if (n is WithBlock w && w.Span.StartLine < line) return w;
        return null;
    }

    static string? WithType(ScriptRoot root, ProcedureDeclaration? procedure, int line) =>
        EnclosingWithAtLine(root, procedure, line) is { } with ? ScriptSyntaxQueries.TypeOf(root, procedure, with.Expression) : null;

    static string? WithVariable(ScriptRoot root, ProcedureDeclaration? procedure, int line) =>
        EnclosingWithAtLine(root, procedure, line)?.Expression is NameExpression n ? n.Name.Text : null;

    // ───────────────────────────── lexical scan of the current line ─────────────────────────────

    sealed class LineScan
    {
        public bool InComment;
        public int StringStart = -1;
        public int StatementStart;
        public readonly List<(int Position, int Commas)> OpenParens = [];
        public readonly List<int> TopLevelCommas = [];
        public int TopLevelCommasAfter(int position) => TopLevelCommas.Count(c => c >= position);
    }

    /// <summary>Strings, comments, parentheses and separators of the line text before the caret.</summary>
    static LineScan Scan(string prefix)
    {
        var scan = new LineScan();
        bool inString = false;
        int statementStart = 0;
        for (int i = 0; i < prefix.Length; i++)
        {
            char c = prefix[i];
            if (inString)
            {
                if (c == '"') { if (i + 1 < prefix.Length && prefix[i + 1] == '"') i++; else { inString = false; scan.StringStart = -1; } }
                continue;
            }
            switch (c)
            {
                case '"': inString = true; scan.StringStart = i; break;
                case '\'': scan.InComment = true; return scan;
                case '(': scan.OpenParens.Add((i, 0)); break;
                case ')': if (scan.OpenParens.Count > 0) scan.OpenParens.RemoveAt(scan.OpenParens.Count - 1); break;
                case ',':
                    if (scan.OpenParens.Count > 0) scan.OpenParens[^1] = (scan.OpenParens[^1].Position, scan.OpenParens[^1].Commas + 1);
                    else scan.TopLevelCommas.Add(i);
                    break;
                case ':' when i + 1 >= prefix.Length || prefix[i + 1] != '=':
                    if (scan.OpenParens.Count == 0) { statementStart = i + 1; scan.TopLevelCommas.Clear(); }
                    break;
            }
            // Rem at the start of a statement (§4.1)
            if (IsIdentifierChar(c) && (i == 0 || !IsIdentifierChar(prefix[i - 1])) && prefix.AsSpan(statementStart, i - statementStart).IsWhiteSpace()
                && prefix.AsSpan(i).StartsWith("Rem", StringComparison.OrdinalIgnoreCase) && (i + 3 == prefix.Length || prefix[i + 3] is ' ' or '\t'))
            { scan.InComment = true; return scan; }
        }
        scan.StatementStart = statementStart;
        return scan;
    }

    /// <summary>For a string literal opened at <paramref name="quote"/>: the member it is the first argument of and that member's target
    /// variable (<c>x.Play "</c>, <c>x.Play("</c>, <c>x.Play Animation:="</c>; target null for <c>.Play "</c> inside With).</summary>
    static (string? Member, string? Target) StringArgumentCallee(string prefix, int quote)
    {
        int i = quote;
        static int SkipSpace(string s, int i) { while (i > 0 && s[i - 1] is ' ' or '\t') i--; return i; }
        i = SkipSpace(prefix, i);
        if (i >= 2 && prefix[i - 1] == '=' && prefix[i - 2] == ':')
        {
            i = SkipSpace(prefix, i - 2);
            int n = i;
            while (n > 0 && IsIdentifierChar(prefix[n - 1])) n--;
            string named = prefix[n..i];
            if (!ScriptSyntaxQueries.Same(named, "Animation") && !ScriptSyntaxQueries.Same(named, "State")) return (null, null);
            i = SkipSpace(prefix, n);
        }
        if (i > 0 && prefix[i - 1] == '(') i = SkipSpace(prefix, i - 1);
        int memberEnd = i;
        while (i > 0 && IsIdentifierChar(prefix[i - 1])) i--;
        if (i == memberEnd || i == 0 || prefix[i - 1] != '.') return (null, null);
        string member = prefix[i..memberEnd];
        int dot = i - 1, targetEnd = dot;
        int t = targetEnd;
        while (t > 0 && IsIdentifierChar(prefix[t - 1])) t--;
        if (t == targetEnd) return t > 0 && (prefix[t - 1] == ')' || prefix[t - 1] == '.') ? (null, null) : (member, null);
        if (t > 0 && (prefix[t - 1] == '.' || prefix[t - 1] == ')')) return (null, null); // a longer chain: not a simple variable
        string target = prefix[t..targetEnd];
        return char.IsAsciiDigit(target[0]) ? (null, null) : (member, target);
    }

    /// <summary>For a string literal opened at <paramref name="quote"/>: the name of the function it is the first argument of when that is a
    /// plain call (<c>LoadCharacter("</c>, <c>LoadResString "</c>), or null.</summary>
    static string? FunctionBeforeString(string prefix, int quote)
    {
        int i = quote;
        while (i > 0 && prefix[i - 1] is ' ' or '	') i--;
        if (i > 0 && prefix[i - 1] == '(') { i--; while (i > 0 && prefix[i - 1] is ' ' or '	') i--; }
        int end = i;
        while (i > 0 && IsIdentifierChar(prefix[i - 1])) i--;
        if (i == end || (i > 0 && prefix[i - 1] == '.')) return null;
        return prefix[i..end];
    }

    /// <summary>The callee name ending at <paramref name="end"/> and its target chain (<c>x.Play</c> → (Play, x); <c>.Play</c> → With).</summary>
    static (string? Name, string? Target, bool WithTarget) CalleeBefore(string prefix, int end)
    {
        int start = ChainStart(prefix, end);
        if (start == end) return (null, null, false);
        string chain = prefix[start..end];
        int dot = chain.LastIndexOf('.');
        if (dot < 0) return (chain, null, false);
        string name = chain[(dot + 1)..];
        if (name.Length == 0) return (null, null, false);
        if (dot == 0) return (name, null, true);
        return (name, chain[..dot], false);
    }

    static string PreviousWord(string prefix, int wordStart)
    {
        int i = wordStart;
        while (i > 0 && prefix[i - 1] is ' ' or '\t') i--;
        int end = i;
        while (i > 0 && IsIdentifierChar(prefix[i - 1])) i--;
        return prefix[i..end];
    }

    static bool IsIdentifierChar(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';

    static int LineStart(string text, int offset) => offset == 0 ? 0 : text.LastIndexOf('\n', offset - 1) + 1;

    /// <summary>The 1-based line of an offset (lines end at LF, like the SDK).</summary>
    static int LineNumber(string text, int offset) => text.AsSpan(0, offset).Count('\n') + 1;
}

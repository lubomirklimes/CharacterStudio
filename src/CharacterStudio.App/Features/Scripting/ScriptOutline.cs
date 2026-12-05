using System.Runtime.CompilerServices;
using CharacterRuntime.Script;
using CharacterRuntime.Script.Syntax;

namespace CharacterStudio.App;

/// <summary>One entry of the document outline: a procedure (<c>Sub</c>/<c>Function</c>), a record <c>Type</c>, an <c>Event</c>, or a
/// module <c>Variable</c>/<c>Constant</c>. <see cref="Span"/> is the whole declaration, <see cref="NameSpan"/> its name.</summary>
public sealed record ScriptOutlineItem(string Name, string Kind, bool IsPublic, SourceSpan Span, SourceSpan NameSpan)
{
    /// <summary>The procedure is an entry point according to the SDK facts (<see cref="ScriptFacts.Entries"/>).</summary>
    public bool IsEntry { get; init; }
    /// <summary>The declared type (<c>As</c> type of a variable or constant, result type of a function), when written.</summary>
    public string? TypeName { get; init; }
    public override string ToString() => $"{Kind} {Name}";
}

/// <summary>What a declaration found by <see cref="ScriptOutline.DefinitionAt"/> declares.</summary>
public enum ScriptSymbolKind { Procedure, Variable, Constant, Parameter, Type, Field, Event, Label }

/// <summary>A declaration in the syntax tree: its name, kind, declaring node span and name span, and its declared type name.</summary>
public sealed record ScriptSymbol(string Name, ScriptSymbolKind Kind, SourceSpan Span, SourceSpan NameSpan, string? TypeName, ScriptNode Declaration);

/// <summary>
/// The outline of one analyzed script (procedures, types, events, module variables and constants) and syntactic navigation: the
/// procedure at an offset, and Go to Definition for procedures, variables, constants, parameters, record types and fields, events and
/// labels. Everything comes from the SDK syntax tree; entry points come from the SDK facts. Names are compared ignoring ASCII case
/// (CharacterScript.md §4.2). Offsets are those of the tree's text.
/// </summary>
public sealed class ScriptOutline
{
    public static ScriptOutline Empty { get; } = new(null, null);

    public ScriptOutline(ScriptSyntaxTree? tree, ScriptFacts? facts)
    {
        Tree = tree;
        var entries = new HashSet<string>(facts?.Entries.Select(e => e.Name) ?? [], StringComparer.OrdinalIgnoreCase);
        var items = new List<ScriptOutlineItem>();
        if (tree is not null)
        {
            foreach (var member in tree.Root.Members)
            {
                switch (member)
                {
                    case ProcedureDeclaration p:
                        items.Add(new(p.Name.Text, p is FunctionProcedure ? "Function" : "Sub", p.IsPublic, p.Span, p.Name.Span)
                        { IsEntry = p is SubProcedure && entries.Contains(p.Name.Text), TypeName = (p as FunctionProcedure)?.ReturnType?.Text });
                        break;
                    case TypeDeclaration t: items.Add(new(t.Name.Text, "Type", !t.IsPrivate, t.Span, t.Name.Span)); break;
                    case EventDeclaration e: items.Add(new(e.Name.Text, "Event", true, e.Span, e.Name.Span)); break;
                    case DimStatement d:
                        foreach (var v in d.Variables) items.Add(new(v.Name.Text, "Variable", false, v.Span, v.Name.Span) { TypeName = v.TypeName?.Text });
                        break;
                    case ConstStatement c:
                        foreach (var k in c.Constants) items.Add(new(k.Name.Text, "Constant", false, k.Span, k.Name.Span) { TypeName = k.TypeName?.Text });
                        break;
                }
            }
        }
        Items = items;
        Procedures = [.. items.Where(i => i.Kind is "Sub" or "Function")];
        Types = [.. items.Where(i => i.Kind == "Type")];
        Events = [.. items.Where(i => i.Kind == "Event")];
        Variables = [.. items.Where(i => i.Kind is "Variable" or "Constant")];
        Entries = [.. facts?.Entries.Select(e => e.Name) ?? []];
    }

    public static ScriptOutline From(ScriptAnalysisResult result) => new(result.Tree, result.Facts);

    public ScriptSyntaxTree? Tree { get; }
    /// <summary>All entries in source order.</summary>
    public IReadOnlyList<ScriptOutlineItem> Items { get; }
    public IReadOnlyList<ScriptOutlineItem> Procedures { get; }
    public IReadOnlyList<ScriptOutlineItem> Types { get; }
    public IReadOnlyList<ScriptOutlineItem> Events { get; }
    /// <summary>Module variables and constants.</summary>
    public IReadOnlyList<ScriptOutlineItem> Variables { get; }
    /// <summary>The entry point names of the SDK facts (<see cref="ScriptFacts.Entries"/>), in source order.</summary>
    public IReadOnlyList<string> Entries { get; }

    /// <summary>The procedure whose declaration contains the offset, or null.</summary>
    public ScriptOutlineItem? ProcedureAt(int offset) =>
        Procedures.FirstOrDefault(p => p.Span.Start <= offset && offset <= p.Span.End);

    /// <summary>The declaration of the name at the offset (a name token or its end), or null when it is not resolvable syntactically
    /// (built-ins, members of characters and host objects, unknown names, keywords, literals).</summary>
    public ScriptSymbol? DefinitionAt(int offset) => Tree is null ? null : ScriptSyntaxQueries.DefinitionAt(Tree, offset);
}

/// <summary>Syntactic queries over the SDK tree shared by the outline, completion and the editor: scopes, declarations and declared
/// types. They never bind: a name resolves to the declaration the scoping rules of CharacterScript.md §5.1 select syntactically.</summary>
internal static class ScriptSyntaxQueries
{
    sealed class TokenIndex
    {
        public required ScriptToken[] Tokens;
        public required Dictionary<ScriptToken, ScriptNode> Parents;
    }

    static readonly ConditionalWeakTable<ScriptSyntaxTree, TokenIndex> indexes = new();

    static TokenIndex Index(ScriptSyntaxTree tree) => indexes.GetValue(tree, static t =>
    {
        var tokens = new List<ScriptToken>();
        var parents = new Dictionary<ScriptToken, ScriptNode>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<ScriptNode>();
        stack.Push(t.Root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            foreach (var e in node.Elements)
            {
                if (e is ScriptToken token) parents[token] = node;
                else stack.Push((ScriptNode)e);
            }
        }
        tokens.AddRange(parents.Keys);
        tokens.Sort((a, b) => a.Offset.CompareTo(b.Offset));
        return new TokenIndex { Tokens = [.. tokens], Parents = parents };
    });

    /// <summary>The token whose text contains the offset or ends at it (identifier preferred), or null.</summary>
    public static ScriptToken? TokenAt(ScriptSyntaxTree tree, int offset, out ScriptNode? parent)
    {
        var index = Index(tree);
        var tokens = index.Tokens;
        int lo = 0, hi = tokens.Length - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (tokens[mid].Offset <= offset) { found = mid; lo = mid + 1; } else hi = mid - 1;
        }
        ScriptToken? best = null;
        for (int i = found; i >= 0 && i >= found - 1; i--)
        {
            var t = tokens[i];
            if (t.Offset <= offset && offset <= t.Offset + t.Text.Length && t.Text.Length > 0)
            {
                if (best is null || (best.Kind != ScriptTokenKind.Identifier && t.Kind == ScriptTokenKind.Identifier)) best = t;
            }
        }
        parent = best is null ? null : index.Parents.GetValueOrDefault(best);
        return best;
    }

    public static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public static ProcedureDeclaration? EnclosingProcedure(ScriptNode? node)
    {
        for (var n = node; n is not null; n = n.Parent) if (n is ProcedureDeclaration p) return p;
        return null;
    }

    public static ProcedureDeclaration? ProcedureAtLine(ScriptRoot root, int line)
    {
        foreach (var m in root.Members)
            if (m is ProcedureDeclaration p && p.Span.StartLine <= line && line <= p.Span.EndLine) return p;
        return null;
    }

    /// <summary>The innermost node of a procedure (block or statement) whose span covers the line, starting at <paramref name="scope"/>.</summary>
    public static ScriptNode InnermostAtLine(ScriptNode scope, int line)
    {
        var current = scope;
        while (true)
        {
            ScriptNode? next = null;
            foreach (var child in current.ChildNodes)
                if (child.Span.StartLine <= line && line <= child.Span.EndLine) { next = child; break; }
            if (next is null) return current;
            current = next;
        }
    }

    public static IEnumerable<ScriptSymbol> ModuleSymbols(ScriptRoot root)
    {
        foreach (var member in root.Members)
        {
            switch (member)
            {
                case ProcedureDeclaration p: yield return new(p.Name.Text, ScriptSymbolKind.Procedure, p.Span, p.Name.Span, (p as FunctionProcedure)?.ReturnType?.Text, p); break;
                case TypeDeclaration t: yield return new(t.Name.Text, ScriptSymbolKind.Type, t.Span, t.Name.Span, null, t); break;
                case EventDeclaration e: yield return new(e.Name.Text, ScriptSymbolKind.Event, e.Span, e.Name.Span, null, e); break;
                case DimStatement d: foreach (var v in d.Variables) yield return Variable(v); break;
                case ConstStatement c: foreach (var k in c.Constants) yield return new(k.Name.Text, ScriptSymbolKind.Constant, k.Span, k.Name.Span, k.TypeName?.Text, k); break;
            }
        }
    }

    static ScriptSymbol Variable(VariableDeclarator v) => new(v.Name.Text, ScriptSymbolKind.Variable, v.Span, v.Name.Span, v.TypeName?.Text, v);

    /// <summary>Parameters, local variables, <c>Static</c> locals and local constants of a procedure (procedure scope, §5.1).</summary>
    public static IEnumerable<ScriptSymbol> ProcedureSymbols(ProcedureDeclaration procedure)
    {
        foreach (var p in procedure.Parameters) yield return new(p.Name.Text, ScriptSymbolKind.Parameter, p.Span, p.Name.Span, p.TypeName?.Text, p);
        foreach (var node in procedure.DescendantsAndSelf())
        {
            switch (node)
            {
                case DimStatement d: foreach (var v in d.Variables) yield return Variable(v); break;
                case StaticStatement s: foreach (var v in s.Variables) yield return Variable(v); break;
                case ConstStatement c: foreach (var k in c.Constants) yield return new(k.Name.Text, ScriptSymbolKind.Constant, k.Span, k.Name.Span, k.TypeName?.Text, k); break;
            }
        }
    }

    public static IEnumerable<ScriptSymbol> Labels(ProcedureDeclaration procedure)
    {
        foreach (var node in procedure.DescendantsAndSelf())
            if (node is LabelNode l) yield return new(l.Name.Text, ScriptSymbolKind.Label, l.Span, l.Name.Span, null, l);
    }

    /// <summary>The declaration a simple name refers to inside <paramref name="procedure"/> (or at module level): procedure scope first.</summary>
    public static ScriptSymbol? Lookup(ScriptRoot root, ProcedureDeclaration? procedure, string name)
    {
        if (procedure is not null)
            foreach (var s in ProcedureSymbols(procedure)) if (Same(s.Name, name)) return s;
        foreach (var s in ModuleSymbols(root)) if (Same(s.Name, name)) return s;
        return null;
    }

    public static TypeDeclaration? RecordType(ScriptRoot root, string? name)
    {
        if (name is null) return null;
        foreach (var m in root.Members) if (m is TypeDeclaration t && Same(t.Name.Text, name)) return t;
        return null;
    }

    /// <summary>The declared type name of an expression where the tree states it (a declared variable, parameter, constant or field, the
    /// element of an array, a function result, <c>LoadCharacter</c>/<c>HostCharacter</c>/<c>LoadResource</c>), else null.</summary>
    public static string? TypeOf(ScriptRoot root, ProcedureDeclaration? procedure, ScriptExpression? expression, int depth = 0)
    {
        if (expression is null || depth > 16) return null;
        switch (expression)
        {
            case NameExpression n:
                if (Lookup(root, procedure, n.Name.Text) is { } symbol)
                    return symbol.Kind is ScriptSymbolKind.Variable or ScriptSymbolKind.Constant or ScriptSymbolKind.Parameter ? symbol.TypeName : null;
                return Same(n.Name.Text, "Err") ? "Err" : null;
            case MemberAccessExpression m:
            {
                string? owner = m.Target is null ? TypeOf(root, procedure, EnclosingWith(m)?.Expression, depth + 1) : TypeOf(root, procedure, m.Target, depth + 1);
                var record = RecordType(root, owner);
                return record?.Fields.FirstOrDefault(f => Same(f.Name.Text, m.Member.Text))?.TypeName?.Text;
            }
            case InvocationExpression i:
                if (i.Target is NameExpression callee)
                {
                    var callable = Lookup(root, procedure, callee.Name.Text);
                    if (callable is { Kind: ScriptSymbolKind.Variable or ScriptSymbolKind.Parameter }) return callable.TypeName; // array element
                    if (callable is { Kind: ScriptSymbolKind.Procedure }) return callable.TypeName;
                    if (callable is null && ScriptLanguage.Builtin(callee.Name.Text) is { Type: { } t } && t is "Character" or "Resource") return t;
                    return null;
                }
                return TypeOf(root, procedure, i.Target, depth + 1); // array field: rec.items(1)
            case ParenthesizedExpression p: return TypeOf(root, procedure, p.Expression, depth + 1);
            default: return null;
        }
    }

    public static WithBlock? EnclosingWith(ScriptNode node)
    {
        for (var n = node.Parent; n is not null; n = n.Parent)
            if (n is WithBlock w && !ReferenceEquals(w.Expression, node) && !IsInside(node, w.Expression)) return w;
        return null;
    }

    static bool IsInside(ScriptNode node, ScriptNode ancestor)
    {
        for (var n = node; n is not null; n = n.Parent) if (ReferenceEquals(n, ancestor)) return true;
        return false;
    }

    /// <summary>The character id a variable is syntactically <c>Set</c> from: every <c>Set name = LoadCharacter("id")</c> /
    /// <c>HostCharacter("name")</c> in its scope names the same constant string. Null when the variable is never set that way, is set from
    /// anything else, or from different ids.</summary>
    public static string? CharacterIdOf(ScriptRoot root, ProcedureDeclaration? procedure, string variable)
    {
        var symbol = Lookup(root, procedure, variable);
        if (symbol is null || symbol.Kind is not (ScriptSymbolKind.Variable or ScriptSymbolKind.Parameter)) return null;
        if (symbol.Kind == ScriptSymbolKind.Parameter) return null; // its value comes from the caller
        bool local = symbol.Declaration.Parent is not null && EnclosingProcedure(symbol.Declaration) is not null;
        IEnumerable<ProcedureDeclaration> scope = local ? [EnclosingProcedure(symbol.Declaration)!] : root.Members.OfType<ProcedureDeclaration>();
        string? id = null;
        foreach (var p in scope)
        {
            // a procedure that declares its own variable of that name sets the local one, not the module variable
            if (!local && ProcedureSymbols(p).Any(s => Same(s.Name, variable))) continue;
            foreach (var node in p.DescendantsAndSelf())
            {
                ScriptExpression? target = node switch { SetStatement s => s.Target, AssignmentStatement a => a.Target, _ => null };
                if (target is not NameExpression n || !Same(n.Name.Text, variable)) continue;
                if (node is not SetStatement set) return null;
                if (set.Value is not InvocationExpression { Target: NameExpression f, Arguments: [{ Name: null, Value: LiteralExpression { Token.Kind: ScriptTokenKind.StringLiteral } literal }] }
                    || !(Same(f.Name.Text, "LoadCharacter") || Same(f.Name.Text, "HostCharacter")))
                    return null;
                string value = literal.Token.StringValue ?? "";
                if (id is not null && id != value) return null;
                id = value;
            }
        }
        return id;
    }

    public static ScriptSymbol? DefinitionAt(ScriptSyntaxTree tree, int offset)
    {
        var token = TokenAt(tree, offset, out var parent);
        if (token is null || parent is null || token.Kind != ScriptTokenKind.Identifier) return null;
        var root = tree.Root;
        var procedure = EnclosingProcedure(parent);
        string name = token.Text;

        // declarations: the name itself
        switch (parent)
        {
            case ProcedureDeclaration p when ReferenceEquals(p.Name, token): return ModuleSymbols(root).FirstOrDefault(s => ReferenceEquals(s.Declaration, p));
            case VariableDeclarator v when ReferenceEquals(v.Name, token): return Variable(v);
            case ConstantDeclarator c when ReferenceEquals(c.Name, token): return new(c.Name.Text, ScriptSymbolKind.Constant, c.Span, c.Name.Span, c.TypeName?.Text, c);
            case ParameterDeclaration pd when ReferenceEquals(pd.Name, token): return new(pd.Name.Text, ScriptSymbolKind.Parameter, pd.Span, pd.Name.Span, pd.TypeName?.Text, pd);
            case TypeDeclaration t when ReferenceEquals(t.Name, token): return new(t.Name.Text, ScriptSymbolKind.Type, t.Span, t.Name.Span, null, t);
            case FieldDeclarator f when ReferenceEquals(f.Name, token): return new(f.Name.Text, ScriptSymbolKind.Field, f.Span, f.Name.Span, f.TypeName?.Text, f);
            case EventDeclaration e when ReferenceEquals(e.Name, token): return new(e.Name.Text, ScriptSymbolKind.Event, e.Span, e.Name.Span, null, e);
            case LabelNode l when ReferenceEquals(l.Name, token): return new(l.Name.Text, ScriptSymbolKind.Label, l.Span, l.Name.Span, null, l);
        }

        // type names after As
        if (parent is VariableDeclarator { TypeName: var vt } && ReferenceEquals(vt, token)
            || parent is ParameterDeclaration { TypeName: var pt } && ReferenceEquals(pt, token)
            || parent is FieldDeclarator { TypeName: var ft } && ReferenceEquals(ft, token)
            || parent is ConstantDeclarator { TypeName: var ct } && ReferenceEquals(ct, token)
            || parent is FunctionProcedure { ReturnType: var rt } && ReferenceEquals(rt, token)
            || parent is ReDimItem { TypeName: var it } && ReferenceEquals(it, token))
            return RecordType(root, name) is { } type ? new(type.Name.Text, ScriptSymbolKind.Type, type.Span, type.Name.Span, null, type) : null;

        // labels
        if (parent is OnErrorStatement { Label: var ol } && ReferenceEquals(ol, token) || parent is ResumeStatement { Label: var rl } && ReferenceEquals(rl, token))
            return procedure is null ? null : Labels(procedure).FirstOrDefault(s => Same(s.Name, name));

        // events
        if (parent is RaiseEventStatement r && ReferenceEquals(r.Name, token))
            return ModuleSymbols(root).FirstOrDefault(s => s.Kind == ScriptSymbolKind.Event && Same(s.Name, name));
        if (parent is WaitForStatement w)
            return ReferenceEquals(w.Source, token) ? Lookup(root, procedure, name) : null;

        // record fields: target.Field
        if (parent is MemberAccessExpression m && ReferenceEquals(m.Member, token))
        {
            string? owner = m.Target is null ? TypeOf(root, procedure, EnclosingWith(m)?.Expression) : TypeOf(root, procedure, m.Target);
            var record = RecordType(root, owner);
            var field = record?.Fields.FirstOrDefault(f => Same(f.Name.Text, name));
            return field is null ? null : new(field.Name.Text, ScriptSymbolKind.Field, field.Span, field.Name.Span, field.TypeName?.Text, field);
        }

        // named arguments name parameters of a declared procedure
        if (parent is ArgumentNode arg && ReferenceEquals(arg.Name, token))
        {
            ScriptExpression? callee = arg.Parent switch { CallStatement c => c.Callee, InvocationExpression i => i.Target, _ => null };
            if (callee is NameExpression cn && Lookup(root, procedure, cn.Name.Text) is { Declaration: ProcedureDeclaration target })
                return ProcedureSymbols(target).FirstOrDefault(s => s.Kind == ScriptSymbolKind.Parameter && Same(s.Name, name));
            return null;
        }

        // names: For variables and name expressions
        if (parent is NameExpression || parent is ForBlock || parent is WaitForStatement)
            return Lookup(root, procedure, name);
        return null;
    }
}

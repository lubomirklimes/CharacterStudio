using CharacterRuntime.Script.Syntax;

namespace CharacterStudio.App;

/// <summary>
/// Statement ids of one immutable <see cref="ScriptSyntaxTree"/> snapshot mapped to source positions (CharacterScript.md §16.1, §16.2).
/// Statement and clause nodes inside procedures carry ids in pre-order; a breakpoint binds to the first executable statement whose span
/// starts on its line. <c>Dim</c>, <c>Static</c> and <c>Const</c> inside procedures have ids but never execute (breakpoints and steps never
/// stop there); declarations outside procedures, labels, <c>End …</c>/<c>Next</c>/<c>Loop</c> lines, comments and blank lines have no
/// executable statement. Clauses (<c>ElseIf</c>, <c>Else</c>, <c>Case</c>, <c>Case Else</c>, <c>Branch</c>) are executable.
/// </summary>
public sealed class ScriptSourceMap
{
    readonly Dictionary<int, int> firstOnLine = [];

    public ScriptSourceMap(ScriptSyntaxTree tree)
    {
        ArgumentNullException.ThrowIfNull(tree);
        Tree = tree;
        var statements = tree.Statements;
        for (int id = 0; id < statements.Count; id++)
        {
            if (!IsExecutable(id)) continue;
            int line = statements[id].Span.StartLine;
            firstOnLine.TryAdd(line, id);   // ids are in source (pre-order) order: the first one on a line wins
        }
    }

    /// <summary>The snapshot this map describes.</summary>
    public ScriptSyntaxTree Tree { get; }
    /// <summary>The snapshot text (offsets of every span are UTF-16 code units of it).</summary>
    public string Text => Tree.Text;
    public int StatementCount => Tree.Statements.Count;
    public bool Contains(int statementId) => statementId >= 0 && statementId < Tree.Statements.Count;

    /// <summary>True for a statement or clause that runs (and so can hold a breakpoint or a step).</summary>
    public bool IsExecutable(int statementId)
    {
        if (!Contains(statementId)) return false;
        var node = Tree.Statements[statementId];
        return node.IsStatement && node.StatementId == statementId && node is not (DimStatement or StaticStatement or ConstStatement or InvalidStatement);
    }

    /// <summary>The first executable statement whose span starts on the 1-based <paramref name="line"/>; null when the line has none
    /// (the breakpoint is unbound).</summary>
    public int? BindLine(int line) => firstOnLine.TryGetValue(line, out int id) ? id : null;

    /// <summary>The 1-based lines that have an executable statement, ascending.</summary>
    public IEnumerable<int> ExecutableLines => firstOnLine.Keys.Order();

    public SourceSpan SpanOf(int statementId) => Node(statementId).Span;
    public int LineOf(int statementId) => Node(statementId).Span.StartLine;
    /// <summary>A span limited to the first line of the statement (block statements span their whole block; the execution marker shows
    /// only the header).</summary>
    public SourceSpan HeaderSpanOf(int statementId)
    {
        var span = SpanOf(statementId);
        if (span.StartLine == span.EndLine) return span;
        string text = Tree.Text;
        int end = text.IndexOf('\n', span.Start);
        if (end < 0 || end > span.End) end = span.End;
        while (end > span.Start && (text[end - 1] == '\r' || text[end - 1] == '\n')) end--;
        var (line, column) = Tree.Position(end);
        return new SourceSpan(span.Start, end, span.StartLine, span.StartColumn, line, column);
    }

    /// <summary>The procedure that contains the statement, in its declared spelling, or null.</summary>
    public string? ProcedureOf(int statementId)
    {
        for (ScriptNode? n = Contains(statementId) ? Tree.Statements[statementId] : null; n is not null; n = n.Parent)
            if (n is ProcedureDeclaration p) return p.Name.Text;
        return null;
    }

    /// <summary>The static branch path of a statement inside its procedure (1-based <c>Branch</c> positions of the enclosing
    /// <c>Parallel</c> blocks, outermost first); empty outside <c>Parallel</c>.</summary>
    public IReadOnlyList<int> BranchPathOf(int statementId)
    {
        var path = new List<int>();
        for (ScriptNode? n = Contains(statementId) ? Tree.Statements[statementId] : null; n is not null; n = n.Parent)
            if (n is BranchClause b && b.Parent is ParallelBlock p) path.Insert(0, IndexOf(p.Branches, b) + 1);
        return path;
    }

    static int IndexOf(IReadOnlyList<BranchClause> list, BranchClause item)
    {
        for (int i = 0; i < list.Count; i++) if (ReferenceEquals(list[i], item)) return i;
        return -1;
    }

    ScriptNode Node(int statementId) => Contains(statementId) ? Tree.Statements[statementId]
        : throw new ArgumentOutOfRangeException(nameof(statementId), statementId, "No statement with this id in the snapshot.");
}

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CharacterRuntime.Script;
using CharacterRuntime.Script.Syntax;

namespace CharacterStudio.App;

/// <summary>Reads a page of an array's elements from the SDK (<c>GetArrayElements</c>) during the suspension the node belongs to.</summary>
public delegate IReadOnlyList<ScriptDebugVariable> ScriptElementPager(ScriptDebugVariable array, long start, int count);

/// <summary>
/// One row of a variable tree (Locals, Globals, Watch): name, declaration category, type and display value of a
/// <see cref="ScriptDebugVariable"/> view. Nodes hold the plain data the SDK returned for one suspension; children materialize when the
/// node is expanded. Records show their fields. Arrays show their dimensions and total element count from the SDK's array metadata and
/// read their elements lazily, a page of <see cref="PageSize"/> at a time with a "more" row, through the session's
/// <see cref="ScriptElementPager"/> (valid while that suspension lasts); an array of 500,000 elements materializes only the pages shown.
/// </summary>
public sealed class ScriptVariableNode : ScriptObservable
{
    /// <summary>Children materialized per page (arrays).</summary>
    public const int PageSize = 100;
    const int MaxStringDisplay = 2000;

    readonly IReadOnlyList<ScriptDebugVariable>? data;
    readonly ScriptDebugVariable? array;
    readonly ScriptElementPager? pager;
    readonly ScriptVariableNode? owner;
    int materialized;
    bool isExpanded, isSelected;

    ScriptVariableNode(string name, string type, string value, string scope, string path, IReadOnlyList<ScriptDebugVariable>? children, ScriptVariableNode? owner,
        ScriptVariableKind kind, ScriptDebugVariable? array = null, ScriptElementPager? pager = null)
    {
        Name = name; Type = type; Value = value; Scope = scope; Path = path; data = children; this.owner = owner; Kind = kind; this.pager = pager;
        this.array = array is { Array.Count: > 0 } && pager is not null ? array : null;
        if (children is { Count: > 0 } || this.array is not null) Children.Add(Placeholder(this));
    }

    /// <summary>A node for a variable of a frame or of the module; <paramref name="pager"/> reads array elements (none: elements are not
    /// shown unless the SDK listed them).</summary>
    public static ScriptVariableNode From(ScriptDebugVariable variable, string scope, string? parentPath = null, ScriptElementPager? pager = null) =>
        new(variable.Name, variable.Type, Display(variable), CategoryText(variable) ?? scope, Join(parentPath, variable.Name), variable.Children, null, KindOf(variable), variable, pager);

    /// <summary>The declaration category as shown: Parameter (ByVal/ByRef/array), Result, Local, Static, Module, Field, Element.</summary>
    public static string? CategoryText(ScriptDebugVariable v) => v.Category switch
    {
        ScriptVariableCategory.Parameter => v.Passing switch
        {
            ScriptParameterPassing.ByVal => "Parameter (ByVal)",
            ScriptParameterPassing.ByRef => "Parameter (ByRef)",
            ScriptParameterPassing.Array => "Parameter (array)",
            _ => "Parameter",
        },
        ScriptVariableCategory.Result => "Result",
        ScriptVariableCategory.Local => "Local",
        ScriptVariableCategory.Static => "Static",
        ScriptVariableCategory.Module => v.IsWithEvents ? "Module (WithEvents)" : "Module",
        ScriptVariableCategory.Field => "Field",
        ScriptVariableCategory.Element => "Element",
        _ => null,
    };

    public string Name { get; }
    public string Type { get; }
    public string Value { get; }
    /// <summary>The declaration category (<see cref="CategoryText"/>): Parameter (ByRef), Local, Static, Module, Field, Element, ….</summary>
    public string Scope { get; }
    /// <summary>The watch path of the node (<c>Name.Field(1, 2)</c>).</summary>
    public string Path { get; }
    public ScriptVariableKind Kind { get; }
    /// <summary>True for the "more" row of a paged array.</summary>
    public bool IsMore => Kind == ScriptVariableKind.More;
    public bool HasChildren => data is { Count: > 0 } || array is not null;
    /// <summary>The number of children: record fields, or the array's total element count.</summary>
    public long ChildCount => array?.Array?.Count ?? data?.Count ?? 0;
    public ObservableCollection<ScriptVariableNode> Children { get; } = [];
    /// <summary>The plain child views (fields or elements) as returned by the SDK.</summary>
    public IReadOnlyList<ScriptDebugVariable> ChildData => data ?? [];

    public bool IsExpanded
    {
        get => isExpanded;
        set { if (Set(ref isExpanded, value) && value) Materialize(); }
    }

    /// <summary>Selecting the "more" row loads the next page.</summary>
    public bool IsSelected
    {
        get => isSelected;
        set { if (Set(ref isSelected, value) && value && IsMore) owner?.LoadMore(); }
    }

    /// <summary>Materializes the first page of children (the tree does this when the node expands).</summary>
    public void Materialize()
    {
        if (data is null && array is null || materialized > 0 || (Children.Count > 0 && Children[0].Kind != ScriptVariableKind.Placeholder)) return;
        Children.Clear();
        AddPage();
    }

    /// <summary>Loads the next page of children (replacing the "more" row).</summary>
    public void LoadMore()
    {
        if (data is null && array is null) return;
        if (materialized == 0) { Materialize(); return; }
        if (Children.Count > 0 && Children[^1].IsMore) Children.RemoveAt(Children.Count - 1);
        AddPage();
    }

    void AddPage()
    {
        long total;
        IReadOnlyList<ScriptDebugVariable> page;
        if (array is not null)
        {
            total = array.Array!.Count;
            try { page = pager!(array, materialized, PageSize); }
            catch (Exception ex) when (ex is ObjectDisposedException or ArgumentException) { page = []; }   // the run ended meanwhile
        }
        else
        {
            total = data!.Count;
            page = [.. data.Skip(materialized).Take(PageSize)];
        }
        string childScope = Kind == ScriptVariableKind.Array ? "Element" : "Field";
        foreach (var c in page)
            Children.Add(new ScriptVariableNode(c.Name, c.Type, Display(c), CategoryText(c) ?? childScope, Join(Path, c.Name), c.Children, null, KindOf(c), c, pager));
        materialized += page.Count;
        if (page.Count > 0 && materialized < total)
        {
            long next = Math.Min(total, materialized + PageSize);
            Children.Add(new ScriptVariableNode("…", "", Invariant($"Show {materialized + 1:N0}–{next:N0} of {total:N0}"), "", Path, null, this, ScriptVariableKind.More));
        }
    }

    static ScriptVariableNode Placeholder(ScriptVariableNode parent) => new("", "", "", "", parent.Path, null, null, ScriptVariableKind.Placeholder);

    static ScriptVariableKind KindOf(ScriptDebugVariable v) =>
        v.Array is not null ? ScriptVariableKind.Array
        : v.Children is null ? (v.Value is null ? ScriptVariableKind.Object : ScriptVariableKind.Scalar)
        : IsArrayType(v.Type) ? ScriptVariableKind.Array : ScriptVariableKind.Record;

    static bool IsArrayType(string type) => type.EndsWith(')');

    static string Join(string? parent, string name) =>
        parent is null ? name : name.StartsWith('(') ? parent + name : parent + "." + name;

    /// <summary>The display value of a variable view: Strings quoted, Booleans True/False, numbers in the invariant culture, objects by
    /// their character/resource/binding name or Nothing, records by type, arrays by their total element count and bounds (from the SDK's
    /// array metadata: <c>500,000 elements (1 To 500000)</c>, <c>6 elements (-1 To 1, 2 To 3)</c>, <c>(not allocated)</c>).</summary>
    public static string Display(ScriptDebugVariable v)
    {
        if (v.Value is { } value) return Format(value);
        if (v.Array is { } a)
        {
            if (!a.IsAllocated) return "(not allocated)";
            string bounds = string.Join(", ", a.Bounds.Select(b => Invariant($"{b.Lower} To {b.Upper}")));
            return Invariant($"{a.Count:N0} element{(a.Count == 1 ? "" : "s")} ({bounds})");
        }
        if (v.Children is { } children)
        {
            if (!IsArrayType(v.Type)) return "{" + v.Type + "}";
            return children.Count == 0 ? "(empty)" : Invariant($"{children.Count} element{(children.Count == 1 ? "" : "s")}");
        }
        return v.Object ?? "Nothing";
    }

    /// <summary>A scalar in the language's notation (invariant culture).</summary>
    public static string Format(ScriptValue value) => value.Type switch
    {
        ScriptScalarType.String => Quote(value.AsString),
        ScriptScalarType.Boolean => value.AsBoolean ? "True" : "False",
        ScriptScalarType.Single => value.AsSingle.ToString("R", CultureInfo.InvariantCulture),
        ScriptScalarType.Double => value.AsDouble.ToString("R", CultureInfo.InvariantCulture),
        _ => value.IntegerValue.ToString(CultureInfo.InvariantCulture),
    };

    static string Quote(string s)
    {
        bool cut = s.Length > MaxStringDisplay;
        var b = new StringBuilder(Math.Min(s.Length, MaxStringDisplay) + 8).Append('"');
        foreach (char c in cut ? s.AsSpan(0, MaxStringDisplay) : s.AsSpan())
            b.Append(c switch { '"' => "\"\"", '\r' => "\\r", '\n' => "\\n", '\t' => "\\t", _ => c.ToString() });
        b.Append('"');
        if (cut) b.Append(Invariant($"… ({s.Length} characters)"));
        return b.ToString();
    }

    static string Invariant(FormattableString text) => FormattableString.Invariant(text);
    public override string ToString() => $"{Name} = {Value} ({Type})";
}

public enum ScriptVariableKind { Scalar, Object, Record, Array, More, Placeholder }

/// <summary>One frame of the suspended execution's call stack (innermost first), with its variables as plain SDK data.</summary>
public sealed class ScriptStackFrameItem
{
    public ScriptStackFrameItem(int index, ScriptDebugFrame frame, ScriptSourceMap map, string? branch, bool atSuspension = true)
    {
        Index = index;
        IsTop = index == 0 && atSuspension;
        Procedure = frame.Procedure;
        Statement = frame.Statement;
        Variables = frame.Variables;
        if (map.Contains(frame.Statement)) { Span = map.HeaderSpanOf(frame.Statement); Line = map.LineOf(frame.Statement); }
        Branch = branch;
    }

    /// <summary>0 for the innermost frame.</summary>
    public int Index { get; }
    /// <summary>The statement the script is suspended before: the innermost frame of the context the instance is suspended in (frames of
    /// another inspected context are never the execution point).</summary>
    public bool IsTop { get; }
    public string Procedure { get; }
    public int Statement { get; }
    /// <summary>The 1-based line of the frame's statement, or 0 when it is not in the snapshot.</summary>
    public int Line { get; }
    public SourceSpan? Span { get; }
    /// <summary>The branch path of the frame (for example "Branch 2"), or null outside <c>Parallel</c>.</summary>
    public string? Branch { get; }
    public string Location => Line > 0 ? "Line " + Line.ToString(CultureInfo.InvariantCulture) : "";
    public string Display => Procedure + (Line > 0 ? ", line " + Line.ToString(CultureInfo.InvariantCulture) : "") + (Branch is null ? "" : " [" + Branch + "]");
    public IReadOnlyList<ScriptDebugVariable> Variables { get; }
    public override string ToString() => Display;
}

/// <summary>A watched name, dotted record path or array index (<c>Total</c>, <c>Player.Pos.X</c>, <c>Items(3)</c>, <c>Grid(1, 2)</c>),
/// resolved against the selected frame's variables, then the module variables. Nothing is evaluated and no function is called.</summary>
public sealed class ScriptWatchItem : ScriptObservable
{
    public const string NotAvailable = "not available";
    readonly Action<ScriptWatchItem>? changed;
    string expression;
    string value = "", type = "";
    bool isAvailable;
    ScriptVariableNode? node;
    bool isExpanded, isSelected;

    public ScriptWatchItem(string expression, Action<ScriptWatchItem>? changed = null) { this.expression = expression.Trim(); this.changed = changed; }

    public string Expression
    {
        get => expression;
        set { if (Set(ref expression, (value ?? "").Trim())) changed?.Invoke(this); }
    }

    public string Value { get => value; private set => Set(ref this.value, value); }
    public string Type { get => type; private set => Set(ref type, value); }
    public bool IsAvailable { get => isAvailable; private set => Set(ref isAvailable, value); }
    /// <summary>The resolved variable as an expandable node, or null.</summary>
    public ScriptVariableNode? Node { get => node; private set { if (Set(ref node, value)) Changed(nameof(Children)); } }
    public ObservableCollection<ScriptVariableNode> Children => node?.Children ?? [];
    public bool IsExpanded
    {
        get => isExpanded;
        set { if (Set(ref isExpanded, value) && node is { } n) n.IsExpanded = value; }
    }

    public bool IsSelected { get => isSelected; set => Set(ref isSelected, value); }

    /// <summary>Resolves the watch against the views of one suspension (null views: not suspended); array elements are read through
    /// <paramref name="pager"/>.</summary>
    public void Resolve(IReadOnlyList<ScriptDebugVariable>? frameVariables, IReadOnlyList<ScriptDebugVariable>? moduleVariables, ScriptElementPager? pager = null)
    {
        isExpanded = false; Changed(nameof(IsExpanded));
        if (ScriptWatchPath.Resolve(expression, frameVariables, moduleVariables, pager) is { } found)
        {
            var n = ScriptVariableNode.From(found.Variable, found.Scope, pager: pager);
            Node = n; Value = n.Value; Type = n.Type; IsAvailable = true;
        }
        else
        {
            Node = null; Type = ""; IsAvailable = false;
            Value = frameVariables is null && moduleVariables is null ? "" : NotAvailable;
        }
    }

    public override string ToString() => $"{expression} = {value}";
}

/// <summary>Path resolution for watches: a name, then <c>.Field</c> or <c>(i[, j…])</c> selectors over the SDK's views (names compare
/// ignoring case, as in the language). Anything else (operators, calls, literals) is not available.</summary>
public static class ScriptWatchPath
{
    public static (ScriptDebugVariable Variable, string Scope)? Resolve(string path, IReadOnlyList<ScriptDebugVariable>? frame, IReadOnlyList<ScriptDebugVariable>? module, ScriptElementPager? pager = null)
    {
        if (!TryParse(path, out var name, out var selectors)) return null;
        if (Find(frame, name) is { } local && Walk(local, selectors, pager) is { } a) return (a, "Local");
        if (Find(module, name) is { } global && Walk(global, selectors, pager) is { } b) return (b, "Module");
        return null;
    }

    static ScriptDebugVariable? Find(IReadOnlyList<ScriptDebugVariable>? list, string name) =>
        list?.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The element of an array with metadata at an index tuple ("(1, 2)"), read through the pager: the position in index-tuple
    /// order with the last index fastest (CharacterScript.md §16.6), or null outside the bounds.</summary>
    static ScriptDebugVariable? Element(ScriptDebugVariable array, string selector, ScriptElementPager? pager)
    {
        if (pager is null || array.Array is not { IsAllocated: true } info) return null;
        var indices = selector.Trim('(', ')').Split(',').Select(p => long.Parse(p.Trim(), CultureInfo.InvariantCulture)).ToList();
        if (indices.Count != info.Rank) return null;
        long position = 0;
        for (int d = 0; d < info.Rank; d++)
        {
            var b = info.Bounds[d];
            if (indices[d] < b.Lower || indices[d] > b.Upper) return null;
            position = position * b.Length + (indices[d] - b.Lower);
        }
        try { return pager(array, position, 1).FirstOrDefault(); }
        catch (Exception ex) when (ex is ObjectDisposedException or ArgumentException) { return null; }
    }

    static ScriptDebugVariable? Walk(ScriptDebugVariable v, List<string> selectors, ScriptElementPager? pager)
    {
        foreach (var s in selectors)
        {
            if (v.Array is not null && s.StartsWith('(') && v.Children is null)
            {
                if (Element(v, s, pager) is not { } element) return null;
                v = element;
                continue;
            }
            if (v.Children is not { } children) return null;
            var next = s.StartsWith('(')
                ? children.FirstOrDefault(c => c.Name == s)
                : children.FirstOrDefault(c => string.Equals(c.Name, s, StringComparison.OrdinalIgnoreCase));
            if (next is null) return null;
            v = next;
        }
        return v;
    }

    /// <summary>Parses <c>name(.field|(i, j))*</c>; indices are normalized to the SDK's element names ("(1, 2)").</summary>
    public static bool TryParse(string text, out string name, out List<string> selectors)
    {
        selectors = [];
        name = "";
        int i = 0;
        string s = text.Trim();
        if (!Identifier(s, ref i, out name)) return false;
        while (i < s.Length)
        {
            SkipSpace(s, ref i);
            if (i >= s.Length) break;
            if (s[i] == '.')
            {
                i++; SkipSpace(s, ref i);
                if (!Identifier(s, ref i, out var field)) return false;
                selectors.Add(field);
            }
            else if (s[i] == '(')
            {
                int close = s.IndexOf(')', i);
                if (close < 0) return false;
                var parts = s[(i + 1)..close].Split(',');
                var indices = new List<string>();
                foreach (var p in parts)
                {
                    if (!long.TryParse(p.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long index)) return false;
                    indices.Add(index.ToString(CultureInfo.InvariantCulture));
                }
                selectors.Add("(" + string.Join(", ", indices) + ")");
                i = close + 1;
            }
            else return false;
        }
        return true;
    }

    static void SkipSpace(string s, ref int i) { while (i < s.Length && char.IsWhiteSpace(s[i])) i++; }

    static bool Identifier(string s, ref int i, out string id)
    {
        int start = i;
        if (i < s.Length && s[i] == '[')
        {
            int close = s.IndexOf(']', i);
            if (close < 0) { id = ""; return false; }
            id = s[(i + 1)..close]; i = close + 1;
            return id.Length > 0;
        }
        if (i >= s.Length || !(char.IsLetter(s[i]) || s[i] == '_')) { id = ""; return false; }
        while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i++;
        id = s[start..i];
        return true;
    }
}

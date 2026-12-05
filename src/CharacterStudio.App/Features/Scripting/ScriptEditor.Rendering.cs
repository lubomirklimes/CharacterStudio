using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CharacterRuntime.Script.Syntax;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Indentation;
using ICSharpCode.AvalonEdit.Rendering;

namespace CharacterStudio.App;

/// <summary>Highlighting categories of the editor (from the SDK token classes, CharacterScript.md §16.2).</summary>
public enum ScriptHighlightKind { None, Keyword, TypeName, Identifier, Procedure, Member, CharacterMember, Label, Number, String, Comment, Operator }

/// <summary>A highlighted range of one line: start column (0-based, UTF-16), length, kind.</summary>
internal readonly record struct HighlightSpan(int Start, int Length, ScriptHighlightKind Kind);

/// <summary>Colors of the code editor: its surface and the semantic syntax, diagnostic, breakpoint and execution colors (a light theme
/// matching the application's Brand.xaml surfaces).</summary>
internal static class ScriptEditorTheme
{
    static SolidColorBrush B(byte r, byte g, byte b) { var brush = new SolidColorBrush(Color.FromRgb(r, g, b)); brush.Freeze(); return brush; }
    public static readonly SolidColorBrush Background = B(0xFF, 0xFF, 0xFF), Text = B(0x1F, 0x2A, 0x37), LineNumbers = B(0x8A, 0x96, 0xA8), CurrentLine = B(0xF4, 0xF7, 0xFB),
        CurrentLineBorder = B(0xE6, 0xEB, 0xF2), Gutter = B(0xF3, 0xF5, 0xF9),
        Keyword = B(0x00, 0x33, 0xB3), TypeName = B(0x00, 0x7A, 0x7A), Procedure = B(0x79, 0x5E, 0x26), Member = B(0x6B, 0x3F, 0xA0),
        CharacterMember = B(0xB3, 0x4D, 0x00), Label = B(0x8A, 0x6D, 0x00), Number = B(0x09, 0x86, 0x58), String = B(0xA3, 0x15, 0x15),
        Comment = B(0x3B, 0x7F, 0x3B), Operator = B(0x55, 0x5F, 0x6D),
        Error = B(0xE5, 0x14, 0x00), Warning = B(0xD9, 0x8C, 0x00), Breakpoint = B(0xE5, 0x14, 0x00), DisabledBreakpoint = B(0x9A, 0xA5, 0xB1),
        TopFrame = B(0xFF, 0xF1, 0x9C), TopFrameArrow = B(0xF2, 0xC8, 0x00), CallerFrame = B(0xD9, 0xF2, 0xD9), CallerFrameArrow = B(0x3C, 0xA0, 0x5A),
        Bracket = B(0xDC, 0xE6, 0xF5), BracketBorder = B(0x9F, 0xB4, 0xD6);
}

/// <summary>Builds per-line highlighting from the SDK tree and classifies edited lines lexically until the next analysis.</summary>
internal static class ScriptHighlighting
{
    /// <summary>Highlight spans of every line of <paramref name="document"/> (whose text is the tree's text) from the SDK tokens and
    /// comment trivia; procedure names in declarations are <see cref="ScriptHighlightKind.Procedure"/>; members of variables declared
    /// <c>As Character</c> are <see cref="ScriptHighlightKind.CharacterMember"/>.</summary>
    public static void Build(ScriptSyntaxTree tree, ScriptOutline outline, TextDocument document, Dictionary<DocumentLine, IReadOnlyList<HighlightSpan>> lines)
    {
        var special = new Dictionary<ScriptToken, ScriptHighlightKind>(ReferenceEqualityComparer.Instance);
        var root = tree.Root;
        var moduleTypes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in ScriptSyntaxQueries.ModuleSymbols(root))
            if (s.Kind is ScriptSymbolKind.Variable or ScriptSymbolKind.Constant) moduleTypes.TryAdd(s.Name, s.TypeName);
        foreach (var member in root.Members)
        {
            if (member is not ProcedureDeclaration p) continue;
            special[p.Name] = ScriptHighlightKind.Procedure;
            var local = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in ScriptSyntaxQueries.ProcedureSymbols(p)) local.TryAdd(s.Name, s.TypeName);
            foreach (var node in p.DescendantsAndSelf())
            {
                if (node is not MemberAccessExpression m) continue;
                var target = m.Target ?? ScriptSyntaxQueries.EnclosingWith(m)?.Expression;
                if (target is not NameExpression n) continue;
                string? type = local.TryGetValue(n.Name.Text, out var t) ? t : moduleTypes.GetValueOrDefault(n.Name.Text);
                if (type is not null && ScriptSyntaxQueries.Same(type, "Character") && ScriptLanguage.CharacterMember(m.Member.Text) is not null)
                    special[m.Member] = ScriptHighlightKind.CharacterMember;
            }
        }

        DocumentLine? line = null;
        List<HighlightSpan>? spans = null;
        void Add(int offset, int length, ScriptHighlightKind kind)
        {
            if (length <= 0 || kind == ScriptHighlightKind.None || offset < 0 || offset >= document.TextLength) return;
            if (line is null || offset < line.Offset || offset > line.EndOffset)
            {
                line = document.GetLineByOffset(offset);
                if (!lines.TryGetValue(line, out var existing)) lines[line] = spans = [];
                else spans = (List<HighlightSpan>)existing;
            }
            spans!.Add(new HighlightSpan(offset - line.Offset, Math.Min(length, line.EndOffset - offset), kind));
        }

        foreach (var token in root.Tokens())
        {
            foreach (var trivia in token.LeadingTrivia)
                if (trivia.Kind is ScriptTriviaKind.Comment or ScriptTriviaKind.RemComment)
                    Add(trivia.Offset, trivia.Text.TrimEnd('\r', '\n').Length, ScriptHighlightKind.Comment);
            if (token.Kind is ScriptTokenKind.NewLine or ScriptTokenKind.EndOfFile) continue;
            var kind = special.TryGetValue(token, out var k) ? k : token.Class switch
            {
                ScriptTokenClass.Keyword => ScriptHighlightKind.Keyword,
                ScriptTokenClass.TypeName => ScriptHighlightKind.TypeName,
                ScriptTokenClass.Identifier => ScriptHighlightKind.Identifier,
                ScriptTokenClass.Member => ScriptHighlightKind.Member,
                ScriptTokenClass.Label => ScriptHighlightKind.Label,
                ScriptTokenClass.IntegerLiteral or ScriptTokenClass.FloatLiteral => ScriptHighlightKind.Number,
                ScriptTokenClass.StringLiteral => ScriptHighlightKind.String,
                ScriptTokenClass.Operator => ScriptHighlightKind.Operator,
                _ => ScriptHighlightKind.None,
            };
            Add(token.Offset, token.Text.Length, kind);
        }
    }

    static readonly HashSet<string> typeKeywords = new(StringComparer.OrdinalIgnoreCase) { "Boolean", "Byte", "Integer", "Long", "Single", "Double", "String" };

    /// <summary>A lexical classification of one line (keywords via the SDK <see cref="Keywords"/> table, strings, comments, numbers,
    /// operators). Presentation only, for lines edited since the last analysis.</summary>
    public static IReadOnlyList<HighlightSpan> Lexical(string text)
    {
        var spans = new List<HighlightSpan>();
        int i = 0;
        bool statementStart = true, afterDot = false;
        while (i < text.Length)
        {
            char c = text[i];
            if (c is ' ' or '\t' or '\r' or '\n') { i++; continue; }
            int start = i;
            if (c == '\'') { spans.Add(new(i, text.TrimEnd('\r', '\n').Length - i, ScriptHighlightKind.Comment)); break; }
            if (c == '"')
            {
                i++;
                while (i < text.Length) { if (text[i] == '"') { if (i + 1 < text.Length && text[i + 1] == '"') i += 2; else { i++; break; } } else i++; }
                spans.Add(new(start, i - start, ScriptHighlightKind.String));
                statementStart = afterDot = false;
                continue;
            }
            if (char.IsAsciiDigit(c) || c == '.' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]) && !afterDotIdentifier(text, i)
                || c == '&' && i + 1 < text.Length && text[i + 1] is 'H' or 'h' or 'O' or 'o' && i + 2 < text.Length && char.IsAsciiHexDigit(text[i + 2]))
            {
                i += c == '&' ? 2 : 1;
                while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '.' || (text[i] is '+' or '-' && text[i - 1] is 'E' or 'e'))) i++;
                spans.Add(new(start, i - start, ScriptHighlightKind.Number));
                statementStart = afterDot = false;
                continue;
            }
            if (char.IsAsciiLetter(c))
            {
                while (i < text.Length && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '_')) i++;
                if (i < text.Length && text[i] == '$') i++;
                string word = text[start..i];
                if (afterDot) spans.Add(new(start, i - start, ScriptHighlightKind.Member));
                else if (statementStart && word.Equals("Rem", StringComparison.OrdinalIgnoreCase) && (i == text.Length || text[i] is ' ' or '\t' or '\r' or '\n'))
                { spans.Add(new(start, text.TrimEnd('\r', '\n').Length - start, ScriptHighlightKind.Comment)); break; }
                else if (typeKeywords.Contains(word) || word.Equals("Character", StringComparison.OrdinalIgnoreCase) || word.Equals("Resource", StringComparison.OrdinalIgnoreCase))
                    spans.Add(new(start, i - start, ScriptHighlightKind.TypeName));
                else if (Keywords.Lookup(word) is not null) spans.Add(new(start, i - start, ScriptHighlightKind.Keyword));
                else spans.Add(new(start, i - start, ScriptHighlightKind.Identifier));
                statementStart = afterDot = false;
                continue;
            }
            i++;
            afterDot = c == '.';
            statementStart = c == ':';
            if (c != '_' && c != '.') spans.Add(new(start, 1, ScriptHighlightKind.Operator));
        }
        return spans;

        static bool afterDotIdentifier(string text, int dot) => dot > 0 && (char.IsAsciiLetterOrDigit(text[dot - 1]) || text[dot - 1] is ')' or '_');
    }
}

/// <summary>Applies <see cref="ScriptEditor.Spans"/> to the visual lines.</summary>
internal sealed class ScriptColorizer(ScriptEditor editor) : DocumentColorizingTransformer
{
    protected override void ColorizeLine(DocumentLine line)
    {
        var state = editor.Current;
        if (state is null || CurrentContext.Document != state.Text) return;
        foreach (var span in editor.Spans(state, line))
        {
            int start = line.Offset + span.Start, end = Math.Min(start + span.Length, line.EndOffset);
            if (end <= start) continue;
            var kind = span.Kind;
            ChangeLinePart(start, end, element =>
            {
                var brush = kind switch
                {
                    ScriptHighlightKind.Keyword => ScriptEditorTheme.Keyword,
                    ScriptHighlightKind.TypeName => ScriptEditorTheme.TypeName,
                    ScriptHighlightKind.Procedure => ScriptEditorTheme.Procedure,
                    ScriptHighlightKind.Member => ScriptEditorTheme.Member,
                    ScriptHighlightKind.CharacterMember => ScriptEditorTheme.CharacterMember,
                    ScriptHighlightKind.Label => ScriptEditorTheme.Label,
                    ScriptHighlightKind.Number => ScriptEditorTheme.Number,
                    ScriptHighlightKind.String => ScriptEditorTheme.String,
                    ScriptHighlightKind.Comment => ScriptEditorTheme.Comment,
                    ScriptHighlightKind.Operator => ScriptEditorTheme.Operator,
                    _ => null,
                };
                if (brush is not null) element.TextRunProperties.SetForegroundBrush(brush);
                var face = element.TextRunProperties.Typeface;
                if (kind is ScriptHighlightKind.Procedure or ScriptHighlightKind.Label)
                    element.TextRunProperties.SetTypeface(new Typeface(face.FontFamily, face.Style, FontWeights.Bold, face.Stretch));
                else if (kind == ScriptHighlightKind.Comment)
                    element.TextRunProperties.SetTypeface(new Typeface(face.FontFamily, FontStyles.Italic, face.Weight, face.Stretch));
            });
        }
    }
}

/// <summary>Wavy underlines of the diagnostics (errors red, warnings amber).</summary>
internal sealed class DiagnosticRenderer(ScriptEditor editor) : IBackgroundRenderer
{
    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        var state = editor.Current;
        if (state is null || !textView.VisualLinesValid || textView.Document != state.Text || state.Diagnostics.Count == 0) return;
        var visible = textView.VisualLines;
        if (visible.Count == 0) return;
        int viewStart = visible[0].FirstDocumentLine.Offset, viewEnd = visible[^1].LastDocumentLine.EndOffset;
        foreach (var marker in state.Diagnostics.FindOverlappingSegments(viewStart, viewEnd - viewStart).OrderBy(m => m.Diagnostic.IsError))
        {
            var pen = new Pen(marker.Diagnostic.IsError ? ScriptEditorTheme.Error : ScriptEditorTheme.Warning, 1);
            pen.Freeze();
            if (marker.Length == 0)
            {
                var location = state.Text.GetLocation(marker.StartOffset);
                var point = textView.GetVisualPosition(new ICSharpCode.AvalonEdit.TextViewPosition(location), VisualYPosition.LineBottom) - textView.ScrollOffset;
                Wave(drawingContext, pen, point.X, point.X + 6, point.Y - 1);
                continue;
            }
            foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, marker))
                Wave(drawingContext, pen, rect.Left, Math.Max(rect.Right, rect.Left + 4), rect.Bottom - 1);
        }
    }

    static void Wave(DrawingContext context, Pen pen, double left, double right, double y)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(left, y), false, false);
            bool up = true;
            for (double x = left + 2; x <= right + 0.01; x += 2, up = !up) g.LineTo(new Point(x, up ? y - 2 : y), true, false);
        }
        geometry.Freeze();
        context.DrawGeometry(null, pen, geometry);
    }
}

/// <summary>The background of the statement being executed (top frame) or of a caller's statement.</summary>
internal sealed class ExecutionRenderer(ScriptEditor editor) : IBackgroundRenderer
{
    public KnownLayer Layer => KnownLayer.Background;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        var state = editor.Current;
        if (state?.Execution is not { } span || textView.Document != state.Text) return;
        int length = state.Text.TextLength;
        int start = Math.Clamp(span.Start, 0, length), end = Math.Clamp(span.End, start, length);
        var builder = new BackgroundGeometryBuilder { AlignToWholePixels = true, CornerRadius = 2 };
        builder.AddSegment(textView, new TextSegment { StartOffset = start, Length = Math.Max(end - start, 0) });
        var geometry = builder.CreateGeometry();
        if (geometry is not null)
            drawingContext.DrawGeometry(state.ExecutionIsTop ? ScriptEditorTheme.TopFrame : ScriptEditorTheme.CallerFrame, null, geometry);
    }
}

/// <summary>Highlights the parenthesis at the caret and its partner on the same line (outside strings and comments).</summary>
internal sealed class BracketRenderer(ScriptEditor editor) : IBackgroundRenderer
{
    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (editor.BracketMatch is not var (a, b) || editor.Current is not { } state || textView.Document != state.Text) return;
        var builder = new BackgroundGeometryBuilder { CornerRadius = 1 };
        builder.AddSegment(textView, new TextSegment { StartOffset = a, Length = 1 });
        builder.AddSegment(textView, new TextSegment { StartOffset = b, Length = 1 });
        var geometry = builder.CreateGeometry();
        if (geometry is not null) drawingContext.DrawGeometry(ScriptEditorTheme.Bracket, new Pen(ScriptEditorTheme.BracketBorder, 1), geometry);
    }
}

/// <summary>The breakpoint gutter left of the line numbers: breakpoint glyphs, the execution arrow, and clicks that toggle breakpoints.</summary>
internal sealed class BreakpointMargin(ScriptEditor editor) : AbstractMargin
{
    const double GutterWidth = 18;

    protected override Size MeasureOverride(Size availableSize) => new(GutterWidth, 0);

    protected override void OnTextViewChanged(TextView oldTextView, TextView newTextView)
    {
        if (oldTextView is not null) { oldTextView.VisualLinesChanged -= Redraw; oldTextView.ScrollOffsetChanged -= Redraw; }
        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView is not null) { newTextView.VisualLinesChanged += Redraw; newTextView.ScrollOffsetChanged += Redraw; }
        InvalidateVisual();
    }

    void Redraw(object? sender, EventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext drawingContext)
    {
        drawingContext.DrawRectangle(ScriptEditorTheme.Gutter, null, new Rect(RenderSize));
        var view = TextView;
        var state = editor.Current;
        if (view is null || !view.VisualLinesValid || state is null || view.Document != state.Text) return;
        int executionLine = state.Execution is { } span && span.Start <= state.Text.TextLength ? state.Text.GetLineByOffset(Math.Max(0, span.Start)).LineNumber : -1;
        foreach (var visual in view.VisualLines)
        {
            int line = visual.FirstDocumentLine.LineNumber;
            double top = visual.VisualTop - view.VerticalOffset;
            double height = Math.Min(visual.Height, view.DefaultLineHeight + 2);
            var center = new Point(GutterWidth / 2, top + height / 2);
            double radius = Math.Max(3, Math.Min(height, GutterWidth) / 2 - 3);
            if (state.Breakpoints.TryGetValue(line, out var marker))
            {
                switch (marker.Glyph)
                {
                    case ScriptBreakpointGlyph.Bound:
                        drawingContext.DrawEllipse(ScriptEditorTheme.Breakpoint, new Pen(Brushes.White, 1), center, radius, radius);
                        break;
                    case ScriptBreakpointGlyph.Disabled:
                        drawingContext.DrawEllipse(null, new Pen(ScriptEditorTheme.DisabledBreakpoint, 1.5), center, radius - 0.5, radius - 0.5);
                        break;
                    default:
                        drawingContext.DrawEllipse(Brushes.White, new Pen(ScriptEditorTheme.Breakpoint, 1.5), center, radius - 0.5, radius - 0.5);
                        var warning = new StreamGeometry();
                        using (var g = warning.Open())
                        {
                            g.BeginFigure(new Point(center.X + radius - 3, center.Y + radius + 1), true, true);
                            g.LineTo(new Point(center.X + radius + 3, center.Y + radius + 1), true, false);
                            g.LineTo(new Point(center.X + radius, center.Y + radius - 5), true, false);
                        }
                        warning.Freeze();
                        drawingContext.DrawGeometry(ScriptEditorTheme.Warning, null, warning);
                        break;
                }
            }
            if (line == executionLine)
            {
                var arrow = new StreamGeometry();
                double h = Math.Max(5, radius);
                using (var g = arrow.Open())
                {
                    g.BeginFigure(new Point(center.X - h, center.Y - h / 2), true, true);
                    g.LineTo(new Point(center.X, center.Y - h / 2), true, false);
                    g.LineTo(new Point(center.X, center.Y - h), true, false);
                    g.LineTo(new Point(center.X + h, center.Y), true, false);
                    g.LineTo(new Point(center.X, center.Y + h), true, false);
                    g.LineTo(new Point(center.X, center.Y + h / 2), true, false);
                    g.LineTo(new Point(center.X - h, center.Y + h / 2), true, false);
                }
                arrow.Freeze();
                drawingContext.DrawGeometry(state.ExecutionIsTop ? ScriptEditorTheme.TopFrameArrow : ScriptEditorTheme.CallerFrameArrow, new Pen(ScriptEditorTheme.Text, 0.8), arrow);
            }
        }
    }

    int LineAt(Point position)
    {
        var view = TextView;
        if (view is null || !view.VisualLinesValid) return 0;
        var visual = view.GetVisualLineFromVisualTop(position.Y + view.VerticalOffset);
        return visual?.FirstDocumentLine.LineNumber ?? 0;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        int line = LineAt(e.GetPosition(this));
        if (line > 0 && editor.Current is not null) { editor.RequestBreakpointToggle(line); e.Handled = true; }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int line = LineAt(e.GetPosition(this));
        string? tip = editor.Current is { } state && state.Breakpoints.TryGetValue(line, out var marker) && !string.IsNullOrEmpty(marker.ToolTip) ? marker.ToolTip : null;
        if (!Equals(ToolTip, tip)) ToolTip = tip;
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters) => new PointHitTestResult(this, hitTestParameters.HitPoint);
}

/// <summary>Folding of procedures, record types and multi-line blocks from the SDK tree.</summary>
internal static class ScriptFoldings
{
    public static List<NewFolding> Create(ScriptSyntaxTree tree, TextDocument document)
    {
        var foldings = new List<NewFolding>();
        foreach (var node in tree.Root.DescendantsAndSelf())
        {
            if (node is not (ProcedureDeclaration or TypeDeclaration or BlockStatement)) continue;
            var span = node.Span;
            if (span.EndLine <= span.StartLine || span.End > document.TextLength) continue;
            int start = document.GetLineByNumber(span.StartLine).EndOffset;
            if (span.End <= start) continue;
            foldings.Add(new NewFolding(start, span.End) { Name = "…" });
        }
        foldings.Sort((a, b) => a.StartOffset.CompareTo(b.StartOffset));
        return foldings;
    }
}

/// <summary>Auto-indent on Enter: keeps the previous line's indentation and adds one level after a line that opens a block. Never
/// re-indents other lines.</summary>
public sealed class ScriptIndentationStrategy(Func<string> indentUnit) : IIndentationStrategy
{
    static readonly string[] openers = ["Sub", "Function", "For", "Do", "While", "With", "Parallel", "Branch", "Case", "Else", "Type"];

    public void IndentLine(TextDocument document, DocumentLine line)
    {
        var previous = line.PreviousLine;
        if (previous is null) return;
        string text = document.GetText(previous);
        int indent = 0;
        while (indent < text.Length && text[indent] is ' ' or '\t') indent++;
        string indentation = text[..indent];
        if (OpensBlock(text[indent..])) indentation += indentUnit();
        var existing = TextUtilities.GetWhitespaceAfter(document, line.Offset);
        document.Replace(existing.Offset, existing.Length, indentation, OffsetChangeMappingType.RemoveAndInsert);
    }

    public void IndentLines(TextDocument document, int beginLine, int endLine) { }

    /// <summary>A lexical check of the first words: <c>[Public|Private] Sub/Function</c>, <c>[Private] Type</c>, <c>For</c>, <c>Do</c>,
    /// <c>While</c>, <c>With</c>, <c>Select Case</c>, <c>Case</c>, <c>Parallel</c>, <c>Branch</c>, <c>Else</c>, and <c>If</c>/<c>ElseIf</c>
    /// lines that end with <c>Then</c>.</summary>
    public static bool OpensBlock(string line)
    {
        int quote = -1;
        bool inString = false;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '"') inString = !inString;
            else if (line[i] == '\'' && !inString) { quote = i; break; }
        }
        string code = (quote >= 0 ? line[..quote] : line).Trim();
        if (code.Length == 0) return false;
        var words = code.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        int w = 0;
        if (words[0].Equals("Public", StringComparison.OrdinalIgnoreCase) || words[0].Equals("Private", StringComparison.OrdinalIgnoreCase)) w = 1;
        if (w >= words.Length) return false;
        string first = words[w];
        if (first.Equals("If", StringComparison.OrdinalIgnoreCase) || first.Equals("ElseIf", StringComparison.OrdinalIgnoreCase))
            return words[^1].Equals("Then", StringComparison.OrdinalIgnoreCase);
        if (first.Equals("Select", StringComparison.OrdinalIgnoreCase)) return true;
        if (first.Equals("Dim", StringComparison.OrdinalIgnoreCase)) return false;
        if (first.Equals("Type", StringComparison.OrdinalIgnoreCase) && words.Length == w + 2) return true;
        return openers.Any(o => o != "Type" && first.Equals(o, StringComparison.OrdinalIgnoreCase)) && !code.Contains(':');
    }
}

public sealed partial class ScriptEditor
{
    ToolTip? hoverToolTip;

    /// <summary>The offsets of the parenthesis pair at the caret, or null.</summary>
    internal (int, int)? BracketMatch { get; private set; }

    void UpdateBracketMatch()
    {
        var previous = BracketMatch;
        BracketMatch = current is null ? null : FindBracketMatch(current.Text, CaretOffset);
        if (previous != BracketMatch) Editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
    }

    /// <summary>The parenthesis before or at the caret and its partner on the same line, skipping strings and comments.</summary>
    internal static (int, int)? FindBracketMatch(TextDocument document, int caret)
    {
        var line = document.GetLineByOffset(caret);
        string text = document.GetText(line);
        var code = new bool[text.Length];
        bool inString = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inString) { if (c == '"') inString = false; continue; }
            if (c == '"') { inString = true; continue; }
            if (c == '\'') break;
            code[i] = c is '(' or ')';
        }
        int column = caret - line.Offset;
        foreach (int at in new[] { column - 1, column })
        {
            if (at < 0 || at >= text.Length || !code[at]) continue;
            int direction = text[at] == '(' ? 1 : -1, depth = 0;
            for (int i = at; i >= 0 && i < text.Length; i += direction)
            {
                if (!code[i]) continue;
                depth += text[i] == '(' ? direction : -direction;
                if (depth == 0) return (line.Offset + Math.Min(at, i), line.Offset + Math.Max(at, i));
            }
        }
        return null;
    }

    void OnMouseHover(object sender, MouseEventArgs e)
    {
        if (current is null) return;
        var view = Editor.TextArea.TextView;
        var position = view.GetPositionFloor(e.GetPosition(view) + view.ScrollOffset);
        if (position is null) return;
        int offset = current.Text.GetOffset(position.Value.Location);
        var diagnostics = DiagnosticsAt(offset);
        if (diagnostics.Count == 0) return;
        var panel = new StackPanel { MaxWidth = 520 };
        foreach (var d in diagnostics)
        {
            var row = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) };
            row.Inlines.Add(new System.Windows.Documents.Run((d.IsError ? "error " : "warning ") + d.Code) { FontWeight = FontWeights.SemiBold, Foreground = d.IsError ? ScriptEditorTheme.Error : ScriptEditorTheme.Warning });
            row.Inlines.Add(new System.Windows.Documents.Run($"  ({d.Span.StartLine}:{d.Span.StartColumn})  {d.Message}"));
            panel.Children.Add(row);
        }
        CloseHoverToolTip();
        hoverToolTip = new ToolTip { Content = panel, PlacementTarget = view, Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse, IsOpen = true };
        e.Handled = true;
    }

    void CloseHoverToolTip()
    {
        if (hoverToolTip is null) return;
        hoverToolTip.IsOpen = false;
        hoverToolTip = null;
    }
}

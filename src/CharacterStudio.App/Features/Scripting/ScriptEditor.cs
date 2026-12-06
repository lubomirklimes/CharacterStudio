using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using CharacterRuntime.Script;
using CharacterRuntime.Script.Syntax;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Folding;
using ICSharpCode.AvalonEdit.Search;

namespace CharacterStudio.App;

/// <summary>Lines numbered after <see cref="Line"/> (1-based, in the numbering before the change) moved by <see cref="Delta"/>; for a
/// negative delta the lines <see cref="Line"/>+1 … <see cref="Line"/>−<see cref="Delta"/> were removed (merged into <see cref="Line"/>).</summary>
public sealed class ScriptLinesChangedEventArgs(int line, int delta) : EventArgs
{
    public int Line { get; } = line;
    public int Delta { get; } = delta;
}

/// <summary>
/// The CharacterScript source editor: an AvalonEdit <see cref="TextEditor"/> with SDK-based highlighting, diagnostics squiggles, a
/// breakpoint and execution gutter, folding of procedures and blocks, find/replace, go to line, comment toggling, zoom, completion and
/// parameter info. One AvalonEdit <see cref="TextDocument"/> is kept per <see cref="ScriptDocument"/> (so undo history survives switching
/// documents) and synchronized both ways with <see cref="ScriptDocument.Text"/>. Analysis results are shown only for the document
/// version they were made from: SDK offsets equal editor offsets for the same text (no byte-order mark in either).
/// </summary>
public sealed partial class ScriptEditor : UserControl
{
    readonly ConditionalWeakTable<ScriptDocument, DocumentState> states = new();
    readonly BreakpointMargin breakpointMargin;
    readonly ScriptColorizer colorizer;
    FoldingManager? foldings;
    ScriptDocument? document;
    DocumentState? current;
    bool synchronizing;

    public ScriptEditor()
    {
        Editor = new TextEditor
        {
            ShowLineNumbers = true,
            WordWrap = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = ScriptEditorTheme.Background,
            Foreground = ScriptEditorTheme.Text,
            LineNumbersForeground = ScriptEditorTheme.LineNumbers,
            Document = new TextDocument { },
        };
        Editor.Options.HighlightCurrentLine = true;
        Editor.Options.ConvertTabsToSpaces = true;
        Editor.Options.IndentationSize = 4;
        Editor.Options.EnableHyperlinks = false;
        Editor.Options.EnableEmailHyperlinks = false;
        Editor.Options.EnableRectangularSelection = true;
        Editor.Options.AllowScrollBelowDocument = false;
        Editor.TextArea.TextView.CurrentLineBackground = ScriptEditorTheme.CurrentLine;
        Editor.TextArea.TextView.CurrentLineBorder = new Pen(ScriptEditorTheme.CurrentLineBorder, 1);
        Editor.TextArea.IndentationStrategy = new ScriptIndentationStrategy(() => Editor.Options.IndentationString);
        Editor.SetBinding(FontSizeProperty, new Binding(nameof(FontSize)) { Source = this });
        Editor.SetBinding(FontFamilyProperty, new Binding(nameof(FontFamily)) { Source = this });
        FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New");
        FontSize = 13;

        colorizer = new ScriptColorizer(this);
        Editor.TextArea.TextView.LineTransformers.Add(colorizer);
        Editor.TextArea.TextView.BackgroundRenderers.Add(new ExecutionRenderer(this));
        Editor.TextArea.TextView.BackgroundRenderers.Add(new DiagnosticRenderer(this));
        Editor.TextArea.TextView.BackgroundRenderers.Add(new BracketRenderer(this));
        breakpointMargin = new BreakpointMargin(this);
        Editor.TextArea.LeftMargins.Insert(0, breakpointMargin);
        SearchPanel = SearchPanel.Install(Editor);

        replaceBar = new ReplaceBar(this);
        var layout = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(replaceBar, Dock.Top);
        layout.Children.Add(replaceBar);
        layout.Children.Add(Editor);
        Content = layout;

        Editor.TextArea.PreviewKeyDown += OnPreviewKeyDown;
        Editor.PreviewMouseWheel += OnPreviewMouseWheel;
        Editor.TextArea.TextEntering += OnTextEntering;
        Editor.TextArea.TextEntered += OnTextEntered;
        Editor.TextArea.Caret.PositionChanged += (_, _) => { UpdateBracketMatch(); CaretMoved?.Invoke(this, EventArgs.Empty); };
        Editor.TextArea.TextView.MouseHover += OnMouseHover;
        Editor.TextArea.TextView.MouseHoverStopped += (_, _) => CloseHoverToolTip();
        Editor.TextArea.TextView.MouseLeave += (_, _) => CloseHoverToolTip();
        Editor.TextArea.TextView.PreviewMouseRightButtonDown += OnTextRightButtonDown;
        Editor.ContextMenu = CreateContextMenu();
        ShowEmpty();
    }

    // ───────────────────────────── context menu ─────────────────────────────

    readonly List<RelayCommand> menuCommands = [];

    /// <summary>The code's context menu: the editor's existing commands with their shortcuts (no command exists only here).</summary>
    ContextMenu CreateContextMenu()
    {
        var menu = new ContextMenu { Name = "ScriptEditorContextMenu" };
        AutomationPropertiesName(menu, "Code commands");
        MenuItem Routed(RoutedUICommand command, string header) =>
            new() { Header = header, Command = command, CommandTarget = Editor.TextArea };   // the gesture text comes from the routed command
        MenuItem Item(string header, string gesture, Action action, Func<bool> enabled)
        {
            var command = new RelayCommand(action, enabled);
            menuCommands.Add(command);
            return new MenuItem { Header = header, InputGestureText = gesture, Command = command };
        }
        bool HasText() => current is not null;
        bool CanEdit() => current is not null && !Editor.IsReadOnly;

        menu.Items.Add(Routed(ApplicationCommands.Cut, "Cu_t"));
        menu.Items.Add(Routed(ApplicationCommands.Copy, "_Copy"));
        menu.Items.Add(Routed(ApplicationCommands.Paste, "_Paste"));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("_Find…", "Ctrl+F", ShowFind, HasText));
        menu.Items.Add(Item("_Replace…", "Ctrl+H", ShowReplace, CanEdit));
        menu.Items.Add(Item("Go to _Line…", "Ctrl+G", ShowGoToLine, HasText));
        menu.Items.Add(Item("Go to _Definition", "F12", () => GoToDefinition(), HasText));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Complete _Word", "Ctrl+Space", () => ShowCompletion(explicitRequest: true), CanEdit));
        menu.Items.Add(Item("Parameter _Info", "Ctrl+Shift+Space", () => ShowParameterInfo(), HasText));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Toggle Co_mment", "Ctrl+/", ToggleComment, CanEdit));
        menu.Items.Add(Item("Comment _Selection", "Ctrl+K, Ctrl+C", CommentSelection, CanEdit));
        menu.Items.Add(Item("_Uncomment Selection", "Ctrl+K, Ctrl+U", UncommentSelection, CanEdit));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Toggle _Breakpoint", "F9", ToggleBreakpointAtCaret, HasText));
        menu.Items.Add(Item("Zoom In", "Ctrl+Plus", () => Zoom(+1), () => true));
        menu.Items.Add(Item("Zoom Out", "Ctrl+Minus", () => Zoom(-1), () => true));
        menu.Opened += (_, _) => { foreach (var c in menuCommands) c.Refresh(); };
        return menu;

        static void AutomationPropertiesName(DependencyObject d, string name) => System.Windows.Automation.AutomationProperties.SetName(d, name);
    }

    /// <summary>The code's context menu (its items run the editor's existing commands).</summary>
    public ContextMenu CodeContextMenu => Editor.ContextMenu;

    /// <summary>A right click outside the selection moves the caret there first, so Go to Definition, Parameter Info and Toggle Breakpoint
    /// of the context menu act on the clicked position.</summary>
    void OnTextRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (current is null || Editor.GetPositionFromPoint(e.GetPosition(Editor)) is not { } position) return;
        int offset = current.Text.GetOffset(position.Location);
        var selection = Editor.TextArea.Selection;
        if (!selection.IsEmpty && selection.SurroundingSegment.Offset <= offset && offset <= selection.SurroundingSegment.EndOffset) return;
        Editor.TextArea.ClearSelection();
        Editor.TextArea.Caret.Position = position;
    }

    /// <summary>The AvalonEdit control (exposed for focus and advanced hosting; edit text through <see cref="Document"/>).</summary>
    public TextEditor Editor { get; }
    public SearchPanel SearchPanel { get; }

    /// <summary>The 1-based gutter line of a breakpoint glyph click (F9 is handled by the workspace).</summary>
    public event EventHandler<int>? BreakpointToggleRequested;
    /// <summary>Raised after a zoom gesture changed <see cref="Control.FontSize"/> (Ctrl+wheel, Ctrl+Plus, Ctrl+Minus).</summary>
    public event EventHandler<double>? FontSizeChanged;
    /// <summary>Raised for every edit of the shown document that inserts or removes line ends.</summary>
    public event EventHandler<ScriptLinesChangedEventArgs>? LinesChanged;
    /// <summary>Short messages for the workspace status line (e.g. "No definition found").</summary>
    public event EventHandler<string>? StatusMessage;
    public event EventHandler? CaretMoved;

    /// <summary>Supplies the characters and interfaces completion may offer (called when completion opens).</summary>
    public Func<ScriptCompletionContext?>? CompletionSource { get; set; }

    /// <summary>The shown document; null shows an empty read-only editor.</summary>
    public ScriptDocument? Document
    {
        get => document;
        set
        {
            if (ReferenceEquals(document, value)) return;
            CloseCompletion();
            if (document is not null) document.PropertyChanged -= OnDocumentPropertyChanged;
            SaveFoldings();
            document = value;
            if (value is null) { ShowEmpty(); return; }
            var state = State(value);
            if (state.Text.Text != value.Text) { synchronizing = true; try { state.Text.Text = value.Text; } finally { synchronizing = false; } }
            current = state;
            Editor.Document = state.Text;
            Editor.IsReadOnly = readOnly;
            foldings = FoldingManager.Install(Editor.TextArea);
            ApplyFoldings(state);
            value.PropertyChanged += OnDocumentPropertyChanged;
            breakpointMargin.InvalidateVisual();
            Editor.TextArea.TextView.Redraw();
        }
    }

    bool readOnly;
    /// <summary>The text cannot be edited (the workspace sets it while a debug session runs).</summary>
    public bool IsReadOnly
    {
        get => readOnly;
        set { readOnly = value; if (document is not null) Editor.IsReadOnly = value; }
    }

    /// <summary>Spaces per indentation level (Tab inserts spaces).</summary>
    public int TabWidth
    {
        get => Editor.Options.IndentationSize;
        set { Editor.Options.IndentationSize = Math.Clamp(value, 1, 16); Editor.Options.ConvertTabsToSpaces = true; }
    }

    public int CaretOffset => Editor.TextArea.Caret.Offset;
    /// <summary>The 1-based caret line.</summary>
    public int CaretLine => Editor.TextArea.Caret.Line;
    /// <summary>The 1-based caret column.</summary>
    public int CaretColumn => Editor.TextArea.Caret.Column;

    /// <summary>The latest analysis shown for the current document (null when none matched its version yet).</summary>
    public ScriptAnalysisResult? Analysis => current?.Analysis;
    /// <summary>The outline of <see cref="Analysis"/>.</summary>
    public ScriptOutline Outline => current?.Outline ?? ScriptOutline.Empty;

    void ShowEmpty()
    {
        current = null;
        Editor.Document = new TextDocument();
        Editor.IsReadOnly = true;
        breakpointMargin.InvalidateVisual();
    }

    DocumentState State(ScriptDocument doc) => states.GetValue(doc, d =>
    {
        var state = new DocumentState(new TextDocument(d.Text));
        state.Text.UndoStack.ClearAll();
        state.Text.Changing += (_, e) => OnChanging(state, e);
        state.Text.Changed += (_, e) => OnChanged(state, e);
        state.Text.TextChanged += (_, _) => OnTextChanged(d, state);
        return state;
    });

    void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (synchronizing || e.PropertyName != nameof(ScriptDocument.Text) || sender is not ScriptDocument doc || current is null) return;
        if (current.Text.Text == doc.Text) return;
        synchronizing = true;
        try { current.Text.Text = doc.Text; } finally { synchronizing = false; }
    }

    void OnTextChanged(ScriptDocument doc, DocumentState state)
    {
        if (synchronizing) return;
        synchronizing = true;
        try { doc.Text = state.Text.Text; } finally { synchronizing = false; }
    }

    int pendingLine, pendingRemoved;
    bool pendingAtLineStart;

    void OnChanging(DocumentState state, DocumentChangeEventArgs e)
    {
        var doc = state.Text;
        var first = doc.GetLineByOffset(e.Offset);
        var last = doc.GetLineByOffset(Math.Min(doc.TextLength, e.Offset + e.RemovalLength));
        for (var line = first; line is not null; line = line.NextLine)
        {
            state.Lines.Remove(line);
            if (line == last) break;
        }
        if (!ReferenceEquals(state, current)) return;
        pendingLine = first.LineNumber;
        pendingRemoved = last.LineNumber - first.LineNumber;
        pendingAtLineStart = e.Offset == first.Offset;
    }

    void OnChanged(DocumentState state, DocumentChangeEventArgs e)
    {
        if (!ReferenceEquals(state, current)) return;
        int inserted = Count(e.InsertedText.Text, '\n');
        int delta = inserted - pendingRemoved;
        if (delta == 0) return;
        // whole lines inserted or removed at a line start move the line itself
        bool wholeLines = pendingAtLineStart
            && (e.InsertionLength == 0 || e.InsertedText.Text.EndsWith('\n'))
            && (e.RemovalLength == 0 || e.RemovedText.Text.EndsWith('\n'));
        LinesChanged?.Invoke(this, new ScriptLinesChangedEventArgs(wholeLines ? pendingLine - 1 : pendingLine, delta));
    }

    static int Count(string text, char c) { int n = 0; foreach (char x in text) if (x == c) n++; return n; }

    // ───────────────────────────── analysis ─────────────────────────────

    /// <summary>Shows an analysis: highlighting from the SDK tokens, diagnostics squiggles and folding. Ignored when the result is not
    /// for the document's current version (the previous markers stay until a current analysis arrives).</summary>
    public void ShowAnalysis(ScriptAnalysisResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Version != result.Document.Version) return;
        var state = State(result.Document);
        if (state.Text.TextLength != result.Text.Length) return;
        state.Analysis = result;
        state.Outline = ScriptOutline.From(result);
        state.Lines.Clear();
        if (result.Tree is not null) ScriptHighlighting.Build(result.Tree, state.Outline, state.Text, state.Lines);
        state.Diagnostics.Clear();
        foreach (var d in result.Diagnostics)
        {
            int start = Math.Clamp(d.Span.Start, 0, state.Text.TextLength), end = Math.Clamp(d.Span.End, start, state.Text.TextLength);
            if (end == start && start < state.Text.TextLength && state.Text.GetCharAt(start) is not ('\r' or '\n')) end = start + 1;
            state.Diagnostics.Add(new ScriptDiagnosticMarker(d) { StartOffset = start, Length = end - start });
        }
        // without a tree the existing foldings stay (their offsets follow the edits)
        if (result.Tree is not null) state.Foldings = ScriptFoldings.Create(result.Tree, state.Text);
        if (ReferenceEquals(state, current))
        {
            if (result.Tree is not null) ApplyFoldings(state);
            Editor.TextArea.TextView.Redraw();
        }
    }

    /// <summary>The diagnostics markers of the shown document (offsets follow later edits).</summary>
    public IReadOnlyList<ScriptDiagnosticMarker> DiagnosticMarkers => current is null ? [] : [.. current.Diagnostics];

    /// <summary>All diagnostics whose marker covers the offset (a marker also covers its end offset).</summary>
    public IReadOnlyList<ScriptDiagnostic> DiagnosticsAt(int offset) =>
        current is null ? [] : [.. current.Diagnostics.Where(m => m.StartOffset <= offset && offset <= m.EndOffset).Select(m => m.Diagnostic)];

    /// <summary>The highlighting kind at an offset of the shown document (SDK tokens; the lexical fallback on lines edited since).</summary>
    public ScriptHighlightKind HighlightKindAt(int offset)
    {
        if (current is null || offset < 0 || offset >= current.Text.TextLength) return ScriptHighlightKind.None;
        var line = current.Text.GetLineByOffset(offset);
        int column = offset - line.Offset;
        foreach (var span in Spans(current, line))
            if (span.Start <= column && column < span.Start + span.Length) return span.Kind;
        return ScriptHighlightKind.None;
    }

    internal IReadOnlyList<HighlightSpan> Spans(DocumentState state, DocumentLine line) =>
        state.Lines.TryGetValue(line, out var spans) ? spans : ScriptHighlighting.Lexical(state.Text.GetText(line));

    internal DocumentState? Current => current;

    /// <summary>The folding sections of the shown document.</summary>
    public IReadOnlyList<FoldingSection> Foldings => foldings is null ? [] : [.. foldings.AllFoldings];

    void SaveFoldings()
    {
        if (foldings is null) return;
        if (current is not null)
        {
            // the sections followed the edits since the last analysis: keep their current offsets and collapsed state
            current.Foldings = [.. foldings.AllFoldings.Select(f => new NewFolding(f.StartOffset, f.EndOffset) { Name = f.Title })];
            current.Collapsed = [.. foldings.AllFoldings.Where(f => f.IsFolded).Select(f => f.StartOffset)];
        }
        FoldingManager.Uninstall(foldings);
        foldings = null;
    }

    void ApplyFoldings(DocumentState state)
    {
        if (foldings is null) return;
        var collapsed = foldings.AllFoldings.Where(f => f.IsFolded).Select(f => f.StartOffset).ToHashSet();
        collapsed.UnionWith(state.Collapsed);
        state.Collapsed = [];
        foreach (var f in state.Foldings) f.DefaultClosed = collapsed.Contains(f.StartOffset);
        foldings.UpdateFoldings(state.Foldings.Where(f => f.EndOffset <= state.Text.TextLength), -1);
    }

    // ───────────────────────────── breakpoints and execution ─────────────────────────────

    /// <summary>The breakpoint glyphs of the shown document's gutter.</summary>
    public void SetBreakpointMarkers(IReadOnlyList<ScriptBreakpointMarker> markers)
    {
        if (current is null) return;
        current.Breakpoints = markers?.GroupBy(m => m.Line).ToDictionary(g => g.Key, g => g.Last()) ?? [];
        breakpointMargin.InvalidateVisual();
    }

    /// <summary>The breakpoint glyphs shown (by 1-based line).</summary>
    public IReadOnlyDictionary<int, ScriptBreakpointMarker> BreakpointMarkers => current?.Breakpoints ?? [];

    internal void RequestBreakpointToggle(int line) => BreakpointToggleRequested?.Invoke(this, line);

    /// <summary>Raises <see cref="BreakpointToggleRequested"/> for the caret line (the workspace's F9).</summary>
    public void ToggleBreakpointAtCaret() { if (current is not null) RequestBreakpointToggle(CaretLine); }

    /// <summary>Marks the statement being executed (top frame: yellow) or a caller's call statement (green) in the shown document;
    /// null clears. The span is from the execution snapshot (the editor is read-only while a session runs).</summary>
    public void SetExecutionMarker(SourceSpan? span, bool isTopFrame)
    {
        if (current is null) return;
        current.Execution = span;
        current.ExecutionIsTop = isTopFrame;
        breakpointMargin.InvalidateVisual();
        Editor.TextArea.TextView.InvalidateLayer(ICSharpCode.AvalonEdit.Rendering.KnownLayer.Background);
    }

    public SourceSpan? ExecutionMarker => current?.Execution;

    /// <summary>Scrolls to a span, moves the caret to its start and optionally selects it.</summary>
    public void Reveal(SourceSpan span, bool select)
    {
        if (current is null) return;
        int length = current.Text.TextLength;
        int start = Math.Clamp(span.Start, 0, length), end = Math.Clamp(span.End, start, length);
        if (select) Editor.Select(start, end - start);
        else Editor.TextArea.ClearSelection();
        Editor.TextArea.Caret.Offset = start;
        var location = current.Text.GetLocation(start);
        Editor.ScrollTo(location.Line, location.Column);
        Editor.TextArea.Caret.BringCaretToView();
    }

    /// <summary>Moves the caret to the start of a 1-based line (clamped) and scrolls it into view.</summary>
    public void GoToLine(int line)
    {
        if (current is null) return;
        var target = current.Text.GetLineByNumber(Math.Clamp(line, 1, current.Text.LineCount));
        Editor.TextArea.ClearSelection();
        Editor.TextArea.Caret.Offset = target.Offset;
        Editor.ScrollToLine(target.LineNumber);
        Editor.TextArea.Caret.BringCaretToView();
        Editor.TextArea.Focus();
    }

    /// <summary>Go to Definition (F12): navigates to the declaration of the name at the caret, using the current analysis.</summary>
    public bool GoToDefinition()
    {
        if (current is null || document is null) return false;
        if (current.Analysis is null || current.Analysis.Version != document.Version)
        {
            StatusMessage?.Invoke(this, "Go to Definition: the analysis of the current text is not ready yet.");
            return false;
        }
        // the SDK semantic model resolves the name with the binder's scopes and case rules (CharacterScript.md §16.7)
        if (current.Analysis.Semantic?.SymbolAt(CaretOffset) is { } resolved)
        {
            if (resolved.Declaration is { } declaration) { Reveal(declaration, true); return true; }
            StatusMessage?.Invoke(this, $"Go to Definition: {resolved.Signature} is part of the language and has no declaration in the script.");
            return false;
        }
        // incomplete text: the semantic model has only the lines that parsed; the syntax outline is the fallback
        var symbol = current.Analysis.Semantic is { IsComplete: true } ? null : current.Outline.DefinitionAt(CaretOffset);
        if (symbol is null)
        {
            StatusMessage?.Invoke(this, "Go to Definition: no declaration found for the name at the caret.");
            return false;
        }
        Reveal(symbol.NameSpan, true);
        return true;
    }

    // ───────────────────────────── input ─────────────────────────────

    bool chordPending;

    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        bool ctrl = modifiers == ModifierKeys.Control, ctrlShift = modifiers == (ModifierKeys.Control | ModifierKeys.Shift);
        if (chordPending)
        {
            chordPending = false;
            if (ctrl && key == Key.C) { CommentSelection(); e.Handled = true; return; }
            if (ctrl && key == Key.U) { UncommentSelection(); e.Handled = true; return; }
            if (key is Key.LeftCtrl or Key.RightCtrl) { chordPending = true; return; }
        }
        switch (key)
        {
            case Key.K when ctrl: chordPending = true; e.Handled = true; break;
            case Key.Oem2 when ctrl: ToggleComment(); e.Handled = true; break; // Ctrl+/
            case Key.H when ctrl: ShowReplace(); e.Handled = true; break;
            case Key.G when ctrl: ShowGoToLine(); e.Handled = true; break;
            case Key.F12 when modifiers == ModifierKeys.None: GoToDefinition(); e.Handled = true; break;
            case Key.Space when ctrl: ShowCompletion(explicitRequest: true); e.Handled = true; break;
            case Key.Space when ctrlShift: ShowParameterInfo(); e.Handled = true; break;
            case Key.OemPlus or Key.Add when ctrl || ctrlShift: Zoom(+1); e.Handled = true; break;
            case Key.OemMinus or Key.Subtract when ctrl: Zoom(-1); e.Handled = true; break;
            case Key.Escape when replaceBar.IsVisible: replaceBar.Hide(); e.Handled = true; break;
        }
    }

    void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        Zoom(e.Delta > 0 ? +1 : -1);
        e.Handled = true;
    }

    /// <summary>The zoom range; <see cref="ScriptSettings"/> keeps the same range for the persisted size.</summary>
    public const double MinimumFontSize = 6, MaximumFontSize = 48;

    /// <summary>Changes the font size by <paramref name="steps"/> points (clamped) and raises <see cref="FontSizeChanged"/>.</summary>
    public void Zoom(int steps)
    {
        double size = Math.Clamp(Math.Round(FontSize) + steps, MinimumFontSize, MaximumFontSize);
        if (size == FontSize) return;
        FontSize = size;
        FontSizeChanged?.Invoke(this, size);
    }

    // ───────────────────────────── comments ─────────────────────────────

    /// <summary>Comments the selected lines (or the caret line) with <c>'</c> at their common indentation.</summary>
    public void CommentSelection() => EditLines(comment: true);
    /// <summary>Removes one leading <c>'</c> comment mark (and one space after it) from the selected lines.</summary>
    public void UncommentSelection() => EditLines(comment: false);
    /// <summary>Uncomments when every non-blank selected line is a <c>'</c> comment, else comments.</summary>
    public void ToggleComment()
    {
        if (current is null) return;
        var lines = SelectedLines();
        bool allCommented = lines.Where(l => !IsBlank(l)).All(l => current.Text.GetText(l).TrimStart(' ', '\t').StartsWith('\''));
        EditLines(comment: !allCommented || lines.All(IsBlank));
    }

    bool IsBlank(DocumentLine line) => string.IsNullOrWhiteSpace(current!.Text.GetText(line));

    List<DocumentLine> SelectedLines()
    {
        var doc = current!.Text;
        var selection = Editor.TextArea.Selection;
        int startOffset = selection.IsEmpty ? CaretOffset : selection.SurroundingSegment.Offset;
        int endOffset = selection.IsEmpty ? CaretOffset : selection.SurroundingSegment.EndOffset;
        var first = doc.GetLineByOffset(startOffset);
        var last = doc.GetLineByOffset(endOffset);
        if (!selection.IsEmpty && last != first && endOffset == last.Offset) last = last.PreviousLine;
        var lines = new List<DocumentLine>();
        for (var l = first; l is not null; l = l.NextLine) { lines.Add(l); if (l == last) break; }
        return lines;
    }

    void EditLines(bool comment)
    {
        if (current is null || Editor.IsReadOnly) return;
        var doc = current.Text;
        var lines = SelectedLines();
        var content = lines.Where(l => !IsBlank(l)).ToList();
        if (content.Count == 0) return;
        doc.BeginUpdate();
        try
        {
            if (comment)
            {
                int indent = content.Min(l => Indentation(doc.GetText(l)));
                foreach (var l in content) doc.Insert(l.Offset + indent, "' ");
            }
            else
            {
                foreach (var l in content)
                {
                    string text = doc.GetText(l);
                    int i = Indentation(text);
                    if (i >= text.Length || text[i] != '\'') continue;
                    doc.Remove(l.Offset + i, i + 1 < text.Length && text[i + 1] == ' ' ? 2 : 1);
                }
            }
        }
        finally { doc.EndUpdate(); }
    }

    static int Indentation(string text) { int i = 0; while (i < text.Length && text[i] is ' ' or '\t') i++; return i; }
}

/// <summary>Per-document editor state: the AvalonEdit document (with its undo history), the highlighting and diagnostics of the latest
/// matching analysis, folding, breakpoint glyphs and the execution marker.</summary>
internal sealed class DocumentState
{
    public DocumentState(TextDocument text)
    {
        Text = text;
        Diagnostics = new TextSegmentCollection<ScriptDiagnosticMarker>(text);
    }

    public TextDocument Text { get; }
    public TextSegmentCollection<ScriptDiagnosticMarker> Diagnostics { get; }
    public Dictionary<DocumentLine, IReadOnlyList<HighlightSpan>> Lines { get; } = new(ReferenceEqualityComparer.Instance);
    public ScriptAnalysisResult? Analysis;
    public ScriptOutline Outline = ScriptOutline.Empty;
    public List<NewFolding> Foldings = [];
    public HashSet<int> Collapsed = [];
    public Dictionary<int, ScriptBreakpointMarker> Breakpoints = [];
    public SourceSpan? Execution;
    public bool ExecutionIsTop = true;
}

/// <summary>A diagnostics squiggle: its offsets follow edits until the next analysis replaces it.</summary>
public sealed class ScriptDiagnosticMarker(ScriptDiagnostic diagnostic) : TextSegment
{
    public ScriptDiagnostic Diagnostic { get; } = diagnostic;
}

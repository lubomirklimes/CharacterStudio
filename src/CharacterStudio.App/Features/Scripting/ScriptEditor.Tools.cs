using System.ComponentModel;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;

namespace CharacterStudio.App;

public sealed partial class ScriptEditor
{
    readonly ReplaceBar replaceBar;
    CompletionWindow? completionWindow;
    ScriptCompletionContextKind completionKind;
    OverloadInsightWindow? insightWindow;
    SignatureProvider? insightProvider;

    // ───────────────────────────── find / replace / go to line ─────────────────────────────

    /// <summary>Opens the AvalonEdit find panel (Ctrl+F).</summary>
    public void ShowFind()
    {
        if (!Editor.TextArea.Selection.IsEmpty && !Editor.TextArea.Selection.IsMultiline) SearchPanel.SearchPattern = Editor.TextArea.Selection.GetText();
        SearchPanel.Open();
        SearchPanel.Reactivate();
    }

    /// <summary>Opens the replace bar (Ctrl+H).</summary>
    public void ShowReplace()
    {
        string? selection = !Editor.TextArea.Selection.IsEmpty && !Editor.TextArea.Selection.IsMultiline ? Editor.TextArea.Selection.GetText() : null;
        replaceBar.Show(selection);
    }

    /// <summary>The replace bar is open.</summary>
    public bool IsReplaceOpen => replaceBar.IsVisible || replaceBar.Visibility == Visibility.Visible;

    /// <summary>Asks for a line number (Ctrl+G) and moves there.</summary>
    public void ShowGoToLine()
    {
        if (current is null) return;
        var input = new TextBox { Text = CaretLine.ToString(System.Globalization.CultureInfo.InvariantCulture), MinWidth = 160, Margin = new Thickness(0, 4, 0, 8) };
        var ok = new Button { Content = "Go", IsDefault = true, MinWidth = 64, Margin = new Thickness(0, 0, 6, 0) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 64 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } };
        var panel = new StackPanel { Margin = new Thickness(12), Children = { new TextBlock { Text = $"Line number (1 – {current.Text.LineCount}):" }, input, buttons } };
        var dialog = new Window
        {
            Title = "Go to Line", Content = panel, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
            WindowStyle = WindowStyle.ToolWindow, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Window.GetWindow(this), FontFamily = new FontFamily("Segoe UI"), FontSize = 12,
        };
        ok.Click += (_, _) => dialog.DialogResult = true;
        dialog.Loaded += (_, _) => { input.Focus(); input.SelectAll(); };
        if (dialog.ShowDialog() == true && int.TryParse(input.Text.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int line))
            GoToLine(line);
    }

    static Regex? Pattern(string find, bool matchCase, bool wholeWord)
    {
        if (string.IsNullOrEmpty(find)) return null;
        string pattern = Regex.Escape(find);
        if (wholeWord) pattern = @"(?<![A-Za-z0-9_])" + pattern + @"(?![A-Za-z0-9_])";
        return new Regex(pattern, RegexOptions.CultureInvariant | (matchCase ? RegexOptions.None : RegexOptions.IgnoreCase));
    }

    /// <summary>Selects the next occurrence after the selection (wrapping around); false when there is none.</summary>
    public bool FindNext(string find, bool matchCase = false, bool wholeWord = false)
    {
        if (current is null || Pattern(find, matchCase, wholeWord) is not { } regex) return false;
        string text = current.Text.Text;
        int from = Editor.TextArea.Selection.IsEmpty ? CaretOffset : Editor.TextArea.Selection.SurroundingSegment.EndOffset;
        var match = regex.Match(text, Math.Min(from, text.Length));
        if (!match.Success) match = regex.Match(text, 0);
        if (!match.Success) { StatusMessage?.Invoke(this, $"'{find}' was not found."); return false; }
        Editor.Select(match.Index, match.Length);
        var location = current.Text.GetLocation(match.Index);
        Editor.ScrollTo(location.Line, location.Column);
        return true;
    }

    /// <summary>Replaces the selection when it is an occurrence, then selects the next occurrence.</summary>
    public bool ReplaceNext(string find, string replacement, bool matchCase = false, bool wholeWord = false)
    {
        if (current is null || Editor.IsReadOnly || Pattern(find, matchCase, wholeWord) is not { } regex) return false;
        var selection = Editor.TextArea.Selection;
        if (!selection.IsEmpty && !selection.IsMultiline)
        {
            var segment = selection.SurroundingSegment;
            var match = regex.Match(current.Text.Text, segment.Offset);
            if (match.Success && match.Index == segment.Offset && match.Length == segment.Length)
            {
                current.Text.Replace(segment.Offset, segment.Length, replacement);
                Editor.TextArea.Caret.Offset = segment.Offset + replacement.Length;
                Editor.TextArea.ClearSelection();
            }
        }
        return FindNext(find, matchCase, wholeWord);
    }

    /// <summary>Replaces every occurrence as one undoable edit; returns the number of replacements.</summary>
    public int ReplaceAll(string find, string replacement, bool matchCase = false, bool wholeWord = false)
    {
        if (current is null || Editor.IsReadOnly || Pattern(find, matchCase, wholeWord) is not { } regex) return 0;
        var matches = regex.Matches(current.Text.Text);
        if (matches.Count == 0) { StatusMessage?.Invoke(this, $"'{find}' was not found."); return 0; }
        current.Text.BeginUpdate();
        try { for (int i = matches.Count - 1; i >= 0; i--) current.Text.Replace(matches[i].Index, matches[i].Length, replacement); }
        finally { current.Text.EndUpdate(); }
        StatusMessage?.Invoke(this, $"{matches.Count} occurrence(s) replaced.");
        return matches.Count;
    }

    // ───────────────────────────── completion and parameter info ─────────────────────────────

    ScriptCompletionContext? CompletionContext() => CompletionSource?.Invoke();

    /// <summary>Opens the completion list at the caret (Ctrl+Space; automatically after '.' and in a Play/PlayState string argument).
    /// Returns the completion that was computed (empty when nothing applies).</summary>
    public ScriptCompletionResult ShowCompletion(bool explicitRequest = false)
    {
        CloseCompletion();
        if (current is null || document is null || Editor.IsReadOnly) return ScriptCompletionResult.None(CaretOffset);
        var result = ScriptCompletion.Complete(current.Text.Text, CaretOffset, current.Analysis?.Tree, CompletionContext(), current.Analysis?.Semantic);
        if (result.Items.Count == 0)
        {
            if (explicitRequest) StatusMessage?.Invoke(this, "No completions here.");
            return result;
        }
        if (!IsLoaded || PresentationSource.FromVisual(Editor.TextArea) is null) return result; // not on screen (tests)
        completionKind = result.Context;
        var window = new CompletionWindow(Editor.TextArea)
        {
            StartOffset = result.ReplaceStart,
            EndOffset = CaretOffset,
            CloseWhenCaretAtBeginning = !explicitRequest,
            MinWidth = 260,
        };
        foreach (var item in result.Items) window.CompletionList.CompletionData.Add(new CompletionData(item));
        string typed = current.Text.GetText(result.ReplaceStart, CaretOffset - result.ReplaceStart);
        if (typed.Length > 0) window.CompletionList.SelectItem(typed);
        window.Closed += (_, _) => { if (completionWindow == window) completionWindow = null; };
        completionWindow = window;
        window.Show();
        return result;
    }

    /// <summary>Shows parameter info for the call at the caret (Ctrl+Shift+Space; after '(' and after a call statement's name).</summary>
    public ScriptSignatureHelp? ShowParameterInfo()
    {
        if (current is null) return null;
        var help = ScriptCompletion.SignatureHelp(current.Text.Text, CaretOffset, current.Analysis?.Tree, CompletionContext(), current.Analysis?.Semantic);
        if (help is null) { insightWindow?.Close(); return null; }
        if (insightWindow is not null && insightProvider is not null) { insightProvider.Update(help); return help; }
        if (!IsLoaded || PresentationSource.FromVisual(Editor.TextArea) is null) return help;
        var provider = new SignatureProvider(help);
        var window = new OverloadInsightWindow(Editor.TextArea) { Provider = provider, StartOffset = current.Text.GetLineByOffset(CaretOffset).Offset };
        window.Closed += (_, _) => { if (insightWindow == window) { insightWindow = null; insightProvider = null; } };
        insightWindow = window;
        insightProvider = provider;
        window.Show();
        return help;
    }

    void CloseCompletion()
    {
        completionWindow?.Close();
        completionWindow = null;
        insightWindow?.Close();
        insightWindow = null;
        insightProvider = null;
    }

    void OnTextEntering(object sender, TextCompositionEventArgs e)
    {
        if (completionWindow is null || e.Text.Length == 0) return;
        char c = e.Text[0];
        bool names = completionKind is ScriptCompletionContextKind.AnimationNames or ScriptCompletionContextKind.StateNames;
        if (names ? c == '"' : !(char.IsAsciiLetterOrDigit(c) || c == '_' || c == '$'))
            completionWindow.CompletionList.RequestInsertion(e);
    }

    void OnTextEntered(object sender, TextCompositionEventArgs e)
    {
        if (e.Text.Length == 0 || current is null) return;
        switch (e.Text[0])
        {
            case '.':
            case '"' when completionWindow is null && InsideStringAfterOpen():
                ShowCompletion();
                break;
            case '(':
            case ',':
                ShowParameterInfo();
                break;
            case ' ' when insightWindow is null && CaretOffset >= 2 && IsIdentifier(current.Text.GetCharAt(CaretOffset - 2)):
                ShowParameterInfo();
                break;
            case ')':
                if (insightWindow is not null) ShowParameterInfo();
                break;
        }
    }

    bool InsideStringAfterOpen()
    {
        // the quote just typed opened a string (an odd number of quotes before the caret on this line, outside a comment)
        var line = current!.Text.GetLineByOffset(CaretOffset);
        string prefix = current.Text.GetText(line.Offset, CaretOffset - line.Offset);
        bool inString = false;
        foreach (char c in prefix) { if (c == '"') inString = !inString; else if (c == '\'' && !inString) return false; }
        return inString;
    }

    static bool IsIdentifier(char c) => char.IsAsciiLetterOrDigit(c) || c == '_' || c == '$';

    sealed class CompletionData(ScriptCompletionItem item) : ICompletionData
    {
        public ImageSource? Image => null;
        public string Text => item.Label;
        public object Content
        {
            get
            {
                var block = new TextBlock();
                block.Inlines.Add(new Run(Glyph(item.Kind) + " ") { Foreground = Brushes.Gray });
                block.Inlines.Add(new Run(item.Label));
                return block;
            }
        }
        public object Description => item.Description is null ? item.Detail : item.Detail + Environment.NewLine + item.Description;
        public double Priority => item.Kind switch
        {
            ScriptCompletionKind.Parameter or ScriptCompletionKind.Variable or ScriptCompletionKind.Field => 3,
            ScriptCompletionKind.Procedure or ScriptCompletionKind.Constant or ScriptCompletionKind.Method or ScriptCompletionKind.Property => 2,
            ScriptCompletionKind.Keyword => 0,
            _ => 1,
        };
        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs) =>
            textArea.Document.Replace(completionSegment, item.Text);

        static string Glyph(ScriptCompletionKind kind) => kind switch
        {
            ScriptCompletionKind.Keyword => "k",
            ScriptCompletionKind.Type => "T",
            ScriptCompletionKind.Function or ScriptCompletionKind.Sub or ScriptCompletionKind.Procedure or ScriptCompletionKind.Method => "ƒ",
            ScriptCompletionKind.Property or ScriptCompletionKind.Field => "◆",
            ScriptCompletionKind.Animation or ScriptCompletionKind.State => "▶",
            ScriptCompletionKind.Label => "#",
            ScriptCompletionKind.Event => "⚡",
            ScriptCompletionKind.Character => "☺",
            ScriptCompletionKind.Resource => "▣",
            _ => "•",
        };
    }

    sealed class SignatureProvider(ScriptSignatureHelp help) : IOverloadProvider
    {
        ScriptSignatureHelp help = help;
        int selected;

        public event PropertyChangedEventHandler? PropertyChanged;

        public void Update(ScriptSignatureHelp value)
        {
            help = value;
            if (selected >= help.Signatures.Count) selected = 0;
            // prefer an overload with enough parameters for the argument being written
            if (help.Signatures[selected].Parameters.Count <= help.ArgumentIndex)
                for (int i = 0; i < help.Signatures.Count; i++) if (help.Signatures[i].Parameters.Count > help.ArgumentIndex) { selected = i; break; }
            Raise();
        }

        void Raise()
        {
            foreach (var name in new[] { nameof(SelectedIndex), nameof(Count), nameof(CurrentIndexText), nameof(CurrentHeader), nameof(CurrentContent) })
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        public int SelectedIndex { get => selected; set { selected = Math.Clamp(value, 0, Math.Max(0, help.Signatures.Count - 1)); Raise(); } }
        public int Count => help.Signatures.Count;
        public string? CurrentIndexText => help.Signatures.Count > 1 ? $"{selected + 1} of {help.Signatures.Count}" : null;
        public object CurrentHeader
        {
            get
            {
                var signature = help.Signatures[selected];
                var block = new TextBlock();
                string label = signature.Label;
                int argument = help.ArgumentIndex;
                if (argument < signature.Parameters.Count && label.IndexOf(signature.Parameters[argument], StringComparison.Ordinal) is var at and >= 0)
                {
                    // the first occurrence after the opening parenthesis
                    int paren = label.IndexOf('(');
                    int index = label.IndexOf(signature.Parameters[argument], Math.Max(paren, 0), StringComparison.Ordinal);
                    if (index < 0) index = at;
                    block.Inlines.Add(new Run(label[..index]));
                    block.Inlines.Add(new Run(signature.Parameters[argument]) { FontWeight = FontWeights.Bold });
                    block.Inlines.Add(new Run(label[(index + signature.Parameters[argument].Length)..]));
                }
                else block.Inlines.Add(new Run(label));
                return block;
            }
        }
        public object? CurrentContent => help.Signatures[selected].Documentation;
    }
}

/// <summary>The compact replace bar of the editor (Ctrl+H): find and replace text, match case, whole word, Find next, Replace, Replace all.</summary>
internal sealed class ReplaceBar : Border
{
    readonly ScriptEditor editor;
    readonly TextBox find = new() { MinWidth = 160, Margin = new Thickness(4, 0, 4, 0), VerticalContentAlignment = VerticalAlignment.Center };
    readonly TextBox replace = new() { MinWidth = 160, Margin = new Thickness(4, 0, 4, 0), VerticalContentAlignment = VerticalAlignment.Center };
    readonly CheckBox matchCase = new() { Content = "Match case", Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly CheckBox wholeWord = new() { Content = "Whole word", Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };

    public ReplaceBar(ScriptEditor editor)
    {
        this.editor = editor;
        Visibility = Visibility.Collapsed;
        SetResourceReference(BackgroundProperty, "ToolbarSurfaceBrush");     // application theme (Brand.xaml) when hosted in a window
        SetResourceReference(BorderBrushProperty, "PanelBorderBrush");
        BorderThickness = new Thickness(0, 0, 0, 1);
        Padding = new Thickness(6, 4, 6, 4);
        TextElement.SetFontFamily(this, new FontFamily("Segoe UI"));
        TextElement.SetFontSize(this, 12);
        Button B(string text, Action action, string tip)
        {
            var b = new Button { Content = text, Margin = new Thickness(2, 0, 2, 0), Padding = new Thickness(8, 1, 8, 1), ToolTip = tip };
            b.Click += (_, _) => action();
            return b;
        }
        var close = B("✕", Hide, "Close (Esc)");
        var panel = new WrapPanel { Orientation = Orientation.Horizontal };
        panel.Children.Add(new TextBlock { Text = "Find", VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(find);
        panel.Children.Add(new TextBlock { Text = "Replace", VerticalAlignment = VerticalAlignment.Center });
        panel.Children.Add(replace);
        panel.Children.Add(B("Find next", () => editor.FindNext(find.Text, matchCase.IsChecked == true, wholeWord.IsChecked == true), "Find the next occurrence (Enter)"));
        panel.Children.Add(B("Replace", () => editor.ReplaceNext(find.Text, replace.Text, matchCase.IsChecked == true, wholeWord.IsChecked == true), "Replace this occurrence and find the next"));
        panel.Children.Add(B("Replace all", () => editor.ReplaceAll(find.Text, replace.Text, matchCase.IsChecked == true, wholeWord.IsChecked == true), "Replace every occurrence (one undo step)"));
        panel.Children.Add(matchCase);
        panel.Children.Add(wholeWord);
        panel.Children.Add(close);
        Child = panel;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
            else if (e.Key == Key.Enter && find.IsKeyboardFocusWithin) { editor.FindNext(find.Text, matchCase.IsChecked == true, wholeWord.IsChecked == true); e.Handled = true; }
            else if (e.Key == Key.Enter && replace.IsKeyboardFocusWithin) { editor.ReplaceNext(find.Text, replace.Text, matchCase.IsChecked == true, wholeWord.IsChecked == true); e.Handled = true; }
        };
    }

    public void Show(string? selection)
    {
        if (selection is not null) find.Text = selection;
        Visibility = Visibility.Visible;
        Dispatcher.BeginInvoke(() => { find.Focus(); find.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
    }

    public void Hide()
    {
        Visibility = Visibility.Collapsed;
        editor.Editor.TextArea.Focus();
    }
}

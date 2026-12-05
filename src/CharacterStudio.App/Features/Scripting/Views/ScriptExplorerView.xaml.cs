using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace CharacterStudio.App;

/// <summary>The left pane of the Script editor over a <see cref="ScriptWorkspaceViewModel"/> DataContext: the open scripts (standalone files
/// and package scripts, with modified mark and Close), the procedures of the active script and its character bindings. Moving through the
/// procedures with the keyboard shows each one in the code; Enter or a click returns the focus to the code.</summary>
public partial class ScriptExplorerView : UserControl
{
    public ScriptExplorerView()
    {
        InitializeComponent();
        // the bindings take what they need, up to about half of the pane; the procedures get the rest, up to what their list needs
        SizeChanged += (_, _) => BindingsScroller.MaxHeight = Math.Max(110, ActualHeight * 0.5);
        ((INotifyCollectionChanged)ProcedureList.Items).CollectionChanged += (_, _) => FitProcedures();
        FitProcedures();
    }

    void FitProcedures() => ProceduresRow.MaxHeight = Math.Max(120, 34 + ProcedureList.Items.Count * 21);

    /// <summary>Go to procedure (Ctrl+Shift+O): focuses the procedure list on the procedure at the caret (or the first one).</summary>
    public void FocusProcedures()
    {
        if (ProcedureList.Items.Count == 0) return;
        if (ProcedureList.SelectedIndex < 0) ProcedureList.SelectedIndex = 0;
        ProcedureList.ScrollIntoView(ProcedureList.SelectedItem);
        ProcedureList.UpdateLayout();
        if (ProcedureList.ItemContainerGenerator.ContainerFromItem(ProcedureList.SelectedItem) is ListBoxItem item) item.Focus(); else ProcedureList.Focus();
    }

    void ReturnToCode() { if (DataContext is ScriptWorkspaceViewModel { ActiveDocument: not null } model) model.Editor.Editor.Focus(); }

    void OnProcedureClicked(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(ProcedureList, (DependencyObject)e.OriginalSource) is ListBoxItem) ReturnToCode();
    }

    void OnProcedureKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        ReturnToCode();
        e.Handled = true;
    }
}

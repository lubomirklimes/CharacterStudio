using System.Windows.Input;

namespace CharacterStudio.App;

/// <summary>
/// The keyboard shortcuts of the Script editor window. They are window input bindings, so they work wherever the focus is in the window
/// (toolbar, explorer, debugger panels, stage). Inside the code editor AvalonEdit and <see cref="ScriptEditor"/> handle their own keys first
/// (Ctrl+F, Ctrl+H, Ctrl+G, F12, Ctrl+Space…); the editor shortcuts bound here only apply elsewhere and move the focus to the code first.
/// </summary>
public static class ScriptEditorShortcuts
{
    /// <summary>Adds the shortcuts for <paramref name="model"/> to <paramref name="bindings"/> (a window's <c>InputBindings</c>);
    /// <paramref name="goToProcedure"/> (Ctrl+Shift+O) moves the focus to the window's procedure list.</summary>
    public static void Apply(InputBindingCollection bindings, ScriptWorkspaceViewModel model, Action? goToProcedure = null)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        ArgumentNullException.ThrowIfNull(model);
        void Bind(ICommand command, Key key, ModifierKeys modifiers = ModifierKeys.None) => bindings.Add(new KeyBinding(command, key, modifiers));

        // files
        Bind(model.NewCommand, Key.N, ModifierKeys.Control);
        Bind(model.OpenCommand, Key.O, ModifierKeys.Control);
        Bind(model.SaveCommand, Key.S, ModifierKeys.Control);
        Bind(model.SaveAsCommand, Key.S, ModifierKeys.Control | ModifierKeys.Shift);
        Bind(model.CloseCommand, Key.F4, ModifierKeys.Control);

        // run and debug
        var session = model.Session;
        Bind(model.DebugCommand, Key.F5);
        Bind(model.RunCommand, Key.F5, ModifierKeys.Control);
        Bind(session.StopCommand, Key.F5, ModifierKeys.Shift);
        Bind(session.RestartCommand, Key.F5, ModifierKeys.Control | ModifierKeys.Shift);
        Bind(model.ToggleBreakpointCommand, Key.F9);
        Bind(session.StepOverCommand, Key.F10);
        Bind(session.StepIntoCommand, Key.F11);
        Bind(session.StepOutCommand, Key.F11, ModifierKeys.Shift);

        // the code editor's own commands, from anywhere in the window
        var editor = model.Editor;
        ICommand InEditor(Action action) => new RelayCommand(() => { editor.Editor.TextArea.Focus(); action(); }, () => model.ActiveDocument is not null);
        Bind(InEditor(editor.ShowFind), Key.F, ModifierKeys.Control);
        Bind(InEditor(editor.ShowReplace), Key.H, ModifierKeys.Control);
        Bind(InEditor(editor.ShowGoToLine), Key.G, ModifierKeys.Control);
        Bind(InEditor(() => editor.GoToDefinition()), Key.F12);
        Bind(InEditor(() => editor.ShowCompletion(explicitRequest: true)), Key.Space, ModifierKeys.Control);
        if (goToProcedure is not null) Bind(new RelayCommand(goToProcedure, () => model.Procedures.Count > 0), Key.O, ModifierKeys.Control | ModifierKeys.Shift);
    }
}

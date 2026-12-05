using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CharacterStudio.App;

/// <summary>
/// The compact binding list of the Script workspace: one row per requirement of the analyzed script (identifier, kind, the bound
/// character, its source type, status in color) and the stage's character list with Add ACS… and Remove. A row's "Choose ACS file…"
/// entry and Add ACS… show a normal file dialog; the chosen file is only read.
/// </summary>
public partial class ScriptBindingsView : UserControl
{
    public static readonly DependencyProperty BindingsProperty = DependencyProperty.Register(nameof(Bindings), typeof(ScriptCharacterBindings), typeof(ScriptBindingsView),
        new PropertyMetadata(null, (d, e) => ((ScriptBindingsView)d).Attach(e.OldValue as ScriptCharacterBindings, e.NewValue as ScriptCharacterBindings)));

    public ScriptBindingsView() => InitializeComponent();

    public ScriptCharacterBindings? Bindings { get => (ScriptCharacterBindings?)GetValue(BindingsProperty); set => SetValue(BindingsProperty, value); }

    /// <summary>Test hook: picks a file instead of the dialog (null result = cancelled).</summary>
    internal Func<string, string?>? PickFile { get; set; }

    void Attach(ScriptCharacterBindings? old, ScriptCharacterBindings? now)
    {
        if (old is not null) old.ChooseFileRequested -= OnChooseFile;
        if (now is not null) now.ChooseFileRequested += OnChooseFile;
    }

    string? Pick(string title)
    {
        if (PickFile is { } pick) return pick(title);
        var dialog = new OpenFileDialog { Title = title, Filter = "Microsoft Agent characters (*.acs)|*.acs|All files (*.*)|*.*", CheckFileExists = true };
        return dialog.ShowDialog(Window.GetWindow(this)) == true ? dialog.FileName : null;
    }

    void OnAddAcs(object sender, RoutedEventArgs e)
    {
        if (Bindings is not { } bindings || Pick("Add a character to the script stage") is not { } path) return;
        bindings.AddAcsFile(path, out _);
    }

    void OnChooseFile(object? sender, ScriptBindingRow row)
    {
        // the request comes from a ComboBox selection change: show the dialog after the selection has settled
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (Bindings is not { } bindings || Pick($"Choose a character for {row.KindText} \"{row.Identifier}\"") is not { } path) return;
            bindings.BindFile(row, path, out _);
        });
    }
}

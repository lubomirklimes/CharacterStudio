using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using Xunit;
using static CharacterStudio.App.Tests.StageTestSupport;

namespace CharacterStudio.App.Tests;

/// <summary>
/// The drop-down of a bound row must keep showing its character when the choice list changes: opening or closing a project in the
/// Character editor adds or removes the "(editable)" choice, and the row's drop-down used to show an empty selection while the row
/// stayed bound to the opened ACS.
/// </summary>
public sealed class ScriptingBindingSelectionDisplayTests
{
    [UiFact]
    public void ABoundRowKeepsShowingItsCharacterWhenTheEditableCharacterOpensAndCloses()
    {
        using var temp = new TempFolder();
        var b = new ScriptCharacterBindings();
        ICharacterSource? editable = null;
        b.SetEditableCharacter(() => editable, () => "Gamma");
        Assert.True(b.AddAcsFile(temp.Acs("Buddy.acs"), out _));
        b.Update(Facts("Version 1.0\nDim A As Character\nPublic Sub Main()\n    Set A = LoadCharacter(\"buddy\")\n    A.Show\nEnd Sub\n"));
        var row = Row(b, ScriptBindingKind.LoadCharacter, "buddy");
        var bound = row.Selected;
        Assert.NotNull(bound);
        Assert.Equal(ScriptCharacterSourceKind.OpenedAcs, bound!.Kind);

        var combo = new ComboBox { DataContext = row, DisplayMemberPath = "DisplayName" };
        combo.SetBinding(ItemsControl.ItemsSourceProperty, new Binding(nameof(ScriptBindingRow.Choices)));
        combo.SetBinding(System.Windows.Controls.Primitives.Selector.SelectedItemProperty, new Binding(nameof(ScriptBindingRow.Selected)) { Mode = BindingMode.TwoWay });
        var window = new Window { Content = combo, Width = 300, Height = 100, WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = -4000, ShowActivated = false };
        window.Show();
        try
        {
            Flush();
            Assert.Same(bound, combo.SelectedItem);

            // A project is opened in the Character editor: the "(editable)" choice is added before the opened ACS.
            editable = new AcsCharacterSource(AcsDocument.Open(CharacterBytes(), "Gamma.acs"));
            b.RefreshEditableCharacter();
            Flush();
            Assert.Equal(["Gamma (editable)", bound.DisplayName, "Choose ACS file…"], row.Choices.Select(c => c.DisplayName));
            Assert.Same(bound, row.Selected);
            Assert.Same(bound, combo.SelectedItem);
            Assert.Equal(ScriptBindingStatus.Bound, row.Status);

            // The project is closed again: the choice disappears, the row stays bound and shown.
            editable = null;
            b.RefreshEditableCharacter();
            Flush();
            Assert.Same(bound, row.Selected);
            Assert.Same(bound, combo.SelectedItem);
            Assert.Equal(ScriptBindingStatus.Bound, row.Status);
        }
        finally { window.Close(); }
    }

    [UiFact]
    public void TheBindingsViewKeepsShowingAManualAndAnAutomaticBindingWhenTheEditableCharacterOpensAndCloses()
    {
        using var temp = new TempFolder();
        var b = new ScriptCharacterBindings();
        ICharacterSource? editable = null;
        b.SetEditableCharacter(() => editable, () => "Panda");
        Assert.True(b.AddAcsFile(temp.Acs("Panda.acs"), out _));
        b.Update(Facts("Version 1.0\nDim A As Character\nDim B As Character\nPublic Sub Main()\n    Set A = LoadCharacter(\"panda\")\n    Set B = LoadCharacter(\"buddy\")\n    A.Show\n    B.Show\nEnd Sub\n"));
        var panda = Row(b, ScriptBindingKind.LoadCharacter, "panda");
        var buddy = Row(b, ScriptBindingKind.LoadCharacter, "buddy");
        var acs = panda.Selected!;                       // automatic: the file is named like the id
        Assert.Null(buddy.Selected);

        var view = new ScriptBindingsView { Bindings = b };
        var window = new Window { Content = view, Width = 320, Height = 400, WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = -4000, ShowActivated = false };
        window.Show();
        try
        {
            Flush();
            var combos = Combos(view);
            Assert.Equal(2, combos.Count);
            combos[1].SelectedItem = acs;                  // the user binds "buddy" to the same ACS (manual binding)
            Flush();
            Assert.Same(acs, buddy.Selected);

            // Another ACS added to the character list (the reported sequence needs no Character editor at all).
            Assert.True(b.AddAcsFile(temp.Acs("Bear.acs"), out _));
            Flush();
            combos = Combos(view);
            Assert.Same(acs, combos[0].SelectedItem);
            Assert.Same(acs, combos[1].SelectedItem);

            foreach (bool open in new[] { true, false, true })
            {
                editable = open ? new AcsCharacterSource(AcsDocument.Open(CharacterBytes(), "Panda.acs")) : null;
                b.RefreshEditableCharacter();
                Flush();
                combos = Combos(view);
                Assert.Same(acs, panda.Selected);
                Assert.Same(acs, buddy.Selected);
                Assert.Same(acs, combos[0].SelectedItem);
                Assert.Same(acs, combos[1].SelectedItem);
                Assert.All(new[] { panda, buddy }, r => Assert.Equal(ScriptBindingStatus.Bound, r.Status));
            }
        }
        finally { window.Close(); }
    }

    static List<ComboBox> Combos(DependencyObject root)
    {
        var found = new List<ComboBox>();
        void Walk(DependencyObject d)
        {
            if (d is ComboBox c && c.IsVisible) found.Add(c);
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++) Walk(System.Windows.Media.VisualTreeHelper.GetChild(d, i));
        }
        Walk(root);
        return found;
    }

    [UiFact]
    public async Task TheScriptEditorWindowKeepsShowingABoundCharacterWhenAnotherAcsIsAdded()
    {
        // Reported in the real editor: New script with LoadCharacter("panda"), Add ACS… Panda.acs (auto-bound), Add ACS… Bear.acs:
        // the row's drop-down showed nothing while the row still said "Bound to an opened ACS".
        using var kit = new ShellTestKit();
        string script = kit.Write("hello.charscript", "Version 1.0\r\nDim Panda As Character\r\nPublic Sub Main()\r\n    Set Panda = LoadCharacter(\"panda\")\r\n    Panda.Show\r\nEnd Sub\r\n");
        string panda = kit.Write("Panda.acs", CharacterBytes()), bear = kit.Write("Bear.acs", CharacterBytes());
        Assert.True(await kit.Shell.OpenDocumentAsync(script));
        var window = kit.Shell.ScriptEditor!;
        var bindings = window.Model.Stage.Bindings;
        await PackageFixtures.Until(() => bindings.Rows.Any(r => r.Identifier == "panda"));
        Assert.True(bindings.AddAcsFile(panda, out _));
        var row = Row(bindings, ScriptBindingKind.LoadCharacter, "panda");
        var bound = row.Selected;
        Assert.NotNull(bound);
        await PackageFixtures.Until(() => Combo(window) is { SelectedItem: not null });
        Assert.Same(bound, Combo(window)!.SelectedItem);

        Assert.True(bindings.AddAcsFile(bear, out _));
        for (int i = 0; i < 10; i++) { Flush(); await Task.Delay(20); }
        Assert.Same(bound, row.Selected);
        Assert.Equal(ScriptBindingStatus.Bound, row.Status);
        Assert.Same(bound, Combo(window)!.SelectedItem);
    }

    static ComboBox? Combo(DependencyObject root) => Combos(root).FirstOrDefault(c => System.Windows.Automation.AutomationProperties.GetName(c) == "Character bound to panda");

    static void Flush() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
}

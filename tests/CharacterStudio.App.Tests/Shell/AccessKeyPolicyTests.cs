using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Xunit;

namespace CharacterStudio.App.Tests;

/// <summary>
/// Plain letters must not activate access keys (the underlined letters of toolbar buttons) when a non-text control has the
/// keyboard focus: typing "s" on a tab header used to run Save, "a" Save As, "c" Compile. Alt+letter, text entry and menus keep
/// their behavior.
/// </summary>
public sealed class AccessKeyPolicyTests
{
    sealed class Probe : IDisposable
    {
        public readonly Window Window;
        public readonly Button Save = new() { Content = "_Save" };
        public readonly Button Other = new() { Content = "Other" };
        public readonly TabItem Tab = new() { Header = "Properties", Content = new TextBlock { Text = "page" } };
        public readonly ListBox List = new();
        public readonly TextBox Text = new() { Width = 100 };
        public readonly Border Canvas = new() { Focusable = true, Width = 50, Height = 50, Background = System.Windows.Media.Brushes.White };
        public int Saved;

        public Probe()
        {
            Save.Click += (_, _) => Saved++;
            List.Items.Add(new ListBoxItem { Content = "Idle" });
            List.Items.Add(new ListBoxItem { Content = "Wave" });
            var tabs = new TabControl(); tabs.Items.Add(Tab); tabs.Items.Add(new TabItem { Header = "States" });
            var panel = new StackPanel();
            foreach (var child in new UIElement[] { Save, Other, tabs, List, Text, Canvas }) panel.Children.Add(child);
            Window = new Window { Content = panel, Width = 400, Height = 400, WindowStartupLocation = WindowStartupLocation.Manual, Left = -4000, Top = -4000 };
            Window.Show();
            Window.Activate();
            Flush();
        }

        /// <summary>Focuses <paramref name="element"/> and sends <paramref name="text"/> through the real input pipeline as typed text
        /// (the path on which WPF's access-key manager treated unconsumed text as an access key).</summary>
        public void Type(IInputElement element, string text)
        {
            Keyboard.Focus(element);
            Flush();
            Assert.True(element.IsKeyboardFocused, "The test window could not take the keyboard focus (is the desktop session active?).");
            TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, element, text));
            Flush();
        }

        public static void Flush() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        public void Dispose() => Window.Close();
    }

    [UiFact]
    public void PlainLettersDoNotActivateAccessKeysFromNonTextControls()
    {
        AccessKeyPolicy.Register();
        using var probe = new Probe();
        probe.Type(probe.Tab, "s");
        probe.Type((ListBoxItem)probe.List.Items[0], "s");
        probe.Type(probe.Other, "s");
        probe.Type(probe.Canvas, "s");
        Assert.Equal(0, probe.Saved);
    }

    [UiFact]
    public void TextFieldsStillReceiveTheLetters()
    {
        AccessKeyPolicy.Register();
        using var probe = new Probe();
        probe.Type(probe.Text, "s");
        Assert.Equal("s", probe.Text.Text);
        Assert.Equal(0, probe.Saved);
    }

    [UiFact]
    public void AltKeepsAccessKeysAndMenusKeepPlainLetters()
    {
        var button = new Button { Content = "_Save" };
        Assert.True(AccessKeyPolicy.Allows(button, ModifierKeys.Alt));
        Assert.True(AccessKeyPolicy.Allows(button, ModifierKeys.Alt | ModifierKeys.Shift));
        Assert.False(AccessKeyPolicy.Allows(button, ModifierKeys.None));
        Assert.False(AccessKeyPolicy.Allows(button, ModifierKeys.Shift));

        var item = new MenuItem { Header = "_Export ACD…" };
        var menu = new ContextMenu(); menu.Items.Add(item);
        Assert.True(AccessKeyPolicy.Allows(item, ModifierKeys.None));
    }

    [UiFact]
    public void AnAccessKeyQueryWithoutAltWithdrawsTheCandidate()
    {
        AccessKeyPolicy.Register();
        var button = new Button { Content = "_Save" };
        var args = new AccessKeyPressedEventArgs("s");
        button.RaiseEvent(args);
        Assert.True(args.Handled);
        Assert.Null(args.Target);

        var item = new MenuItem { Header = "_Export" };
        var menu = new ContextMenu(); menu.Items.Add(item);
        var inMenu = new AccessKeyPressedEventArgs("e");
        item.RaiseEvent(inMenu);
        Assert.False(inMenu.Handled && inMenu.Target == null && inMenu.Scope == null, "A menu item keeps its plain-letter access key.");
    }
}

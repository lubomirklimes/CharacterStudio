using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace CharacterStudio.App;

/// <summary>
/// Access keys (the underlined letters of toolbar buttons and dialog controls) are activated only together with Alt.
/// </summary>
/// <remarks>
/// WPF's <see cref="AccessKeyManager"/> also treats ordinary text input that no focused control consumed as an access key:
/// with keyboard focus on a tab header, a list, a button or the canvas, typing "a" activated Save As…, "s" Save, "c" Compile and
/// "d" Decompile. This policy answers the manager's own scope query (<see cref="AccessKeyManager.AccessKeyPressedEvent"/>), which
/// the manager raises on every candidate element before it activates one: without Alt the candidate is withdrawn. Nothing else in
/// keyboard input changes: text boxes and the script editor still receive the letter, the canvas and pixel-editor tool keys and the
/// Ctrl shortcuts are key bindings handled before access keys, and Alt+letter works as before. Items of an open menu keep the
/// Windows behavior where a plain letter chooses the item with that underlined letter.
/// </remarks>
public static class AccessKeyPolicy
{
    static bool registered;

    /// <summary>Installs the policy for every element of the application (idempotent; called once at startup).</summary>
    public static void Register()
    {
        if (registered) return;
        registered = true;
        EventManager.RegisterClassHandler(typeof(UIElement), AccessKeyManager.AccessKeyPressedEvent, new AccessKeyPressedEventHandler(OnAccessKeyPressed));
        EventManager.RegisterClassHandler(typeof(ContentElement), AccessKeyManager.AccessKeyPressedEvent, new AccessKeyPressedEventHandler(OnAccessKeyPressed));
    }

    static void OnAccessKeyPressed(object sender, AccessKeyPressedEventArgs e)
    {
        if (e.Handled || e.Scope != null || (e.Target != null && !ReferenceEquals(e.Target, sender))) return;
        if (Allows(sender as DependencyObject, Keyboard.Modifiers)) return;
        e.Target = null;
        e.Handled = true;
    }

    /// <summary>True when an access key of <paramref name="element"/> may be activated with the given modifiers: always with Alt,
    /// and without Alt only for items inside a menu (an open menu chooses an item by its underlined letter).</summary>
    public static bool Allows(DependencyObject? element, ModifierKeys modifiers)
    {
        if ((modifiers & ModifierKeys.Alt) == ModifierKeys.Alt) return true;
        for (var current = element; current != null; current = Parent(current))
            if (current is MenuItem or MenuBase) return true;
        return false;
    }

    static DependencyObject? Parent(DependencyObject element) =>
        element is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(element) ?? LogicalTreeHelper.GetParent(element)
        : LogicalTreeHelper.GetParent(element);
}

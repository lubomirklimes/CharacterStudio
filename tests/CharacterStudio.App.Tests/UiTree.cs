using System.Windows;

namespace CharacterStudio.App.Tests;

/// <summary>Finds named elements of a window that is composed of UserControls: <see cref="FrameworkElement.FindName"/> only sees the
/// window's own name scope, so names inside components (toolbar, canvas, timeline, inspector…) are found by walking the logical tree.</summary>
static class UiTree
{
    /// <summary>The element named <paramref name="name"/> in <paramref name="root"/>'s name scope or in any component below it; null when none
    /// (declared non-nullable like <see cref="FrameworkElement.FindName"/>, whose call sites it replaces).</summary>
    public static object Named(this FrameworkElement root, string name) => root.FindName(name) ?? Find(root, name)!;

    static object? Find(DependencyObject parent, string name)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is FrameworkElement { Name: var n } && n == name) return child;
            if (child is FrameworkContentElement { Name: var c } && c == name) return child;
            if (Find(child, name) is { } found) return found;
        }
        return null;
    }
}

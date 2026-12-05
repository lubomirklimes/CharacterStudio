using System.Windows;
using System.Windows.Input;

namespace CharacterStudio.App;

/// <summary>View commands of the Character editor that need the window or a sibling component (the window binds them).</summary>
public static class CharacterEditorCommands
{
    /// <summary>Opens the Open dropdown (Open File…, recent documents) under the command source.</summary>
    public static readonly RoutedUICommand ShowOpenMenu = new("Open", nameof(ShowOpenMenu), typeof(CharacterEditorCommands));
    /// <summary>Largest whole zoom that shows the entire canvas in the preview viewport.</summary>
    public static readonly RoutedUICommand FitToViewport = new("Fit to viewport", nameof(FitToViewport), typeof(CharacterEditorCommands));
}

/// <summary>Arguments of <see cref="EditorNavigation.EditorSectionRequestedEvent"/>.</summary>
public sealed class EditorSectionRequestedEventArgs(EditorSection section) : RoutedEventArgs(EditorNavigation.EditorSectionRequestedEvent)
{
    public EditorSection Section { get; } = section;
}

/// <summary>Navigation between the inspector tabs: a panel (e.g. Playback) asks for an editor section; the inspector that contains it
/// selects the tab, expands the section and focuses its first field.</summary>
public static class EditorNavigation
{
    public static readonly RoutedEvent EditorSectionRequestedEvent = EventManager.RegisterRoutedEvent(
        "EditorSectionRequested", RoutingStrategy.Bubble, typeof(EventHandler<EditorSectionRequestedEventArgs>), typeof(EditorNavigation));

    /// <summary>Raises the request from <paramref name="source"/>.</summary>
    public static void RequestSection(UIElement source, EditorSection section) => source.RaiseEvent(new EditorSectionRequestedEventArgs(section));
}

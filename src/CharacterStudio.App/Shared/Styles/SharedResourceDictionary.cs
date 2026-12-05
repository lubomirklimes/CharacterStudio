using System.Windows;

namespace CharacterStudio.App;

/// <summary>
/// A merged resource dictionary that is loaded once per UI thread and then shared: every window and view that names the same Source
/// (the theme, the shared styles, a feature's styles) merges the same instance instead of parsing and building its own copy. Views keep
/// declaring the dictionaries they use, so they resolve their resources on their own (also without an Application, in tests).
/// The cache is per thread because the resources (brushes, styles) belong to the thread that created them.
/// </summary>
public sealed class SharedResourceDictionary : ResourceDictionary
{
    [ThreadStatic] static Dictionary<string, ResourceDictionary>? loaded;
    Uri? source;

    /// <summary>The shared dictionary's location, e.g. <c>/CharacterStudio.App;component/Shared/Styles/WorkspaceStyles.xaml</c>.</summary>
    public new Uri? Source
    {
        get => source;
        set
        {
            source = value;
            if (value is null) return;
            var absolute = value.IsAbsoluteUri ? value : new Uri("pack://application:,,," + value.OriginalString, UriKind.Absolute);
            loaded ??= new(StringComparer.OrdinalIgnoreCase);
            if (!loaded.TryGetValue(absolute.AbsoluteUri, out var dictionary))
                loaded[absolute.AbsoluteUri] = dictionary = new ResourceDictionary { Source = absolute };
            MergedDictionaries.Add(dictionary);
        }
    }

    /// <summary>How many distinct dictionaries this thread has loaded (diagnostics and tests).</summary>
    internal static int LoadedCount => loaded?.Count ?? 0;
}

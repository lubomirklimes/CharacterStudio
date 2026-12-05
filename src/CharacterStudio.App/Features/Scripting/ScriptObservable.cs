using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace CharacterStudio.App;

/// <summary>Property-change notification for the view models of the Script workspace.</summary>
public abstract class ScriptObservable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value; Changed(name); return true;
    }
}

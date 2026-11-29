using System.Windows.Input;

namespace CharacterStudio.App;

public sealed class RelayCommand(Action execute, Func<bool>? canExecute = null) : ICommand
{
    // Per UI thread: while a notification batch is open, each command re-query is raised once when the batch ends.
    [ThreadStatic] static int deferDepth;
    [ThreadStatic] static List<RelayCommand>? deferred;
    [ThreadStatic] static HashSet<RelayCommand>? deferredSet;
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;
    public void Execute(object? parameter) { if (CanExecute(parameter)) execute(); }
    public void Refresh()
    {
        if (deferDepth > 0) { if ((deferredSet ??= new(ReferenceEqualityComparer.Instance)).Add(this)) (deferred ??= []).Add(this); return; }
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
    /// <summary>Starts coalescing <see cref="Refresh"/> calls on this thread. Nested scopes flush when the outermost one ends.</summary>
    internal static void BeginDeferral() => deferDepth++;
    internal static void EndDeferral()
    {
        if (deferDepth > 1) { deferDepth--; return; }
        try
        {
            // CanExecuteChanged handlers only re-query; a handler that refreshes again is raised in a later pass.
            for (int pass = 0; deferred is { Count: > 0 } && pass < 16; pass++)
            {
                var commands = deferred.ToArray(); deferred.Clear(); deferredSet!.Clear();
                foreach (var command in commands) command.CanExecuteChanged?.Invoke(command, EventArgs.Empty);
            }
        }
        finally
        {
            deferDepth = 0; var rest = deferred?.ToArray() ?? []; deferred?.Clear(); deferredSet?.Clear();
            foreach (var command in rest) command.CanExecuteChanged?.Invoke(command, EventArgs.Empty); // never drop a re-query
        }
    }
}

/// <summary>A command with a typed parameter. A string parameter (from XAML) is converted to an enum <typeparamref name="T"/>.</summary>
public sealed class RelayCommand<T>(Action<T> execute, Func<T, bool>? canExecute = null) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    static bool TryConvert(object? parameter, out T value)
    {
        if (parameter is T typed) { value = typed; return true; }
        if (parameter is string text && typeof(T).IsEnum && Enum.TryParse(typeof(T), text, out var parsed)) { value = (T)parsed!; return true; }
        value = default!; return false;
    }
    public bool CanExecute(object? parameter) => TryConvert(parameter, out var value) && (canExecute?.Invoke(value) ?? true);
    public void Execute(object? parameter) { if (TryConvert(parameter, out var value) && (canExecute?.Invoke(value) ?? true)) execute(value); }
    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

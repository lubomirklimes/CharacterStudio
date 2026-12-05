using System.ComponentModel;

namespace CharacterStudio.App;

/// <summary>
/// Coalesces the property-change cascade of one synchronous user operation (a frame or animation selection,
/// a playback tick). Inside a scope the first notification of a name is raised immediately, exactly as before;
/// later repeats of the same name are raised once more when the scope ends, so bindings always read the final
/// value before the operation returns. Command re-queries are likewise raised once per command at the end.
/// Nothing is postponed past the operation: the scope ends synchronously, before the dispatcher renders.
/// </summary>
public sealed partial class CharacterEditorViewModel
{
    int notifyDepth;
    int scopeThread;
    readonly HashSet<string> notifiedInScope = new(StringComparer.Ordinal);
    readonly List<(string Name, bool Full)> deferredNotifications = [];
    readonly HashSet<(string, bool)> deferredKeys = [];
    readonly Dictionary<string, PropertyChangedEventArgs> eventArgs = new(StringComparer.Ordinal);

    // Selection, collection and identity names always notify at once and in order: two-way bound selectors and
    // stateful handlers (draft reloads, timeline repair, refresh guards) depend on observing every change as it happens.
    static readonly HashSet<string> ImmediateNotifications = new(StringComparer.Ordinal)
    {
        nameof(SelectedFrameIndex), nameof(SelectedFrameRow), nameof(SelectedAnimationIndex), nameof(FrameRows), nameof(LayerRows),
        nameof(SelectedLayerIndex), nameof(TimelineSelection), nameof(AnimationNames), nameof(LoadedCharacter), nameof(IsProject),
        nameof(IsFileBusy), nameof(CurrentImage), nameof(ImageAssetIds), nameof(StateNames), nameof(SelectedStateIndex),
        nameof(RequestAnimationIndex), nameof(SemanticPreview), nameof(SelectedFrameSound), nameof(FrameSoundChoices),
        nameof(BranchDrafts), nameof(MouthEditorShape), nameof(MouthPoses),
    };

    readonly struct NotificationScope(CharacterEditorViewModel? owner) : IDisposable { public void Dispose() => owner?.EndNotifications(); }

    /// <summary>Test hook: false restores the uncoalesced cascade so tests can compare both on the same operation.</summary>
    internal bool CoalesceNotifications { get; set; } = true;

    /// <summary>Opens a coalescing scope for the current synchronous operation. Scopes nest; the outermost one flushes.</summary>
    NotificationScope Notifications()
    {
        if (!CoalesceNotifications) return new(null);
        if (notifyDepth == 0) { scopeThread = Environment.CurrentManagedThreadId; RelayCommand.BeginDeferral(); }
        else RequireScopeThread();
        notifyDepth++;
        return new(this);
    }

    void EndNotifications()
    {
        RequireScopeThread();
        if (notifyDepth > 1) { notifyDepth--; return; }
        try
        {
            // Each round raises the repeats requested by the previous one. Handlers re-requesting names converge,
            // because the original cascade (raised recursively) terminates.
            for (int round = 0; deferredNotifications.Count > 0 && round < 32; round++)
            {
                var pending = deferredNotifications.ToArray(); deferredNotifications.Clear(); deferredKeys.Clear(); notifiedInScope.Clear();
                foreach (var (name, full) in pending) if (full) ChangedCore(name); else RaiseCore(name);
            }
        }
        finally
        {
            notifyDepth = 0; notifiedInScope.Clear();
            var rest = deferredNotifications.ToArray(); deferredNotifications.Clear(); deferredKeys.Clear();
            foreach (var (name, full) in rest) if (full) ChangedCore(name); else RaiseCore(name); // never drop a notification
            RelayCommand.EndDeferral();
        }
    }

    /// <summary>True when the notification is a repeat inside an open scope and was queued for the end of the scope.</summary>
    bool DeferNotification(string name, bool full)
    {
        if (notifyDepth == 0) return false;
        RequireScopeThread();
        if (ImmediateNotifications.Contains(name) || notifiedInScope.Add(name)) return false;
        if (deferredKeys.Add((name, full))) deferredNotifications.Add((name, full));
        return true;
    }

    /// <summary>
    /// The view model is single-threaded (WPF dispatcher affinity). The scope state is per instance, and the command
    /// deferral it opens is per thread, so a notification from another thread while a scope is open would corrupt both.
    /// This was the cause of the intermittent "concurrent update … HashSet" test failures: tests ran without a
    /// single-threaded synchronization context, so view-model continuations resumed on several pool threads at once.
    /// Fail with a precise message instead of corrupting the collections.
    /// </summary>
    void RequireScopeThread()
    {
        int current = Environment.CurrentManagedThreadId;
        if (current != scopeThread)
            throw new InvalidOperationException($"CharacterEditorViewModel is single-threaded: a notification scope is open on thread {scopeThread}, but thread {current} raised a change. Resume view-model work on the dispatcher.");
    }

    /// <summary>Raises only the event (no derived refreshes), with the same coalescing as <see cref="Changed"/>.</summary>
    void Notify(string name) { if (!DeferNotification(name, false)) RaiseCore(name); }

    void RaiseCore(string? name)
    {
        var handler = PropertyChanged; if (handler == null) return;
        if (name == null) { handler(this, new(null)); return; }
        if (!eventArgs.TryGetValue(name, out var args)) eventArgs.Add(name, args = new(name));
        handler(this, args);
    }
}

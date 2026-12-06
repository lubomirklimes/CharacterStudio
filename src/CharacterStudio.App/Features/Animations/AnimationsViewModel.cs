using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

/// <summary>An animation shown in the sorted list, with its index in the ACS/project animation order.</summary>
public sealed record AnimationListItem(string Name, int Index) { public override string ToString() => Name; }

/// <param name="FieldName">Accessible name of the name field (the dialog serves animations, states and regions).</param>
public sealed record AnimationNameRequest(string Title, string ActionText, string InitialName, Func<string, string?> Validate, string FieldName = "Animation name");

// Owns the compact animation catalog actions. Selection and history stay in the shared session;
// domain refusals (dependencies, uniqueness, protected data) stay in ProjectDocument operations.
public sealed class AnimationsViewModel : INotifyPropertyChanged, IDisposable
{
    public const int MaxNameLength = 128;
    readonly IAnimationCatalogSession session;
    string status = "";
    bool busy, disposed;

    public AnimationsViewModel(IAnimationCatalogSession session)
    {
        this.session = session;
        NewCommand = new(() => _ = RunPromptedAsync(false), () => CanCreate);
        DuplicateCommand = new(() => _ = RunPromptedAsync(true), () => CanChangeSelected);
        RenameCommand = new(() => _ = RunRenameAsync(), () => CanChangeSelected);
        DeleteCommand = new(() => _ = RunDeleteAsync(), () => CanChangeSelected);
        ImportGifCommand = new(() => GifImportRequested?.Invoke(), () => CanCreate);
        ImportFolderCommand = new(() => FolderImportRequested?.Invoke(), () => CanCreate);
        session.PropertyChanged += OnSessionChanged;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public Func<AnimationNameRequest, Task<string?>>? NamePrompt { get; set; }
    public RelayCommand NewCommand { get; }
    public RelayCommand DuplicateCommand { get; }
    public RelayCommand RenameCommand { get; }
    public RelayCommand DeleteCommand { get; }
    /// <summary>Opens the GIF import dialog (handled by the window); available whenever animations can be authored.</summary>
    public RelayCommand ImportGifCommand { get; }
    /// <summary>Opens the batch import (Import Animations from Folder…) for editable projects.</summary>
    public RelayCommand ImportFolderCommand { get; }
    public event Action? FolderImportRequested;
    public event Action? GifImportRequested;
    public Task OperationTask { get; private set; } = Task.CompletedTask;

    public string[] AnimationNames => session.AnimationNames;
    public int SelectedAnimationIndex { get => session.SelectedAnimationIndex; set => session.SelectedAnimationIndex = value; }
    AnimationListItem[] sorted = [];
    string[] sortedFrom = [];
    /// <summary>Animations ordered by name, ignoring case, for display only. Each item keeps its ACS/project index,
    /// so selection, playback and editing still address the source order, which is never changed.</summary>
    public AnimationListItem[] SortedAnimations
    {
        get
        {
            if (!ReferenceEquals(sortedFrom, session.AnimationNames))
            {
                sortedFrom = session.AnimationNames;
                sorted = sortedFrom.Select((name, index) => new AnimationListItem(name, index)).OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Index).ToArray();
            }
            return sorted;
        }
    }
    public AnimationListItem? SelectedAnimationItem
    {
        get => SortedAnimations.FirstOrDefault(i => i.Index == session.SelectedAnimationIndex);
        set { if (value != null && value.Index != session.SelectedAnimationIndex) session.SelectedAnimationIndex = value.Index; }
    }
    public string? SelectedAnimationName => HasSelection ? session.AnimationNames[session.SelectedAnimationIndex] : null;
    public bool IsBusy { get => busy; private set { if (Set(ref busy, value)) RefreshCommands(); } }
    public string StatusText { get => status; private set => Set(ref status, value); }

    bool HasSelection => session.SelectedAnimationIndex >= 0 && session.SelectedAnimationIndex < session.AnimationNames.Length;
    bool CanCreate => !disposed && !busy && session.CanAuthorAnimations;
    bool CanChangeSelected => CanCreate && HasSelection;
    string? BlockedReason => disposed ? "The workspace is closed." : busy ? "Wait for the current animation action to finish." :
        !session.CanAuthorAnimations ? session.StructureAuthoringHint : null;
    string? SelectionReason => BlockedReason ?? (HasSelection ? null : "Select an animation first.");

    public string NewHint => BlockedReason ?? "New animation — one blank 10-tick source frame, no layers, sound, branches or mouths; exit -2.";
    public string DuplicateHint => SelectionReason ?? $"Duplicate '{SelectedAnimationName}' — copies frames and controls; image and sound IDs stay shared.";
    public string RenameHint => SelectionReason ?? $"Rename '{SelectedAnimationName}' — updates index/body names, state mappings and active named returns.";
    public string DeleteHint => SelectionReason ?? $"Delete '{SelectedAnimationName}' — refused if states or active named returns depend on it. Undo restores it.";

    public string? ValidateName(string? name, int excludeIndex = -1)
    {
        string trimmed = name?.Trim() ?? "";
        if (trimmed.Length == 0) return "Enter a name.";
        if (trimmed.Length > MaxNameLength) return $"Use at most {MaxNameLength} characters.";
        var names = session.AnimationNames;
        for (int i = 0; i < names.Length; i++)
            if (i != excludeIndex && string.Equals(names[i], trimmed, StringComparison.OrdinalIgnoreCase))
                return $"An animation named '{names[i]}' already exists (names are unique ignoring case).";
        return null;
    }

    public string SuggestName(string baseName)
    {
        string root = string.IsNullOrWhiteSpace(baseName) ? "Animation" : baseName.Trim();
        if (root.Length > MaxNameLength) root = root[..MaxNameLength];
        if (ValidateName(root) == null) return root;
        for (int n = 2; ; n++)
        {
            string suffix = " " + n, candidate = (root.Length + suffix.Length > MaxNameLength ? root[..(MaxNameLength - suffix.Length)] : root) + suffix;
            if (ValidateName(candidate) == null) return candidate;
        }
    }

    public Task<bool> CreateAsync(string name) => Track(() => RunAsync(name, -1, async n => { await session.CreateAnimationAsync(n); return true; }, n => $"Created '{n}'."));
    public Task<bool> DuplicateAsync(string name) => Track(() => RunAsync(name, -1, async n => { await session.DuplicateAnimationAsync(n); return true; }, n => $"Duplicated as '{n}'."));
    public Task<bool> RenameAsync(string name)
    {
        int selected = session.SelectedAnimationIndex; string? current = SelectedAnimationName;
        if (current != null && string.Equals(current, name?.Trim(), StringComparison.Ordinal))
        { StatusText = "No change: the name is the same."; return Task.FromResult(false); }
        return Track(() => RunAsync(name, selected, session.RenameAnimationAsync, n => $"Renamed to '{n}'."));
    }
    public Task<bool> DeleteAsync()
    {
        string? current = SelectedAnimationName;
        return Track(() => RunAsync(null, -1, _ => session.DeleteAnimationAsync(), _ => $"Deleted '{current}'. Undo restores it."));
    }

    async Task RunPromptedAsync(bool duplicate)
    {
        string initial = duplicate ? SuggestName((SelectedAnimationName ?? "Animation") + " copy") : SuggestName("Animation");
        string? name = await PromptAsync(new(duplicate ? "Duplicate animation" : "New animation", duplicate ? "Duplicate" : "Create", initial, n => ValidateName(n)));
        if (name == null) { StatusText = "Cancelled; no change."; return; }
        await (duplicate ? DuplicateAsync(name) : CreateAsync(name));
    }

    async Task RunRenameAsync()
    {
        int selected = session.SelectedAnimationIndex; string? current = SelectedAnimationName; if (current == null) return;
        string? name = await PromptAsync(new("Rename animation", "Rename", current, n => ValidateName(n, selected)));
        if (name == null) { StatusText = "Cancelled; no change."; return; }
        if (selected != session.SelectedAnimationIndex) { StatusText = "Selection changed; rename cancelled."; return; }
        await RenameAsync(name);
    }

    Task RunDeleteAsync() => DeleteAsync();

    async Task<string?> PromptAsync(AnimationNameRequest request)
    {
        if (NamePrompt == null || !CanCreate) return null;
        string? result = await NamePrompt(request);
        return result?.Trim();
    }

    async Task<bool> RunAsync(string? name, int excludeIndex, Func<string, Task<bool>> operation, Func<string, string> success)
    {
        string trimmed = name?.Trim() ?? "";
        if (name != null && ValidateName(trimmed, excludeIndex) is { } invalid) { StatusText = invalid; return false; }
        if (busy) return false;
        IsBusy = true;
        try
        {
            bool changed = await operation(trimmed);
            StatusText = changed ? success(trimmed) : (session.StructureStatus.Length > 0 ? session.StructureStatus : "No change.");
            return changed;
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException or AcsFormatException or JsonException)
        {
            StatusText = error.Message; return false;
        }
        finally { IsBusy = false; }
    }

    Task<bool> Track(Func<Task<bool>> start) { var task = start(); OperationTask = task; return task; }

    void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(IAnimationCatalogSession.AnimationNames): Raise(nameof(AnimationNames)); Raise(nameof(SortedAnimations)); Raise(nameof(SelectedAnimationItem)); RefreshCommands(); break;
            case nameof(IAnimationCatalogSession.SelectedAnimationIndex): Raise(nameof(SelectedAnimationIndex)); Raise(nameof(SelectedAnimationItem)); RefreshCommands(); break;
            case nameof(IAnimationCatalogSession.CanAuthorAnimations) or nameof(IAnimationCatalogSession.StructureAuthoringHint) or nameof(IAnimationCatalogSession.IsProject):
                RefreshCommands(); break;
        }
    }

    (string? SelectedAnimationName, string NewHint, string DuplicateHint, string RenameHint, string DeleteHint)? raisedTexts;
    void RefreshCommands()
    {
        // Raise only the texts that actually changed: the session re-evaluates these on many unrelated changes.
        var texts = (SelectedAnimationName, NewHint, DuplicateHint, RenameHint, DeleteHint);
        if (raisedTexts is not { } prior || prior.SelectedAnimationName != texts.SelectedAnimationName) Raise(nameof(SelectedAnimationName));
        if (raisedTexts is not { } p1 || p1.NewHint != texts.NewHint) Raise(nameof(NewHint));
        if (raisedTexts is not { } p2 || p2.DuplicateHint != texts.DuplicateHint) Raise(nameof(DuplicateHint));
        if (raisedTexts is not { } p3 || p3.RenameHint != texts.RenameHint) Raise(nameof(RenameHint));
        if (raisedTexts is not { } p4 || p4.DeleteHint != texts.DeleteHint) Raise(nameof(DeleteHint));
        raisedTexts = texts;
        NewCommand.Refresh(); DuplicateCommand.Refresh(); RenameCommand.Refresh(); DeleteCommand.Refresh(); ImportGifCommand.Refresh(); ImportFolderCommand.Refresh();
    }

    bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    { if (EqualityComparer<T>.Default.Equals(field, value)) return false; field = value; Raise(name); return true; }
    void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));

    public void Dispose()
    {
        if (disposed) return;
        disposed = true; session.PropertyChanged -= OnSessionChanged; NamePrompt = null; RefreshCommands();
    }
}

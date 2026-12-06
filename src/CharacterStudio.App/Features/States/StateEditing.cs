namespace CharacterStudio.App;

/// <summary>One mapped animation of the selected state, in source order.</summary>
public sealed record StateMappingRow(int Index, string Name, bool Plays, bool Missing)
{
    public int Number => Index + 1;
    /// <summary>Screen-reader name of the row (list items otherwise announce the record).</summary>
    public override string ToString() => Note.Length == 0 ? $"{Number}. {Name}" : $"{Number}. {Name}, {Note}";
    public string Note => Missing ? "missing" : Plays ? "plays" : "";
    public string ToolTip => Missing ? $"No animation named '{Name}' exists; the runtime skips it."
        : Plays ? $"{Name} is the first usable mapping: Play state previews it. At run time the character picks one of the usable mappings at random."
        : $"{Name} is a usable mapping: at run time the character may pick it at random. Play state previews only the first usable mapping.";
}

// States tab. Selection is shared with Play state (the playback StateCatalog); editing reuses the existing project
// state-mapping drafts and commands (StateNameText, StateAnimationsText, Apply/Add/Remove/Up/Down), so validation,
// one-step Undo/Redo, Save and Compile behave exactly as before.
public sealed partial class CharacterEditorViewModel
{
    StateMappingRow[] stateMappingRows = [];
    int selectedMappingIndex = -1;
    string mappingAnimationName = "";
    string? ControlStateName => ControlState?.Name;
    public StateMappingRow[] StateMappingRows { get => stateMappingRows; private set => Set(ref stateMappingRows, value); }
    public int SelectedMappingIndex { get => selectedMappingIndex; set { if (Set(ref selectedMappingIndex, value)) RefreshMappingCommands(); } }
    /// <summary>Animation chosen for "Add mapping"; must name an existing animation.</summary>
    public string MappingAnimationName { get => mappingAnimationName; set { if (Set(ref mappingAnimationName, value ?? "")) RefreshMappingCommands(); } }
    public string SelectedStateName => StateNames.ElementAtOrDefault(stateIndex) ?? "";
    public string StateEditingHint => !IsProject ? "Original ACS files are read-only. Decompile to a project to edit states."
        : ControlDraftGuidance.Length > 0 ? ControlDraftGuidance : "";
    public RelayCommand AddMappingCommand { get; private set; } = null!;
    public RelayCommand RemoveMappingCommand { get; private set; } = null!;
    public RelayCommand MoveMappingUpCommand { get; private set; } = null!;
    public RelayCommand MoveMappingDownCommand { get; private set; } = null!;

    void InitializeStateEditing()
    {
        bool CanMap() => CanEditStateMappings && ControlState != null && !HasPendingStateMapping;
        AddMappingCommand = new(() => EditMappings(list => list.Add(names.First(n => n.Equals(MappingAnimationName, StringComparison.OrdinalIgnoreCase))), list => list.Count - 1),
            () => CanMap() && names.Count(n => n.Equals(MappingAnimationName, StringComparison.OrdinalIgnoreCase)) == 1);
        RemoveMappingCommand = new(() => EditMappings(list => list.RemoveAt(selectedMappingIndex), list => Math.Min(selectedMappingIndex, list.Count - 1)),
            () => CanMap() && selectedMappingIndex >= 0 && selectedMappingIndex < stateMappingRows.Length);
        MoveMappingUpCommand = new(() => EditMappings(list => (list[selectedMappingIndex - 1], list[selectedMappingIndex]) = (list[selectedMappingIndex], list[selectedMappingIndex - 1]), _ => selectedMappingIndex - 1),
            () => CanMap() && selectedMappingIndex > 0 && selectedMappingIndex < stateMappingRows.Length);
        MoveMappingDownCommand = new(() => EditMappings(list => (list[selectedMappingIndex + 1], list[selectedMappingIndex]) = (list[selectedMappingIndex], list[selectedMappingIndex + 1]), _ => selectedMappingIndex + 1),
            () => CanMap() && selectedMappingIndex >= 0 && selectedMappingIndex < stateMappingRows.Length - 1);
    }
    void RefreshMappingCommands()
    {
        foreach (var command in new[] { AddMappingCommand, RemoveMappingCommand, MoveMappingUpCommand, MoveMappingDownCommand }) command?.Refresh();
        Changed(nameof(StateEditingHint));
    }

    /// <summary>Points the existing project state editor at the state selected for playback, by name.</summary>
    void SyncEditableState()
    {
        Changed(nameof(SelectedStateName));
        var states = document?.Project?.Model.States;
        if (states == null || stateIndex < 0 || stateIndex >= StateNames.Length) return;
        int index = states.FindIndex(s => s.Name.Equals(StateNames[stateIndex], StringComparison.OrdinalIgnoreCase));
        if (index >= 0 && index != controlStateIndex) SelectedEditableStateIndex = index;
    }
    void RefreshStateMappingRows()
    {
        string name = SelectedStateName;
        string[] mapped = document?.Project?.Model.States.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Animations.ToArray()
            ?? document?.Character.States.FirstOrDefault(s => s.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value ?? [];
        string? plays = stateCatalog != null && name.Length > 0 ? stateCatalog.Select(name).AnimationName : null;
        bool marked = false;
        StateMappingRows = mapped.Select((animation, i) =>
        {
            bool missing = names.Count(n => n.Equals(animation, StringComparison.OrdinalIgnoreCase)) != 1;
            bool isPlayed = !marked && !missing && plays != null && animation.Equals(plays, StringComparison.OrdinalIgnoreCase);
            marked |= isPlayed;
            return new StateMappingRow(i, animation, isPlayed, missing);
        }).ToArray();
        if (selectedMappingIndex >= stateMappingRows.Length) SelectedMappingIndex = stateMappingRows.Length - 1;
        RefreshMappingCommands();
    }
    /// <summary>Applies one mapping change through the existing state-mapping draft and Apply command (one Undo step).</summary>
    void EditMappings(Action<List<string>> change, Func<List<string>, int> select)
    {
        var list = StateMappingRows.Select(r => r.Name).ToList();
        change(list);
        StateAnimationsText = string.Join("\n", list);
        if (ApplyStatesCommand.CanExecute(null)) { ApplyStatesCommand.Execute(null); SelectedMappingIndex = list.Count == 0 ? -1 : select(list); }
        else { string error = StateMappingError.Length > 0 ? StateMappingError : ControlDraftGuidance; LoadStateControlDraft(); ControlEditStatus = "Mapping not changed: " + error; }
        RefreshStateMappingRows();
    }
    /// <summary>Creates a state with no mappings using the existing Add command and its validation.</summary>
    public bool CreateState(string name)
    {
        if (!CanEditStateMappings || HasPendingStateMapping) return false;
        StateNameText = name; StateAnimationsText = "";
        if (!AddStateCommand.CanExecute(null)) { string error = StateMappingError; LoadStateControlDraft(); ControlEditStatus = "State not created: " + error; return false; }
        AddStateCommand.Execute(null); return true;
    }
    /// <summary>Renames the selected state through the existing Apply command; mappings are unchanged.</summary>
    public bool RenameState(string name)
    {
        if (!CanEditStateMappings || ControlState == null || HasPendingStateMapping) return false;
        StateNameText = name;
        if (!ApplyStatesCommand.CanExecute(null)) { string error = StateMappingError; LoadStateControlDraft(); ControlEditStatus = "State not renamed: " + error; return false; }
        ApplyStatesCommand.Execute(null); return true;
    }
    /// <summary>Validation shared with the state name dialog.</summary>
    public string? ValidateStateName(string name, bool renaming)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Contains('\0') || name.Length > 65535) return "Enter a state name.";
        var states = document?.Project?.Model.States;
        if (states != null && states.Where((s, i) => !renaming || i != controlStateIndex).Any(s => s.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))) return "A state with this name already exists.";
        return null;
    }
}

using System.IO;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

// New Character (Gate J): create an authored project with ProjectDocument.CreateCharacter, save it with the normal project
// persistence and open it like any other project. Character name and description stay editable afterwards (one Undo step).
public sealed partial class MainWindowViewModel
{
    string characterNameDraft = "", characterDescriptionDraft = "", characterInfoError = "";
    public event Action? NewCharacterRequested;
    /// <summary>Opens the New Character wizard (the window owns the dialog).</summary>
    public RelayCommand NewCharacterCommand { get; private set; } = null!;

    /// <summary>Creates the character in <paramref name="directory"/> (a new folder), saves it and opens it. Returns false when the
    /// current session was kept open (unsaved-changes prompt cancelled) or creation failed; <see cref="FileStatus"/> says why.</summary>
    public async Task<bool> CreateCharacterAsync(CharacterCreation creation, string directory)
    {
        if (disposed) return false;
        if (!await ConfirmLeaveAsync()) return false;
        try
        {
            if (Directory.Exists(directory) || File.Exists(directory)) throw new IOException("The destination already exists. Choose a new folder.");
            await Task.Run(() => { var document = ProjectDocument.CreateCharacter(creation); document.Save(directory); return document; });
        }
        catch (Exception ex) when (IsExpected(ex) || ex is InvalidOperationException) { FileStatus = "Cannot create character: " + ex.Message; return false; }
        await OpenSourceAsync(directory, true, leaveConfirmed: true);
        bool opened = IsProject && ProjectDirectory is { } open && Path.GetFullPath(open).TrimEnd('\\').Equals(Path.GetFullPath(directory).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        if (opened) FileStatus = $"Created character {creation.Name} in {directory}.";
        return opened;
    }

    // ---- Character name and description (Properties) ----
    public bool CanEditCharacterInfo => IsProject && document?.Project != null && !IsFileBusy && !disposed && !changingHistory;
    public string CharacterNameDraft { get => characterNameDraft; set { if (Set(ref characterNameDraft, value)) Changed(nameof(HasPendingCharacterInfo)); } }
    public string CharacterDescriptionDraft { get => characterDescriptionDraft; set { if (Set(ref characterDescriptionDraft, value)) Changed(nameof(HasPendingCharacterInfo)); } }
    public string CharacterInfoError { get => characterInfoError; private set => Set(ref characterInfoError, value); }
    public bool HasPendingCharacterInfo => document?.Project is { } p && (SelectedName is { } n ? n.Name != characterNameDraft || n.Description != characterDescriptionDraft
        : p.CharacterInfo.Name != characterNameDraft || p.CharacterInfo.Description != characterDescriptionDraft);

    /// <summary>Applies the name/description draft as one Undo step (Enter or leaving the field). Invalid drafts keep their error.</summary>
    public bool CommitCharacterInfo()
    {
        if (!CanEditCharacterInfo || !HasPendingCharacterInfo || history == null) return false;
        try
        {
            var project = document!.Project!;
            if (selectedLanguage > 0 && selectedLanguage < project.Model.Metadata.Names.Count)
            {
                // Another language: same validation, one Undo step through the localized-name editor.
                var names = project.Model.Metadata.Names.ToList(); names[selectedLanguage] = names[selectedLanguage] with { Name = characterNameDraft, Description = characterDescriptionDraft };
                if (!project.SetLocalizedNames(history, names)) return false;
            }
            else if (!project.SetCharacterInfo(history, characterNameDraft, characterDescriptionDraft)) return false;
            CharacterInfoError = ""; IsDirty = history.IsDirty; document.RefreshCharacter(); Changed(nameof(LoadedCharacter));
            UndoCommand.Refresh(); RedoCommand.Refresh(); EditStatus = "Character name and description applied.";
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException) { CharacterInfoError = ex.Message; return false; }
    }
    /// <summary>Shows the applied name and description again (Esc, or after Undo/Redo and opening).</summary>
    public void RevertCharacterInfo()
    {
        var (name, description) = SelectedName is { } selected ? (selected.Name, selected.Description)
            : document?.Project?.CharacterInfo ?? (document?.Character.Names.FirstOrDefault() is { } n ? (n.Name, n.Description) : ("", ""));
        characterNameDraft = name; characterDescriptionDraft = description; CharacterInfoError = "";
        Changed(nameof(CharacterNameDraft)); Changed(nameof(CharacterDescriptionDraft)); Changed(nameof(HasPendingCharacterInfo));
    }

    void InitializeCharacterAuthoring()
    {
        NewCharacterCommand = new(() => NewCharacterRequested?.Invoke(), () => !disposed && !IsFileBusy);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LoadedCharacter) or nameof(IsProject)) RevertCharacterInfo();
            // Undo/Redo of a batch import can change the canvas size.
            if (e.PropertyName is nameof(LoadedCharacter) or nameof(AnimationNames)) { Changed(nameof(PreviewWidth)); Changed(nameof(PreviewHeight)); }
            if (e.PropertyName is nameof(IsProject) or nameof(IsFileBusy) or nameof(LoadedCharacter)) { Changed(nameof(CanEditCharacterInfo)); NewCharacterCommand.Refresh(); }
        };
    }
}

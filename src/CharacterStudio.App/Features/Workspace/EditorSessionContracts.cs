using System.ComponentModel;
using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

// Narrow views of the single authoritative editor session owned by the shell.
// Feature view models depend on these interfaces, never on CharacterEditorViewModel.
public interface IAnimationCatalogSession : INotifyPropertyChanged
{
    bool IsProject { get; }
    string[] AnimationNames { get; }
    int SelectedAnimationIndex { get; set; }
    bool CanAuthorAnimations { get; }
    string StructureAuthoringHint { get; }
    string StructureStatus { get; }
    Task<int> CreateAnimationAsync(string name);
    Task<int> DuplicateAnimationAsync(string name);
    Task<bool> RenameAnimationAsync(string name);
    Task<bool> DeleteAnimationAsync();
}

public interface IDocumentInspectionSession : INotifyPropertyChanged
{
    Character? LoadedCharacter { get; }
    string SourceModeText { get; }
    string? DocumentPath { get; }
    string Features { get; }
    EditorFrameRow[] FrameRows { get; }
    int SelectedFrameIndex { get; }
    bool IsProject { get; }
    int SelectedAnimationIndex { get; }
}

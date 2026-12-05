using System.IO;

namespace CharacterStudio.App;

public sealed partial class CharacterEditorViewModel
{
    string activityText = "Ready";
    public string SourceModeText => document == null ? "" : IsProject ? "Editable project" : document.Legacy is { } legacy ? $"Original ACS {legacy.Header.Version}" : "Original ACS";
    public string? DocumentPath => ProjectDirectory ?? SourcePath;
    public string DocumentNameText => DocumentPath == null ? "" : Path.GetFileName(DocumentPath);
    public string DocumentStatusText => DocumentPath == null ? "" : Path.GetFileName(DocumentPath) + (IsDirty ? " * (unsaved)" : "");
    public string ActivityText => IsFileBusy ? FileStatus : activityText;

    // Present the existing operation/preview state without introducing another workflow.
    void RefreshWorkspaceStatus(string? property)
    {
        // Structure-edit feedback ("GIF frame replacement applied.", refusals, duration drags) is transient: it is shown here
        // instead of taking permanent space in the Character Preview toolbar.
        if (property is nameof(Status) or nameof(FileStatus) or nameof(ExportStatus) or nameof(StructureStatus))
        {
            string message = property switch { nameof(Status) => Status, nameof(FileStatus) => FileStatus, nameof(ExportStatus) => ExportStatus, _ => StructureStatus };
            if (!string.IsNullOrEmpty(message)) activityText = message;
            Notify(nameof(ActivityText));
        }
        if (property == nameof(IsFileBusy)) Notify(nameof(ActivityText));
        if (property is nameof(SourcePath) or nameof(ProjectDirectory) or nameof(IsProject) or nameof(IsDirty))
        {
            Notify(nameof(SourceModeText));
            Notify(nameof(DocumentPath));
            Notify(nameof(DocumentNameText));
            Notify(nameof(DocumentStatusText));
        }
    }
}

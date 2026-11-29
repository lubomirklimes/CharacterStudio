using CharacterRuntime.Acs;
using CharacterRuntime.Core;
using CharacterStudio.Core;

namespace CharacterStudio.App;

// Batch animation import (Gate J.1): the window plans with BatchImportService; the project change is one
// ProjectDocument.ImportAnimationBatch history entry applied through the shared structure-refresh path.
public sealed partial class MainWindowViewModel
{
    /// <summary>The open editable project (read-only use by planners); null for original ACS files.</summary>
    public ProjectDocument? EditableProject => document?.Project;

    /// <summary>Applies a planned batch as one Undo step. Returns false and sets <see cref="StructureStatus"/> on failure.</summary>
    public Task<bool> ImportAnimationBatchAsync(AnimationBatchRequest request)
    {
        var task = ImportBatchCoreAsync(request); EditorTask = task; return task;
    }
    async Task<bool> ImportBatchCoreAsync(AnimationBatchRequest request)
    {
        IReadOnlyList<int> targets = [];
        try
        {
            bool changed = await ApplyStructureAsync((p, h, old) => { targets = p.ImportAnimationBatch(h, request, old); return true; },
                (p, old) => new(targets.Count > 0 ? targets[0] : old.Animation, 0), false, request.Items.Count == 1 ? "Animation import" : $"Import of {request.Items.Count} animations");
            Changed(nameof(PreviewWidth)); Changed(nameof(PreviewHeight)); Changed(nameof(LoadedCharacter));
            return changed;
        }
        catch (Exception error) when (IsExpected(error) || error is InvalidOperationException) { StructureStatus = error.Message; return false; }
    }
}

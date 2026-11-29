using CharacterRuntime.Acs;
using CharacterRuntime.Core;
namespace CharacterStudio.Core;

/// <summary>Settings for a brand-new authored character (no source ACS).</summary>
public sealed record CharacterCreation(string Name, string Description, int Width, int Height, uint[] Palette, byte TransparentIndex, string FirstAnimationName = "RestPose");

/// <summary>New-character creation and the editable character identity (localized name and description).</summary>
public sealed partial class ProjectDocument
{
    /// <summary>US English, the language Microsoft Agent uses when no better localized name exists.</summary>
    public const ushort DefaultLanguage = 1033;

    /// <summary>Creates an authored character through <see cref="CreateAuthored"/> with its name, description and first animation.
    /// The first animation has one empty frame; import or draw its frames afterwards.</summary>
    public static ProjectDocument CreateCharacter(CharacterCreation creation, ProjectLimits? policy = null)
    {
        ArgumentNullException.ThrowIfNull(creation);
        RequireCharacterText(creation.Name, creation.Description);
        if (creation.TransparentIndex >= creation.Palette.Length) throw new ArgumentException("The transparent color index must be inside the palette.", nameof(creation));
        var document = CreateAuthored(creation.Width, creation.Height, creation.Palette, creation.TransparentIndex, policy);
        document.RequireAnimationName(creation.FirstAnimationName, 0);
        document.Model.Metadata.Names = [new(DefaultLanguage, creation.Name, creation.Description, "")];
        var first = document.Model.Animations[0]; first.Name = creation.FirstAnimationName; first.StoredName = creation.FirstAnimationName;
        document.Validate();
        return document;
    }

    /// <summary>The character's display name and description (first localized entry).</summary>
    public (string Name, string Description) CharacterInfo
        => Model.Metadata.Names.FirstOrDefault() is { } n ? (n.Name, n.Description) : ("", "");

    /// <summary>Sets the name and description of the first localized entry (adding a US English one when there is none), as one Undo step.
    /// Other languages and the extra description are kept.</summary>
    public bool SetCharacterInfo(ProjectEditHistory history, string name, string description)
    {
        RequireAuthoringHistory(history); RequireCharacterText(name, description);
        var old = Model.Metadata.Names.ToList();
        var after = old.ToList();
        if (after.Count == 0) after.Add(new(DefaultLanguage, name, description, ""));
        else after[0] = after[0] with { Name = name, Description = description };
        if (old.Count > 0 && old[0] == after[0]) return false;
        var candidate = Snapshot(); candidate.Model.Metadata.Names = after.ToList(); candidate.Validate();
        return history.ApplyMutation(-1, -1, "Edit character name", () => { Model.Metadata.Names = after.ToList(); Validate(); }, () => { Model.Metadata.Names = old.ToList(); Validate(); });
    }

    static void RequireCharacterText(string name, string description)
    {
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.Length > 64 || name.Any(char.IsControl))
            throw new ArgumentException("Character names need 1..64 characters without surrounding spaces or control characters.", nameof(name));
        if (description == null || description.Length > 1024 || description.Contains('\0'))
            throw new ArgumentException("Descriptions are limited to 1024 characters without null characters.", nameof(description));
    }
}
